using Microsoft.Extensions.Logging;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Messagerie;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Travaux;
using Microsoft.Extensions.DependencyInjection;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// E-mails internes des événements d'un dossier (TRTMSG, lot P7f) : après l'enregistrement d'un BAG (RBAT, EEPR) ou d'une
// maquette (EEPR, RMAQ), message aux destinataires paramétrés pour le type d'événement (DOS030) :
//   - le fabricant du dossier si TEEMFA = O (profil des initiales AB001.CCINAT, e-mail AI00F.ACMEL) ;
//   - le représentant si TEEMRP = O (e-mail du profil B000F.IPROF, sinon B000F.IEMAIL), s'il n'est pas déjà prévenu comme fabricant ;
//   - les profils TEPRF1 à 5 si TEEMPR = O, sauf le fabricant et le représentant déjà prévenus.
// Expéditeur : l'utilisateur (AI00F.ACMEL de son profil), sinon celui de la société (messagerie du Noyau). Objet et texte repris
// de TRTMSG ; un message par événement. Envoi par la file des travaux de fond après la transaction (le RPG soumettait un SNDEMAIL) : un envoi
// impossible (messagerie désactivée, serveur) est tracé et n'annule ni l'enregistrement ni les autres messages.
// =====================================================================
public sealed record EvenementDossier(string Type, string Texte1, string Texte2);

internal sealed record Destinataire(string Profil, string Nom, string Email);

// TEEMFA / TEEMRP / TEEMPR, profils TEPRF1-5 et libellé du type (TELIB)
internal sealed record ParametresMessage(bool Fabricant, bool Representant, bool Profils, IReadOnlyList<string> ProfilsPrevenus, string Libelle);

internal sealed class MessagesEvenements(MessagesEvenementsDb2 donnees, IMessagerie messagerie, ILogger<MessagesEvenements> journal,
    IFileTravaux? travaux = null)
{
    // Envoi en travail de fond (comme le SNDEMAIL soumis par le RPG) : l'enregistrement validé n'attend pas le serveur de messagerie.
    // Le travail a ses propres services : ceux de l'écran sont libérés dès que l'onglet se ferme.
    public void Soumettre(int societe, string profil, int numero, string cle, IReadOnlyList<EvenementDossier> evenements)
    {
        if (evenements.Count == 0) return;
        if (travaux is null)
        {
            // Hors application (tests) : pas de file
            _ = Task.Run(() => EnvoyerAsync(societe, profil, numero, cle, evenements, CancellationToken.None));
            return;
        }
        travaux.Soumettre($"E-mails des événements du dossier {numero}/{cle}".TrimEnd('/'),
            (services, ct) => services.GetRequiredService<MessagesEvenements>().EnvoyerAsync(societe, profil, numero, cle, evenements, ct));
    }

    // Un message par événement ; un envoi impossible est tracé et n'empêche pas les suivants
    public async Task EnvoyerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<EvenementDossier> evenements, CancellationToken ct)
    {
        if (evenements.Count == 0) return;
        MessagesEvenementsDb2.Contexte? contexte;
        try { contexte = await donnees.ContexteAsync(societe, profil, numero, cle, ct); }
        catch (Exception ex)
        {
            journal.LogWarning(ex, "E-mails internes des événements du dossier {Numero}/{Cle} non envoyés", numero, cle);
            return;
        }
        if (contexte is null) return;
        var parType = new Dictionary<string, (ParametresMessage? Parametres, IReadOnlyDictionary<string, Destinataire> Profils)>();
        foreach (var e in evenements)
            try
            {
                if (!parType.TryGetValue(e.Type, out var lus))
                {
                    var p = await donnees.ParametresAsync(societe, e.Type, ct);              // DOS030 lu une fois par type
                    parType[e.Type] = lus = (p, p is null ? new Dictionary<string, Destinataire>() : await donnees.ProfilsAsync(p.ProfilsPrevenus, ct));
                }
                if (lus.Parametres is null) continue;                                    // type non paramétré : rien
                var destinataires = Destinataires(lus.Parametres, contexte.Fabricant, contexte.Representant, lus.Profils);
                if (destinataires.Count == 0) continue;
                var (objet, texte) = Message(e, lus.Parametres.Libelle, numero, cle, contexte.Designation, contexte.Client);
                await messagerie.EnvoyerAsync(societe, new MessageBrouillon([.. destinataires.Select(d => d.Email)], [], objet, texte, []),
                    contexte.Expediteur == "" ? null : contexte.Expediteur, ct);
            }
            catch (Exception ex)
            {
                journal.LogWarning(ex, "E-mail interne {Type} du dossier {Numero}/{Cle} non envoyé", e.Type, numero, cle);
            }
    }

    // TRTMSG : fabricant, représentant (s'il n'est pas le fabricant), puis profils (sans ceux déjà prévenus), e-mail renseigné
    internal static List<Destinataire> Destinataires(ParametresMessage p, Destinataire? fabricant, Destinataire? representant,
        IReadOnlyDictionary<string, Destinataire> profils)
    {
        var liste = new List<Destinataire>();
        if (p.Fabricant && fabricant is { Email: not "" }) liste.Add(fabricant);
        if (p.Representant && representant is { Email: not "" } && (representant.Profil == "" || liste.All(d => d.Profil != representant.Profil)))
            liste.Add(representant);
        if (p.Profils)
            foreach (var code in p.ProfilsPrevenus.Where(x => x != ""))
                if (liste.All(d => d.Profil != code) && profils.TryGetValue(code, out var d) && d.Email != "") liste.Add(d);
        return [.. liste.DistinctBy(d => d.Email.ToLowerInvariant())];
    }

    // Objet : texte de l'événement de retour BAG (« Retour BAG OK 24728/V (client) observation »), sinon « Dossier n/clé : désignation
    // (client) » ; suivi du libellé du type d'événement. Texte : les deux lignes de l'événement du dossier
    internal static (string Objet, string Texte) Message(EvenementDossier e, string libelle, int numero, string cle, string designation, string client)
    {
        var dossier = $"{numero}/{cle}".TrimEnd('/');
        var objet = e.Type == "RBAT"
            ? $"{(e.Texte1.Contains("NON OK") ? "Retour BAG NON OK" : "Retour BAG OK")} {dossier} ({client})"
            : $"Dossier {dossier} : {designation} ({client})";
        if (libelle != "") objet += $" : {libelle}";
        var texte = string.Join("\n", new[] { e.Texte1, e.Texte2, e.Type == "RMAQ" || e.Type == "EEPR" && e.Texte1.StartsWith("Tracé") ? $"Client : {client}" : "" }
            .Where(t => t.Trim() != ""));
        return (objet, texte);
    }
}
