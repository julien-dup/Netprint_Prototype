using System.Net.Mail;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Outillage d'un dossier de fabrication (DOSAFC, lot P7a ; historique de composition AFC020) : une ligne par article géré en
// stock (1re ligne AB0020 de l'article + indice) avec box, réf. client, format (3 cotes), date du BAT découpe, 5 fers à dorer
// et 5 outils de gaufrage ; e-mails d'envoi du BAG du dossier (ABCONTB). Ligne sans historique pré-remplie selon
// DOS006.PUBOX : « 2 » (article) depuis l'article et ses outils SPF025 classés par destination FOU010 ; « 1 » (fiche de
// composition) depuis le dernier historique de la même fiche et du même article, à défaut de la même fiche sur un autre dossier.
// Contrôles (DOSAFC SPCTL / ECR02 / ECR03) : outil connu de FOU010 et destiné à la dorure (D) ou au gaufrage (G, R, E, A),
// pour les 5 positions (le RPG refusait E et A en gaufrage 4 et ne contrôlait pas l'existence des outils 3 à 5) ; avec
// PUBOX = 1, article avec une fiche de composition existante ; e-mails différents de celui du contact du dossier et entre eux.
// Enregistrement : une transaction, sous verrou du dossier et contrôle d'empreinte ; chaque ligne affichée remplace son
// historique (le RPG vidait tout le dossier et perdait les lignes non affichées) avec la fiche actuelle de l'article et la date
// du jour ; ABCONTB écrite si les e-mails changent.
// Non repris : appel de la fiche de composition (AFC010, option F) : écran à part, à faire.
// =====================================================================
public interface IOutillageDossier
{
    Task<OutillageLu?> LireAsync(int numero, string cle, CancellationToken ct = default);

    Task EnregistrerAsync(int numero, string cle, SaisieOutillage saisie, string empreinte, CancellationToken ct = default);
}

public sealed record OutillageLu(int Numero, string Cle, string Designation, bool Solde, bool Modifiable, bool ParFicheComposition,
    string EmailContact, IReadOnlyList<string> EmailsBag, IReadOnlyDictionary<string, string> Outils, SaisieOutillage Saisie, string Empreinte);

public sealed class SaisieOutillage
{
    public const int EmailsMax = 4;

    public List<LigneOutillage> Lignes { get; set; } = [];
    public string[] Emails { get; set; } = [.. Enumerable.Repeat("", EmailsMax)];

    public SaisieOutillage Copier() => new() { Lignes = [.. Lignes.Select(l => l.Copier())], Emails = [.. Emails] };
}

public sealed class LigneOutillage
{
    public const int OutilsMax = 5;

    public int Ligne { get; set; }                       // LALIG de la 1re ligne AB0020 de l'article
    public string Article { get; set; } = "";
    public string Indice { get; set; } = "";
    public string Designation { get; set; } = "";
    public int Fiche { get; set; }                       // fiche de composition actuelle de l'article (SPF010.ANFICO)
    public bool FicheExiste { get; set; }                // présente dans AFC010 (sinon article en rouge, R8)
    public bool Historique { get; set; }                 // ligne AFC020 déjà enregistrée (sinon pré-remplie)
    public string Box { get; set; } = "";
    public string ReferenceClient { get; set; } = "";
    public decimal? Format1 { get; set; }               // cotes NUMERIC(6, 2) : 9 999,99 au plus
    public decimal? Format2 { get; set; }
    public decimal? Format3 { get; set; }
    public DateOnly? DateBat { get; set; }
    public string[] Fers { get; set; } = [.. Enumerable.Repeat("", OutilsMax)];
    public string[] Gaufrages { get; set; } = [.. Enumerable.Repeat("", OutilsMax)];

    public LigneOutillage Copier()
    {
        var l = (LigneOutillage)MemberwiseClone();
        (l.Fers, l.Gaufrages) = ([.. Fers], [.. Gaufrages]);
        return l;
    }
}

// Ligne : index dans la saisie (-1 : e-mails) ; Zone : Fers / Gaufrages (avec Position 0 à 4), Fiche, Email (Position 0 à 3)…
public sealed record ErreurOutillage(int Ligne, string Zone, int Position, string Message);

