using System.Net.Mail;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Messagerie;
using NetPrint.Noyau.Tiers;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Envoi des offres de prix (lot O4) : ApercuNew d'Offre.exe pour une offre, Envoioffres pour l'envoi groupé.
//   - PDF de chaque offre produit à la demande (IOffresDevis), avec le fond de page, dans la langue du client ;
//   - destinataires : contacts du tiers habilités aux offres (PRT051F.CNOFFRE), cochés d'office si CNOFFRED ;
//   - le message ne porte que les offres : pas de pièce jointe de société (Julien, 17/11 ; Offre.exe joignait
//     AA000Y.PGPDFO) ;
//   - objet « Offre de prix 15452/0 » pour une offre, « <nom réduit société> - Offres de prix <tiers> » pour un groupe ;
//   - brouillon Outlook ou envoi SMTP de la société, chaque offre tracée dans ENV100 (type « OFR », RDOSS = devis,
//     ENDCLE = version) avec son PDF.
// Écarts voulus par rapport à Envoioffres : devis passés en commande exclus (filtre resté en commentaire),
// destinataire jamais vide (le premier choisi, les autres en copie, anomalie 1), pas de régénération de tous les PDF
// avant le choix (ils ne sont produits que pour les offres cochées, anomalie 6).
// =====================================================================
internal sealed class EnvoiOffresService(
    IOffresDevis offres, EnvoiOffresDb2 donnees, IContactsTiers contacts, IMessagerie messagerie, IJournalEnvois journal,
    IUtilisateurs utilisateurs, IUtilisateurCourant utilisateur,
    ILogger<EnvoiOffresService> journalTechnique) : IEnvoiOffres
{
    // Un e-mail ne part pas avec 200 pièces jointes : même garde-fou que l'envoi groupé des BL
    internal const int MaximumGroupe = 50;

    public async Task<OptionsEnvoiOffre> OptionsAsync(IReadOnlyList<CleOffre> cles, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (tiers, liste) = await TiersAsync(u, cles, ct);
        var contactsTiers = await contacts.LireAsync(u.Societe, tiers.CompteGeneral, tiers.CompteClient, DocumentEnvoye.Offre, ct);
        var etat = await messagerie.EtatAsync(u.Societe, await utilisateurs.EmailAsync(u.Profil, ct), ct);

        var historique = new List<EnvoiOffreJournalise>();
        foreach (var cle in liste)
            historique.AddRange((await journal.LireAsync(u.Societe, TypesEnvoi.Offre, cle.Numero, cle.Version.ToString(), ct))
                .Select(e => new EnvoiOffreJournalise(e.Id, e.Date, e.Profil, e.Canal, e.Statut, e.Destinataires, e.Copies,
                    e.Redirection, e.Erreur, e.AvecPdf, cle.Numero, cle.Version, liste.Count > 1 ? Libelle(cle) : "")));
        historique.Sort((x, y) => y.Date.CompareTo(x.Date));

        // Sans contact « par défaut », tous les contacts habilités sont proposés (comme pour l'ARC et les BL)
        var tous = !contactsTiers.Any(c => c.ParDefaut);
        return new OptionsEnvoiOffre(
            tiers.RaisonSociale == "" ? tiers.MotDirecteur : tiers.RaisonSociale,
            contactsTiers.Select(c => new ContactOffre(c.Nom, c.Email, c.ParDefaut, tous || c.ParDefaut)).ToList(),
            etat.Disponible, etat.Raison, etat.Expediteur, etat.Redirection, historique);
    }

    public async Task<DocumentGenere> PreparerMessageAsync(IReadOnlyList<CleOffre> cles, IReadOnlyList<string> destinataires,
        IReadOnlyList<string> copies, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (message, liste, pdfs) = await MessageAsync(u, cles, destinataires, copies, ct);
        // Brouillon : rien ne dit qu'il partira, mais la préparation est tracée comme pour les BL
        await TracerAsync(u, message, liste, pdfs, CanauxEnvoi.Outlook, StatutsEnvoi.Prepare, "", "", "");
        return message.VersEml(liste.Count == 1 ? $"Offre {Libelle(liste[0])}.eml" : $"Offres {Libelle(liste[0])} et suivantes.eml");
    }

    public async Task EnvoyerAsync(IReadOnlyList<CleOffre> cles, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (Adresses(destinataires).Count == 0) throw new RegleMetierException("Choisissez au moins un destinataire.");
        var expediteur = await utilisateurs.EmailAsync(u.Profil, ct);
        var etat = await messagerie.EtatAsync(u.Societe, expediteur, ct);
        if (!etat.Disponible) throw new RegleMetierException(etat.Raison);   // rien n'est tenté, rien n'est tracé
        var (message, liste, pdfs) = await MessageAsync(u, cles, destinataires, copies, ct);
        try
        {
            await messagerie.EnvoyerAsync(u.Societe, message, expediteur, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TracerAsync(u, message, liste, pdfs, CanauxEnvoi.Smtp, StatutsEnvoi.Echec, etat.Expediteur, etat.Redirection ?? "", ex.Message);
            throw new RegleMetierException(liste.Count == 1
                ? $"L'offre du devis {Libelle(liste[0])} n'a pas été envoyée : {ex.Message}"
                : $"Les {liste.Count} offres n'ont pas été envoyées : {ex.Message}");
        }
        await TracerAsync(u, message, liste, pdfs, CanauxEnvoi.Smtp,
            etat.Redirection is null ? StatutsEnvoi.Envoye : StatutsEnvoi.Test, etat.Expediteur, etat.Redirection ?? "", "");
    }

    public async Task<DocumentGenere?> PdfEnvoyeAsync(int numero, int version, long id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await TiersAsync(u, [new CleOffre(numero, version)], ct);   // mêmes droits que l'offre elle-même
        return await journal.LirePdfAsync(u.Societe, id, TypesEnvoi.Offre, numero, version.ToString(), ct) is { } pdf
            ? new DocumentGenere(pdf.Nom, pdf.Contenu) : null;
    }

    public async Task<IReadOnlyList<OffreAEnvoyer>> RechercherAsync(CriteresEnvoiOffres criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (criteres.Prospect <= 0 && (criteres.CompteGeneral <= 0 || criteres.CompteClient <= 0))
            throw new RegleMetierException("Choisissez un client ou un prospect.");
        if (criteres.Prospect > 0 && criteres.CompteClient > 0)
            throw new RegleMetierException("Le client et le prospect ne vont pas ensemble.");
        if (criteres.Du is { } du && criteres.Au is { } au && du > au)
            throw new RegleMetierException("La date de début est après la date de fin.");
        return await donnees.RechercherAsync(u.Societe, criteres, ct);
    }

    public async Task<CriteresEnvoiOffres?> TiersDuDevisAsync(int numero, int version, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.LireTiersAsync(u.Societe, numero, version, ct) is { } tiers
            ? new CriteresEnvoiOffres(tiers.CompteGeneral, tiers.CompteClient, tiers.Prospect, null, null)
            : null;
    }

    // ---------- Message ----------

    // Offres d'un envoi (sans doublon, dans l'ordre) : toutes du même tiers, comme l'envoi groupé d'Envoioffres
    private async Task<(TiersOffreBrut Tiers, List<CleOffre> Offres)> TiersAsync(UtilisateurConnecte u, IReadOnlyList<CleOffre> cles,
        CancellationToken ct)
    {
        var liste = cles.Distinct().ToList();
        if (liste.Count == 0) throw new RegleMetierException("Choisissez au moins une offre.");
        if (liste.Count > MaximumGroupe) throw new RegleMetierException($"Pas plus de {MaximumGroupe} offres par message.");
        TiersOffreBrut? premier = null;
        foreach (var cle in liste)
        {
            var tiers = await donnees.LireTiersAsync(u.Societe, cle.Numero, cle.Version, ct)
                ?? throw new RegleMetierException($"Le devis {Libelle(cle)} n'existe pas.");
            premier ??= tiers;
            if ((tiers.CompteGeneral, tiers.CompteClient, tiers.Prospect) != (premier.CompteGeneral, premier.CompteClient, premier.Prospect))
                throw new RegleMetierException("Les offres d'un même message doivent être du même client ou du même prospect.");
        }
        return (premier!, liste);
    }

    private async Task<(MessageBrouillon Message, List<CleOffre> Offres, List<PieceJointe> Pdfs)> MessageAsync(UtilisateurConnecte u,
        IReadOnlyList<CleOffre> cles, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies, CancellationToken ct)
    {
        var (tiers, liste) = await TiersAsync(u, cles, ct);
        var nomReduit = await donnees.LireNomReduitAsync(u.Societe, ct);

        var pdfs = new List<PieceJointe>();   // un PDF par offre, dans l'ordre (pièces jointes du message et journal ENV100)
        foreach (var cle in liste)
        {
            var pdf = await offres.ApercuAsync(cle.Numero, cle.Version, langue: null, avecLogo: true, ct)
                ?? throw new RegleMetierException($"Le devis {Libelle(cle)} n'a pas d'offre à envoyer.");
            pdfs.Add(new PieceJointe(pdf.Nom, pdf.Contenu));
        }

        var a = Adresses(destinataires);
        var cc = Adresses(copies).Except(a, StringComparer.OrdinalIgnoreCase).ToList();
        var tiersLibelle = tiers.RaisonSociale == "" ? tiers.MotDirecteur : tiers.RaisonSociale;
        var (objet, phrase) = liste.Count == 1
            ? ($"Offre de prix {Libelle(liste[0])}", $"notre offre de prix pour le devis {Libelle(liste[0])}"
                + (tiers.Designation == "" ? "" : $" ({tiers.Designation})"))
            : ((nomReduit == "" ? "" : nomReduit + " - ") + $"Offres de prix {tiersLibelle}".Trim(),
               $"nos offres de prix :\r\n{string.Join("\r\n", liste.Select(c => $"- devis {Libelle(c)}"))}\r\n");
        var texte = $"Bonjour,\r\n\r\nVeuillez trouver ci-joint {phrase}.\r\n\r\nCordialement,\r\n{nomReduit}".TrimEnd();
        return (new MessageBrouillon(a, cc, objet, texte, pdfs), liste, pdfs);
    }

    private static string Libelle(CleOffre cle) => $"{cle.Numero:00000}/{cle.Version}";

    // Adresses valides, sans doublon (séparateurs ; et ,) ; aussi utilisé par l'écran pour afficher les mêmes destinataires
    internal static List<string> Adresses(IEnumerable<string> saisies) =>
        saisies.SelectMany(x => (x ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(x => MailAddress.TryCreate(x, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Le journal ne fait jamais échouer un envoi déjà parti : une trace par offre, toutes avec le même identifiant de message
    private async Task TracerAsync(UtilisateurConnecte u, MessageBrouillon message, List<CleOffre> liste, List<PieceJointe> pdfs,
        string canal, string statut, string expediteur, string redirection, string erreur)
    {
        try
        {
            var id = Guid.NewGuid().ToString("N");
            var tiers = await donnees.LireTiersAsync(u.Societe, liste[0].Numero, liste[0].Version, CancellationToken.None);
            await journal.EcrireAsync([.. liste.Select((cle, i) => new EnvoiDocument(
                u.Societe, id, u.Profil, TypesEnvoi.Offre, cle.Numero, cle.Version.ToString(),
                tiers?.CompteGeneral ?? 0, tiers?.CompteClient ?? 0, canal, statut, expediteur,
                message.Destinataires, message.Copies, redirection, message.Objet, erreur, pdfs[i].Nom, pdfs[i].Contenu))],
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            journalTechnique.LogWarning(ex, "Journal des envois (ENV100) non écrit pour les offres {Offres}",
                string.Join(", ", liste.Select(Libelle)));
        }
    }
}
