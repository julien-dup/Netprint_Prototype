using System.Net.Mail;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// BAG (bon à graver) d'un article sur un dossier de fabrication (DOS595, lot P7b ; AB009, ABCONTB) : cycles d'épreuve avec
// réception prévue / réelle des documents, envoi prévu / réel du BAG, relance (date ou nombre de jours), retour, observation et
// code action (blanc en cours, O validé, M modification demandée) ; deux observations BAG de l'article sur le dossier ;
// interlocuteurs BAG du dossier (mode d'envoi, suivi par, interlocuteur client, 4 e-mails), envoyés à CloudFlow par l'export.
// Pour les clients sans CloudFlow, tout se saisit ici ; avec CloudFlow, les retours (JDF201) arrivent dans les mêmes lignes.
// Article à blanc : BAG du dossier (commande simple, appel depuis DOS510).
// Contrôles (SPCTL) : retour après l'envoi réel ; action obligatoire avec un retour, O exige un retour ; après une ligne O, plus
// de ligne ; relance par date ou par nombre de jours ; e-mails (format, doublon, interlocuteur).
// Enregistrement (SPSOR), une transaction : lignes AB009 modifiées sur place, nouvelles numérotées à la suite, retirées
// supprimées (le RPG supprimait tout et renumérotait les 5 lignes affichées, perdant les plus anciennes) ; ligne sans aucune
// date refusée (le RPG la perdait sans message) ; AB001 « avec BAT » ; agenda EVE100 9001 / 9012 / 9013 ; événements du dossier
// RBAT (retour OK ou NON OK : le RPG annonçait toujours OK) et EEPR (AB0019) ; marqueur BAT (commande simple : une ligne DIR100 par
// envoi ; OF : statut consolidé DIR200) ; historique DOS040 « BT ».
// Non repris : e-mails internes de TRTMSG (destinataires DOS030), lettre BAT imprimée (DOS595P) : à faire.
// =====================================================================
public interface IBagDossier
{
    Task<BagLu?> LireAsync(int numero, string cle, string article, string indice, CancellationToken ct = default);

    Task EnregistrerAsync(int numero, string cle, string article, string indice, SaisieBag saisie, string empreinte, CancellationToken ct = default);
}

public sealed record BagLu(int Numero, string Cle, TypeDossier Type, string DesignationDossier, string Article, string Indice, string DesignationArticle,
    string ReferenceImprimee, IReadOnlyList<string> ObservationsArticle, bool Solde, bool Modifiable, string EmailInterlocuteur, string EmailSuiviPar,
    SaisieBag Saisie, string Empreinte);

public sealed class SaisieBag
{
    public const int EmailsMax = 4;

    public List<CycleBag> Cycles { get; set; } = [];
    public string Observation1 { get; set; } = "";
    public string Observation2 { get; set; } = "";
    public string ModeEnvoi { get; set; } = "1";              // F1ENVOI : 1 mail, 2 web, 3 ADV
    public string SuiviPar { get; set; } = "";                // F1SUIVI : profil
    public string Interlocuteur { get; set; } = "";           // F1NINT
    public string[] Emails { get; set; } = [.. Enumerable.Repeat("", EmailsMax)];

    public SaisieBag Copier()
    {
        var s = (SaisieBag)MemberwiseClone();
        (s.Cycles, s.Emails) = ([.. Cycles.Select(c => c.Copier())], [.. Emails]);
        return s;
    }
}

public sealed class CycleBag
{
    public int Ligne { get; set; }                            // F9LIG ; 0 : nouvelle ligne
    public DateOnly? DocumentsPrevus { get; set; }            // F9DTRP
    public DateOnly? DocumentsRecus { get; set; }             // F9DTRR
    public DateOnly? EnvoiPrevu { get; set; }                 // F9DTEP
    public DateOnly? EnvoiReel { get; set; }                  // F9DTER
    public DateOnly? Relance { get; set; }                    // F9DTL
    public int? JoursRelance { get; set; }                    // F9NJRL
    public DateOnly? Retour { get; set; }                     // F9DTR
    public string Observation { get; set; } = "";             // F9OBS
    public string Action { get; set; } = "";                  // F9ACT : blanc, O, M