public sealed class SaisieOutillageInvalideException(IReadOnlyList<ErreurOutillage> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurOutillage> Erreurs { get; } = erreurs;
}

internal sealed class OutillageDossierService(OutillageDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IOutillageDossier
{
    public static readonly string[] DestinationsGaufrage = ["G", "R", "E", "A"];

    public async Task<OutillageLu?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = EmpreinteStockee(lu.Saisie) };
    }

    public async Task EnregistrerAsync(int numero, string cle, SaisieOutillage saisie, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var c = UrlsProduction.CleLue(cle);
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, c, representant, ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{c} n'existe plus ou ne vous est pas accessible.");
        if (lu.Solde) throw new RegleMetierException("Le dossier est soldé : son outillage ne peut plus être modifié.");
        var s = Normaliser(saisie);
        // Seules les zones saisissables viennent de l'écran ; articles, fiches et n° de ligne restent ceux de la base
        var actuelles = lu.Saisie.Lignes.ToDictionary(l => l.Ligne);
        if (s.Lignes.Any(l => !actuelles.ContainsKey(l.Ligne)) || s.Lignes.Count != actuelles.Count)
            throw new RegleMetierException("Les articles du dossier ont changé depuis l'ouverture : rechargez l'outillage.");
        foreach (var l in s.Lignes)
        {
            var a = actuelles[l.Ligne];
            (l.Article, l.Indice, l.Designation, l.Fiche, l.FicheExiste, l.Historique) = (a.Article, a.Indice, a.Designation, a.Fiche, a.FicheExiste, a.Historique);
        }
        var outils = await donnees.OutilsAsync(u.Societe, s.Lignes.SelectMany(l => l.Fers.Concat(l.Gaufrages)), ct);
        var erreurs = Controler(s, lu.ParFicheComposition, lu.EmailContact, outils.ToDictionary(o => o.Key, o => o.Value.Destination));
        if (erreurs.Count > 0) throw new SaisieOutillageInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, numero, c, s, empreinte, EmpreinteStockee, representant, ct);
    }

    // Empreinte de tout ce qui est affiché (modifications non enregistrées au retour)
    internal static string Empreinte(SaisieOutillage s) => string.Join("§", s.Lignes.OrderBy(l => l.Ligne).Select(EmpreinteLigne))
        + "§" + string.Join(",", s.Emails);

    // Concurrence : seulement ce qui est enregistré pour ce dossier. Les valeurs proposées d'une ligne sans historique viennent de
    // l'article ou d'autres dossiers : leur changement ne doit pas faire refuser l'enregistrement
    internal static string EmpreinteStockee(SaisieOutillage s) =>
        string.Join("§", s.Lignes.OrderBy(l => l.Ligne).Select(l => l.Historique ? EmpreinteLigne(l) : $"{l.Ligne}|proposée"))
        + "§" + string.Join(",", s.Emails);

    internal static string EmpreinteLigne(LigneOutillage l) => string.Join("|", l.Ligne, l.Historique, l.Box, l.ReferenceClient, l.Format1,
        l.Format2, l.Format3, l.DateBat, string.Join(",", l.Fers), string.Join(",", l.Gaufrages));

    // Blancs retirés, codes d'outils et e-mails en majuscules / minuscules comme le 5250 les stocke (outils en majuscules)
    internal static SaisieOutillage Normaliser(SaisieOutillage saisie)
    {
        static string[] Outils(string[]? t) =>
            [.. Enumerable.Range(0, LigneOutillage.OutilsMax).Select(i => (t is not null && i < t.Length ? t[i] : null)?.Trim().ToUpperInvariant() ?? "")];
        var s = saisie.Copier();
        foreach (var l in s.Lignes)
        {
            (l.Box, l.ReferenceClient) = (l.Box.Trim(), l.ReferenceClient.Trim());
            (l.Fers, l.Gaufrages) = (Outils(l.Fers), Outils(l.Gaufrages));
            (l.Format1, l.Format2, l.Format3) = (l.Format1 is > 0 ? l.Format1 : null, l.Format2 is > 0 ? l.Format2 : null, l.Format3 is > 0 ? l.Format3 : null);
        }
        s.Emails = [.. Enumerable.Range(0, SaisieOutillage.EmailsMax).Select(i => (i < saisie.Emails.Length ? saisie.Emails[i] : null)?.Trim() ?? "")];
        return s;
    }

    // Outils : code → destination FOU010 (DGDEST)
    internal static List<ErreurOutillage> Controler(SaisieOutillage s, bool parFiche, string emailContact, IReadOnlyDictionary<string, string> outils)
    {
        var erreurs = new List<ErreurOutillage>();
        for (var i = 0; i < s.Lignes.Count; i++)
        {
            var l = s.Lignes[i];
            if (parFiche && l.Fiche == 0)
                erreurs.Add(new(i, "Fiche", 0, $"L'article {l.Article} n'a pas de fiche de composition (outillage porté par la fiche)."));
            else if (parFiche && !l.FicheExiste)
                erreurs.Add(new(i, "Fiche", 0, $"La fiche de composition {l.Fiche} de l'article {l.Article} n'existe pas."));
            if (l.Box.Length > 15) erreurs.Add(new(i, "Box", 0, "Le n° de box fait 15 caractères au plus."));
            if (l.ReferenceClient.Length > 15) erreurs.Add(new(i, "ReferenceClient", 0, "La réf. client fait 15 caractères au plus."));
            if (new[] { l.Format1, l.Format2, l.Format3 }.Any(f => f > 9_999.99m || f != null && decimal.Round(f.Value, 2) != f))
                erreurs.Add(new(i, "Format", 0, "Une cote du format va jusqu'à 9 999,99 (2 décimales)."));
            for (var n = 0; n < LigneOutillage.OutilsMax; n++)
            {
                Outil(i, "Fers", n, l.Fers[n], ["D"], "à la dorure");
                Outil(i, "Gaufrages", n, l.Gaufrages[n], DestinationsGaufrage, "au gaufrage");
            }
        }
        for (var n = 0; n < SaisieOutillage.EmailsMax; n++)
        {
            var e = s.Emails[n];
            if (e == "") continue;
            if (e.Length > 50 || !MailAddress.TryCreate(e, out _))
                erreurs.Add(new(-1, "Email", n, $"L'e-mail {n + 1} n'est pas une adresse valide."));
            else if (string.Equals(e, emailContact, StringComparison.OrdinalIgnoreCase))
                erreurs.Add(new(-1, "Email", n, $"L'e-mail {n + 1} est déjà celui du contact du dossier."));
            else if (s.Emails.Take(n).Any(x => string.Equals(x, e, StringComparison.OrdinalIgnoreCase)))
                erreurs.Add(new(-1, "Email", n, $"L'e-mail {n + 1} est saisi deux fois."));
        }
        return erreurs;

        void Outil(int ligne, string zone, int n, string code, string[] destinations, string usage)
        {
            if (code == "") return;
            var libelle = zone == "Fers" ? "fer à dorer" : "outil de gaufrage";
            if (!outils.TryGetValue(code, out var destination))
                erreurs.Add(new(ligne, zone, n, $"L'outil {code} ({libelle} {n + 1}) n'existe pas."));
            else if (!destinations.Contains(destination))
                erreurs.Add(new(ligne, zone, n, $"L'outil {code} ({libelle} {n + 1}) n'est pas destiné {usage}."));
        }
    }

    // Pré-remplissage PUBOX = 2 (RechDossier) : outils de l'article classés par destination, 5 de chaque au plus, inconnus ignorés
    internal static (string[] Fers, string[] Gaufrages) OutilsArticle(IEnumerable<string> outilsArticle, IReadOnlyDictionary<string, string> destinations)
    {
        var fers = new List<string>();
        var gaufrages = new List<string>();
        foreach (var o in outilsArticle)
        {
            if (!destinations.TryGetValue(o, out var d)) continue;
            if (d == "D" && fers.Count < LigneOutillage.OutilsMax) fers.Add(o);
            else if (DestinationsGaufrage.Contains(d) && gaufrages.Count < LigneOutillage.OutilsMax) gaufrages.Add(o);
        }
        static string[] Cinq(List<string> l) => [.. l.Concat(Enumerable.Repeat("", LigneOutillage.OutilsMax - l.Count))];
        return (Cinq(fers), Cinq(gaufrages));
    }
}
