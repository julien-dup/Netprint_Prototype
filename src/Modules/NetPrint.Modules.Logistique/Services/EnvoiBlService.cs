using System.Net.Mail;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Noyau.Messagerie;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Tiers;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Logistique.Services;

// =====================================================================
// Envoi d'un BL (EXP010S option EE) : PDF de l'édition (IEditionBl), destinataires parmi les contacts « bon de livraison » du
// client (PRT051F), brouillon Outlook ou envoi SMTP au nom de l'utilisateur, trace ENV100 (type « BL », n° de BL dans ENNDOC,
// RDOSS à 0), BL marqué édité. Objet « Bon de livraison n° … » comme SNDEMAIL d'EXP030CLP.
// =====================================================================
internal sealed class EnvoiBlService(IEditionBl edition, IConsultationBl consultation, IContactsTiers contacts, IMessagerie messagerie,
    IJournalEnvois journal, IUtilisateurs utilisateurs, ISocietes societes, IUtilisateurCourant utilisateur,
    ILogger<EnvoiBlService> journalTechnique) : IEnvoiBl
{
    public Task<OptionsEnvoiBl> OptionsAsync(int numeroBl, CancellationToken ct = default) => OptionsAsync([numeroBl], ct);
    public Task<DocumentGenere> PreparerMessageAsync(int numeroBl, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies,
        CancellationToken ct = default) => PreparerMessageAsync([numeroBl], destinataires, copies, ct);
    public Task EnvoyerAsync(int numeroBl, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies, CancellationToken ct = default) =>
        EnvoyerAsync([numeroBl], destinataires, copies, ct);

    // Envoi groupé : 50 BL au plus par message (pièces jointes)
    internal const int MaximumGroupe = 50;

    public async Task<OptionsEnvoiBl> OptionsAsync(IReadOnlyList<int> numeros, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var bls = await BlsAsync(u, numeros, ct);
        var bl = bls[0];
        var liste = bl.Entete.CompteGeneral == 0 ? []   // BL divers fournisseur : pas de contacts client
            : await contacts.LireAsync(u.Societe, bl.Entete.CompteGeneral, bl.Entete.CompteClient, DocumentEnvoye.BonLivraison, ct);
        var etat = await messagerie.EtatAsync(u.Societe, await utilisateurs.EmailAsync(u.Profil, ct), ct);
        var historique = new List<EnvoiBlJournalise>();
        foreach (var b in bls)
            historique.AddRange((await journal.LireDocumentAsync(u.Societe, TypesEnvoi.Bl, b.Entete.NumeroBl, ct))
                .Select(e => new EnvoiBlJournalise(e.Id, e.Date, e.Profil, e.Canal, e.Statut, e.Destinataires, e.Copies, e.Redirection, e.Erreur,
                    e.AvecPdf, bls.Count > 1 ? b.Entete.NumeroBl : 0)));
        historique.Sort((x, y) => y.Date.CompareTo(x.Date));
        var tous = !liste.Any(c => c.ParDefaut);   // sans contact « par défaut », tous sont proposés (comme pour l'ARC)
        return new OptionsEnvoiBl(liste.Select(c => new ContactBl(c.Nom, c.Email, c.ParDefaut, tous || c.ParDefaut)).ToList(), etat.Disponible,
            etat.Raison, etat.Expediteur, etat.Redirection, historique);
    }

    public async Task<DocumentGenere> PreparerMessageAsync(IReadOnlyList<int> numeros, IReadOnlyList<string> destinataires,
        IReadOnlyList<string> copies, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (message, bls, pdfs) = await MessageAsync(u, numeros, destinataires, copies, ct);
        // Brouillon : rien ne dit qu'il partira, les BL ne sont pas marqués édités
        await TracerAsync(u, message, bls, pdfs, CanauxEnvoi.Outlook, StatutsEnvoi.Prepare, "", "", "");
        return message.VersEml(bls.Count == 1 ? $"BL {bls[0].Entete.NumeroBl}.eml" : $"BL {bls[0].Entete.NumeroBl} et suivants.eml");
    }

    public async Task EnvoyerAsync(IReadOnlyList<int> numeros, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (Adresses(destinataires).Count == 0) throw new RegleMetierException("Choisissez au moins un destinataire.");
        var expediteur = await utilisateurs.EmailAsync(u.Profil, ct);
        var etat = await messagerie.EtatAsync(u.Societe, expediteur, ct);
        if (!etat.Disponible) throw new RegleMetierException(etat.Raison);   // rien n'est tenté, rien n'est tracé
        var (message, bls, pdfs) = await MessageAsync(u, numeros, destinataires, copies, ct);
        try
        {
            await messagerie.EnvoyerAsync(u.Societe, message, expediteur, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TracerAsync(u, message, bls, pdfs, CanauxEnvoi.Smtp, StatutsEnvoi.Echec, etat.Expediteur, etat.Redirection ?? "", ex.Message);
            throw new RegleMetierException(bls.Count == 1 ? $"Le bon de livraison {bls[0].Entete.NumeroBl} n'a pas été envoyé : {ex.Message}"
                : $"Les {bls.Count} bons de livraison n'ont pas été envoyés : {ex.Message}");
        }
        await TracerAsync(u, message, bls, pdfs, CanauxEnvoi.Smtp, etat.Redirection is null ? StatutsEnvoi.Envoye : StatutsEnvoi.Test,
            etat.Expediteur, etat.Redirection ?? "", "");
        foreach (var b in bls) await MarquerEditeAsync(b.Entete.NumeroBl);
    }

    public async Task<DocumentGenere?> PdfEnvoyeAsync(int numeroBl, long id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await ExigerCompletAsync(numeroBl, ct);   // le PDF envoyé contient tout le BL
        return await journal.LirePdfDocumentAsync(u.Societe, id, TypesEnvoi.Bl, numeroBl, ct) is { } pdf ? new DocumentGenere(pdf.Nom, pdf.Contenu) : null;
    }

    private async Task<FicheBl> BlAsync(UtilisateurConnecte u, int numeroBl, CancellationToken ct) =>
        await consultation.LireAsync(numeroBl, ct)
            ?? throw new RegleMetierException($"Le BL {numeroBl} n'existe pas ou ne vous est pas accessible.");

    // BL d'un envoi (sans doublon, dans l'ordre) : tous du même client, comme l'envoi groupé d'EnvoideBL
    private async Task<List<FicheBl>> BlsAsync(UtilisateurConnecte u, IReadOnlyList<int> numeros, CancellationToken ct)
    {
        var liste = numeros.Distinct().ToList();
        if (liste.Count == 0) throw new RegleMetierException("Choisissez au moins un BL.");
        if (liste.Count > MaximumGroupe) throw new RegleMetierException($"Pas plus de {MaximumGroupe} BL par message.");
        var bls = new List<FicheBl>();
        foreach (var n in liste) bls.Add(await BlAsync(u, n, ct));
        if (bls.Select(b => (b.Entete.CompteGeneral, b.Entete.CompteClient)).Distinct().Count() > 1)
            throw new RegleMetierException("Les BL d'un même message doivent être du même client.");
        return bls;
    }

    private async Task ExigerCompletAsync(int numeroBl, CancellationToken ct)
    {
        if (!await edition.CompletAsync(numeroBl, ct))
            throw new RegleMetierException("Vous ne voyez qu'une partie de ce BL : il ne peut être envoyé que par un utilisateur qui le voit en entier.");
    }

    // Message : objet et texte comme l'envoi du RPG, un PDF par BL en pièce jointe
    private async Task<(MessageBrouillon Message, List<FicheBl> Bls, List<PieceJointe> PdfsBl)> MessageAsync(UtilisateurConnecte u, IReadOnlyList<int> numeros,
        IReadOnlyList<string> destinataires, IReadOnlyList<string> copies, CancellationToken ct)
    {
        var bls = await BlsAsync(u, numeros, ct);
        var pieces = new List<PieceJointe>();
        var pdfsBl = new List<PieceJointe>();   // PDF de chaque BL, dans l'ordre des BL (journal ENV100)
        foreach (var b in bls)
        {
            await ExigerCompletAsync(b.Entete.NumeroBl, ct);   // jamais un BL incomplet au client
            var pdf = await edition.EditerAsync(b.Entete.NumeroBl, apercu: false, ct);
            pdfsBl.Add(new PieceJointe(pdf.Nom, pdf.Contenu));
            pieces.Add(pdfsBl[^1]);
            // Remarque de David (13/11) : certificat de conformité et liste de colisage demandés par la fiche client (EnvoideBL)
            foreach (var joint in await edition.DocumentsJointsAsync(b.Entete.NumeroBl, ct))
                pieces.Add(new PieceJointe(joint.Nom, joint.Contenu));
        }
        var a = Adresses(destinataires);
        var cc = Adresses(copies).Except(a, StringComparer.OrdinalIgnoreCase).ToList();
        var societe = await societes.LireNomAsync(u.Societe, ct) ?? "";
        string Libelle(FicheBl b) => $"{b.Entete.NumeroBl}{(b.Entete.DateExpedition is { } d ? $" du {d:dd/MM/yyyy}" : "")}";
        var (objet, phrase) = bls.Count == 1
            ? ($"Bon de livraison n° {bls[0].Entete.NumeroBl}", $"le bon de livraison n° {Libelle(bls[0])}")
            : ($"Bons de livraison n° {string.Join(", ", bls.Select(b => b.Entete.NumeroBl))}",
               $"les bons de livraison :\r\n{string.Join("\r\n", bls.Select(b => $"- n° {Libelle(b)}"))}\r\n");
        var texte = $"Bonjour,\r\n\r\nVeuillez trouver ci-joint {phrase}.\r\n\r\nCordialement,\r\n{societe}".TrimEnd();
        return (new MessageBrouillon(a, cc, objet, texte, pieces), bls, pdfsBl);
    }

    // Adresses valides, sans doublon (séparateurs ; et ,) ; aussi utilisé par l'écran pour afficher les mêmes destinataires
    internal static List<string> Adresses(IEnumerable<string> saisies) =>
        saisies.SelectMany(x => (x ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(x => MailAddress.TryCreate(x, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // Le journal ne fait jamais échouer un envoi déjà parti
    // Une trace par BL (le PDF du BL ; ses documents joints partent dans le message), toutes avec le même identifiant de message
    private async Task TracerAsync(UtilisateurConnecte u, MessageBrouillon message, List<FicheBl> bls, List<PieceJointe> pdfs, string canal,
        string statut, string expediteur, string redirection, string erreur)
    {
        try
        {
            var id = Guid.NewGuid().ToString("N");
            await journal.EcrireAsync([.. bls.Select((bl, i) =>
            {
                var pdf = pdfs[i];
                return new EnvoiDocument(u.Societe, id, u.Profil, TypesEnvoi.Bl, 0, "",
                    bl.Entete.CompteGeneral, bl.Entete.CompteClient, canal, statut, expediteur, message.Destinataires, message.Copies, redirection,
                    message.Objet, erreur, pdf.Nom, pdf.Contenu, Document: bl.Entete.NumeroBl);
            })], CancellationToken.None);
        }
        catch (Exception ex)
        {
            journalTechnique.LogWarning(ex, "Journal des envois (ENV100) non écrit pour les BL {Bls}", string.Join(", ", bls.Select(b => b.Entete.NumeroBl)));
        }
    }

    // BL envoyé = BL édité (EXP030 en mode PDF posait la même marque). Le message est déjà parti : un échec est seulement signalé
    private async Task MarquerEditeAsync(int numeroBl)
    {
        try { await edition.MarquerEditeAsync(numeroBl, CancellationToken.None); }
        catch (Exception ex) { journalTechnique.LogWarning(ex, "BL {Bl} envoyé mais non marqué édité", numeroBl); }
    }
}