    public bool Vide => DocumentsPrevus is null && DocumentsRecus is null && EnvoiPrevu is null && EnvoiReel is null && Relance is null
                        && JoursRelance is not > 0 && Retour is null && Observation == "" && Action == "";
    public bool AvecDate => DocumentsPrevus is not null || DocumentsRecus is not null || EnvoiPrevu is not null || EnvoiReel is not null || Retour is not null;

    public CycleBag Copier() => (CycleBag)MemberwiseClone();
}

// Ligne : index du cycle (-1 : en-tête et interlocuteurs) ; Zone : Retour, Action, Relance, Ligne, Email (Position 0 à 3)…
public sealed record ErreurBag(int Ligne, string Zone, int Position, string Message);

public sealed class SaisieBagInvalideException(IReadOnlyList<ErreurBag> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurBag> Erreurs { get; } = erreurs;
}

internal sealed class BagDossierService(BagDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur,
    MessagesEvenements messages)
    : IBagDossier
{
    public async Task<BagLu?> LireAsync(int numero, string cle, string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), Code(article), Code(indice),
            await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Saisie) };
    }

    public async Task EnregistrerAsync(int numero, string cle, string article, string indice, SaisieBag saisie, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var c = UrlsProduction.CleLue(cle);
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, c, Code(article), Code(indice), representant, ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{c} n'existe plus ou ne vous est pas accessible.");
        if (lu.Solde) throw new RegleMetierException("Le dossier est soldé : son BAG ne peut plus être modifié.");
        var s = Normaliser(saisie);
        var erreurs = Controler(s, lu.EmailInterlocuteur);
        if (erreurs.Count > 0) throw new SaisieBagInvalideException(erreurs);
        var evenements = new List<EvenementDossier>();
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, c, Code(article), Code(indice), s, empreinte, Empreinte, representant, ct, evenements);
        messages.Soumettre(u.Societe, u.Profil, numero, c, evenements);                 // TRTMSG, après la transaction
    }

    // Article et indice de l'adresse : « _ » = blanc (BAG du dossier)
    internal static string Code(string? v) => UrlsProduction.CodeLu(v);

    internal static string Empreinte(SaisieBag s) =>
        string.Join("§", s.Cycles.Where(c => !c.Vide).Select(c => string.Join("|", c.Ligne, c.DocumentsPrevus, c.DocumentsRecus, c.EnvoiPrevu, c.EnvoiReel, c.Relance,
            c.JoursRelance, c.Retour, c.Observation, c.Action)))
        + $"§{s.Observation1}|{s.Observation2}|{s.ModeEnvoi}|{s.SuiviPar}|{s.Interlocuteur}|{string.Join(",", s.Emails)}";

    // Blancs retirés, action en majuscules ; les lignes entièrement vides restent (index des erreurs = index de l'écran) et ne sont
    // pas enregistrées
    internal static SaisieBag Normaliser(SaisieBag saisie)
    {
        var s = saisie.Copier();
        foreach (var c in s.Cycles)
        {
            (c.Observation, c.Action) = (c.Observation.Trim(), c.Action.Trim().ToUpperInvariant());
            if (c.JoursRelance is not > 0) c.JoursRelance = null;
        }
        (s.Observation1, s.Observation2, s.SuiviPar, s.Interlocuteur) =
            (s.Observation1.Trim(), s.Observation2.Trim(), s.SuiviPar.Trim().ToUpperInvariant(), s.Interlocuteur.Trim());
        s.ModeEnvoi = s.ModeEnvoi.Trim();
        s.Emails = [.. Enumerable.Range(0, SaisieBag.EmailsMax).Select(i => (i < saisie.Emails.Length ? saisie.Emails[i] : null)?.Trim() ?? "")];
        return s;
    }

    internal static List<ErreurBag> Controler(SaisieBag s, string emailInterlocuteur)
    {
        var erreurs = new List<ErreurBag>();
        var valide = false;
        for (var i = 0; i < s.Cycles.Count; i++)
        {
            var c = s.Cycles[i];
            if (c.Vide) continue;                                   // ligne vidée : supprimée à l'enregistrement
            if (valide)
            {
                erreurs.Add(new(i, "Ligne", 0, "Le BAG est validé (action O) sur une ligne précédente : pas de ligne après."));
                continue;
            }
            if (!c.AvecDate)
                erreurs.Add(new(i, "Ligne", 0, "Une ligne de BAG demande au moins une date (documents, envoi ou retour)."));
            if (c.Retour is { } r && c.EnvoiReel is { } e && r < e)
                erreurs.Add(new(i, "Retour", 0, "La date de retour précède l'envoi du BAG."));
            if (c.Action is not ("" or "O" or "M"))
                erreurs.Add(new(i, "Action", 0, "Action : blanc (en cours), O (validé) ou M (modification demandée)."));
            else if (c.Retour is not null && c.Action == "")
                erreurs.Add(new(i, "Action", 0, "Un retour demande une action (O validé ou M modification)."));
            else if (c.Action == "O" && c.Retour is null)
                erreurs.Add(new(i, "Retour", 0, "Un BAG validé demande sa date de retour."));
            if (c.Relance is not null && c.JoursRelance is > 0)
                erreurs.Add(new(i, "Relance", 0, "Relance : une date ou un nombre de jours, pas les deux."));
            if (c.Observation.Length > 30) erreurs.Add(new(i, "Observation", 0, "L'observation fait 30 caractères au plus."));
            if (c.JoursRelance > 99) erreurs.Add(new(i, "Relance", 0, "Le nombre de jours de relance va jusqu'à 99."));
            valide = c.Action == "O";
        }
        if ((s.Observation1 != "" || s.Observation2 != "") && s.Cycles.All(c => c.Vide))
            erreurs.Add(new(-1, "Observations", 0, "Les observations BAG s'enregistrent avec les cycles : ajoutez un cycle."));
        if (s.Observation1.Length > 40 || s.Observation2.Length > 40)
            erreurs.Add(new(-1, "Observations", 0, "Les observations BAG font 40 caractères au plus."));
        if (s.ModeEnvoi is not ("1" or "2" or "3"))
            erreurs.Add(new(-1, "ModeEnvoi", 0, "Mode d'envoi : 1 mail, 2 web ou 3 ADV."));
        if (s.SuiviPar.Length > 10) erreurs.Add(new(-1, "SuiviPar", 0, "« Suivi par » est un profil de 10 caractères au plus."));
        if (s.Interlocuteur.Length > 39) erreurs.Add(new(-1, "Interlocuteur", 0, "L'interlocuteur fait 39 caractères au plus."));
        for (var n = 0; n < SaisieBag.EmailsMax; n++)
        {
            var m = s.Emails[n];
            if (m == "") continue;
            if (m.Length > 50 || !MailAddress.TryCreate(m, out _))
                erreurs.Add(new(-1, "Email", n, $"L'e-mail {n + 1} n'est pas une adresse valide."));
            else if (string.Equals(m, emailInterlocuteur, StringComparison.OrdinalIgnoreCase))
                erreurs.Add(new(-1, "Email", n, $"L'e-mail {n + 1} est déjà celui de l'interlocuteur."));
            else if (s.Emails.Take(n).Any(x => string.Equals(x, m, StringComparison.OrdinalIgnoreCase)))
                erreurs.Add(new(-1, "Email", n, $"L'e-mail {n + 1} est saisi deux fois."));
        }
        return erreurs;
    }

    // Texte de l'événement du dossier (TRTMSG, travail DOS595) : FATXT1 et FATXT2
    internal static (string Texte1, string Texte2) TexteEvenement(string type, DateOnly date, string action, bool commandeSimple, string article,
        string indice, string observation)
    {
        var jour = $"{date.Day}/{date.Month:00}/{date.Year % 100:00}";
        var texte1 = type == "RBAT" ? $"RETOUR BAG {(action == "M" ? "NON OK" : "OK")} le {jour}" : $"Epreuve envoyee le {jour}";
        var texte2 = commandeSimple ? observation : $"Article : {article.PadRight(15).TrimEnd()}{indice.PadRight(2)}, {observation}".TrimEnd();
        return (texte1, texte2);
    }
}
