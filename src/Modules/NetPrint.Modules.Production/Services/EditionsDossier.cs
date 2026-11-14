using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Impressions;
using NetPrint.Noyau.Articles;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Éditions d'un dossier de fabrication (lot P6e), en PDF natif (Socle Documents) :
// - articles à fabriquer (DOS514P), commune à toutes les éditions d'OF (DOS510 / DOS500S l'appellent quand « articles »
//   est coché, quel que soit le type d'édition) ;
// - répartition des articles par planche (DOSREPP), éditée avec les types DNOR et DKE2.
// Lecture seule, comme le RPG. Droit : option « Édition » de PRT000P1 (programme des dossiers).
// =====================================================================
public interface IEditionsDossier
{
    Task<DocumentGenere> ArticlesAFabriquerAsync(int numero, string cle, CancellationToken ct = default);
    Task<DocumentGenere> RepartitionAsync(int numero, string cle, CancellationToken ct = default);
    Task<bool> PeutEditerAsync(CancellationToken ct = default);      // boutons « Éditer » affichés seulement avec le droit
}

public sealed record EnteteEditionOf(int Numero, string Cle, int CompteGeneral, int CompteClient, string Client, string Designation1,
    string Designation2, string Modification, DateOnly? MiseADisposition, DateTime Edition, string Modele = "")
{
    public string Dossier => Cle == "" ? $"{Numero:00000}" : $"{Numero:00000}/{Cle}";
    public string CodeBarre => $"{Numero:00000}{(Cle == "" ? " " : Cle)}";   // DOSSIE : n° sur 5 + clé (DOS51401)
}

// --- Articles à fabriquer (DOS514P) ---

public sealed record ModeleArticlesAFabriquer(EnteteEditionOf Entete, bool UneParPage, IReadOnlyList<ArticleEdite> Articles);

public sealed record ArticleEdite(string Article, string Indice, string Designation, string ReferenceImprimee, string Norme, int Produit, bool Bag,
    string Conditionnement, string MatiereUc, string Structure, string Box, string Ean, string ReferenceCouleur,
    IReadOnlyList<string> DescriptionTechnique, IReadOnlyList<string> ObservationsBag, IReadOnlyList<string> DonneesFabrication,
    string SensEnroulement, string BoxFicheComposition, IReadOnlyList<LigneArticleEditee> Lignes)
{
    public string CodeBarre => Article + Indice;
    public long TotalLance => Lignes.Sum(l => l.Quantite);
    public bool AvecTotal => Lignes.Count > 1 && TotalLance != 0;                // SPTOT8 : « TOTAL LANCEE »
}

// LimiteP1 : quantité affectée (LAQTEA) imprimée sous les livraisons si DOS005.POPT07 = O ; Fers : outillage de la fiche de composition
public sealed record LigneArticleEditee(long Quantite, string Commande, string ReferenceCommande, DateOnly? MiseADisposition,
    IReadOnlyList<string> TextesCommande, IReadOnlyList<LivraisonEditee> Livraisons, string Depot, IReadOnlyList<FerEdite> Fers, long? LimiteP1 = null)
{
    public long? TotalCommande => Livraisons.Count > 1 ? Livraisons.Sum(l => l.Quantite) : null;
}

// Fer à dorer (Dorer) ou à gaufrer de la fiche de composition AFC020, désigné par FOU010
public sealed record FerEdite(bool Dorer, string Code, string Designation);

public sealed record LivraisonEditee(DateOnly? Date, bool ALaDemande, long Quantite, long QuantiteMax, string Appel, string Destinataire, string Ville);

// --- Répartition (DOSREPP) ---

public sealed record ModeleRepartitionEditee(EnteteEditionOf Entete, int? Etude, string DesignationEtude, int NombrePlanches,
    IReadOnlyList<PlancheRepartition> Planches, IReadOnlyList<LigneRepartitionEditee> Lignes, IReadOnlyList<int>? Vides, TotauxRepartition Totaux,
    IReadOnlyList<ConditionnementEdite> Conditionnements, IReadOnlyList<DorureEditee> Dorures)
{
    public long TotalQuantite => Lignes.Sum(l => l.Quantite);
}

public sealed record LigneRepartitionEditee(long Quantite, string Article, string Indice, string Designation, string ReferenceImprimee,
    string Matiere, int Emballage, IReadOnlyList<int> Poses, int MatiereUc = 0)
{
    // NB caisses : quantité / emballage, arrondi au supérieur (DOSREPP, DSCAIS)
    public long Caisses => Emballage > 0 ? (Quantite + Emballage - 1) / Emballage : 0;
}

// Conditionnement (DOSREPP, si DOS005.PIGNOR <> O) : nombre d'UC par matière d'emballage et quantité par UC
public sealed record ConditionnementEdite(long Caisses, int Matiere, string LibelleMatiere, int Par);

// Dorure du devis (DOSREPP) : laize, matière, rouleaux, m², avance, nombre de bobines, n° d'élément
public sealed record DorureEditee(int Element, decimal Laize, int Matiere, string LibelleMatiere, decimal Rouleaux, decimal MetresCarres,
    decimal Avance, long Bobines);

internal sealed class EditionsDossierService(EditionsDossierDb2 donnees, RepartitionDossierDb2 repartitions, SaisieEnteteDossierDb2 droits, ITiers tiers,
    IUtilisateurCourant utilisateur) : IEditionsDossier
{
    // PRT000P1 : 0 = Total … 6 = Édition
    private const int OptionEdition = 6;

    public async Task<DocumentGenere> ArticlesAFabriquerAsync(int numero, string cle, CancellationToken ct = default)
    {
        var (societe, representant) = await ContexteAsync(ct);
        var c = UrlsProduction.CleLue(cle);
        var lu = await donnees.ArticlesAsync(societe, numero, c, representant, ct) ?? throw Introuvable(numero, cle);
        var modele = Construire(lu);
        return DocumentsPdf.Generer($"Articles à fabriquer {modele.Entete.Dossier.Replace('/', '-')}.pdf", new DocumentArticlesAFabriquer(modele));
    }

    public async Task<DocumentGenere> RepartitionAsync(int numero, string cle, CancellationToken ct = default)
    {
        var (societe, representant) = await ContexteAsync(ct);
        var c = UrlsProduction.CleLue(cle);
        var lue = await repartitions.LireAsync(societe, numero, c, representant, ct) ?? throw Introuvable(numero, cle);
        var complement = await donnees.ComplementRepartitionAsync(societe, numero, c, representant, lue.Saisie.Etude, lue.Saisie.Lignes.Select(l => l.MatiereUc), ct)
                         ?? throw Introuvable(numero, cle);
        var modele = Construire(lue.Saisie, complement);
        return DocumentsPdf.Generer($"Répartition {modele.Entete.Dossier.Replace('/', '-')}.pdf", new DocumentRepartition(modele));
    }

    public async Task<bool> PeutEditerAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, OptionEdition, ct);
    }

    private async Task<(int Societe, int? Representant)> ContexteAsync(CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await PeutEditerAsync(ct))
            throw new AccesRefuseException("Vous n'êtes pas autorisé à éditer les dossiers de fabrication.");
        return (u.Societe, await tiers.RepresentantImposeAsync(ct));
    }

    private static RegleMetierException Introuvable(int numero, string cle) =>
        new($"Le dossier {numero:00000}/{UrlsProduction.CleLue(cle)} n'existe pas ou ne vous est pas accessible.");

    // ----- Règles DOS514P -----

    internal static ModeleArticlesAFabriquer Construire(ArticlesEditionLus lu) =>
        new(lu.Entete, lu.UneParPage, [.. lu.Lignes.GroupBy(l => (l.Article, l.Indice)).Select(g => Article(g.ToList(), lu))]);

    private static ArticleEdite Article(List<LigneArticleLue> lignes, ArticlesEditionLus lu)
    {
        var a = lignes[0];
        var cleArticle = (a.Article, a.Indice);
        lu.DonneesOf.TryGetValue(cleArticle, out var of);
        lu.DonneesArticles.TryGetValue(cleArticle, out var article);
        var (donnees, sens) = DonneesFabrication(lu.Nature, of, article);
        return new ArticleEdite(a.Article, a.Indice, a.Designation, a.ReferenceImprimee, a.Norme, a.Produit, a.Bag,
            Conditionnement(a.TypeEmballage, a.EmballagePar, a.ParPalette),
            a.MatiereUc == 0 ? "" : $"{a.MatiereUc} {a.LibelleMatiereUc}".Trim(),
            a.LibelleStructure, a.Box, a.Ean, a.ReferenceCouleur, a.DescriptionTechnique,
            // Observations BAG : celles du cycle BAG du dossier (AB009), sinon celles de l'article
            a.ObservationsBagDossier.Count > 0 ? a.ObservationsBagDossier : a.ObservationsBagArticle,
            donnees, sens is { } s && lu.SensEnroulement.TryGetValue(s, out var libelle) ? $"{libelle} ({s})" : sens ?? "",
            a.BoxFicheComposition,
            [.. lignes.Select(l => new LigneArticleEditee(l.Quantite, l.Commande, l.ReferenceCommande, l.MiseADisposition, l.TextesCommande,
                l.Livraisons, l.Depot, l.Fers ?? [], lu.LimiteP1 && l.Commande != "" ? l.QuantiteAffectee : null))]);
    }

    // Conditionnement (SPDET, 1re ligne de l'article) : « Carton(s) de 500 ex (40 par palette) »
    internal static string Conditionnement(string type, int par, int parPalette)
    {
        var libelle = ListesSaisieArticle.UnitesConditionnement.FirstOrDefault(u => u.Code == type)?.Libelle ?? "";
        var texte = par <= 0 ? "" : libelle == "" ? $"{DocumentsPdf.Quantite(par)} ex" : $"{libelle} de {DocumentsPdf.Quantite(par)} ex";
        if (parPalette != 0) texte += $" ({parPalette} par palette)";
        return texte.Trim();
    }

    // BalisesSup : les 24 données de fabrication affichées par la nature de dossier (DOS020, catégorie à TTPRED = 1) ; valeur de
    // l'OF (AB0072) si elle n'est pas « à reprendre » (F7RA = N), remplacée par celle de l'article (SPF071, A7RP = N) ; idem pour
    // le sens d'enroulement (NSENSE = O). Une donnée sans valeur n'est pas imprimée (le RPG imprimait le libellé seul).
    internal static (IReadOnlyList<string> Donnees, string? Sens) DonneesFabrication(NatureEdition? nature, ZonesFabricationLues? of,
        ZonesFabricationLues? article)
    {
        if (nature is null) return ([], null);
        var donnees = new List<string>();
        for (var i = 0; i < NatureEdition.Zones; i++)
        {
            if (!nature.Affichees[i]) continue;
            var valeur = "";
            if (of is not null && !of.AReprendre[i]) valeur = of.Valeurs[i];
            if (article is not null && !article.AReprendre[i]) valeur = article.Valeurs[i];
            if (valeur != "") donnees.Add($"{nature.Libelles[i]} {valeur}".Trim());
        }
        string? sens = null;
        if (nature.SensEnroulement)
        {
            if (of is not null && !of.SensAReprendre) sens = of.Sens;
            if (article is not null && !article.SensAReprendre) sens = article.Sens;
        }
        return (donnees, string.IsNullOrEmpty(sens) ? null : sens);
    }

    // ----- Règles DOSREPP -----

    internal static ModeleRepartitionEditee Construire(SaisieRepartition saisie, ComplementRepartition complement)
    {
        var s = RepartitionDossierService.Normaliser(saisie);
        var totaux = RepartitionDossierService.Calculer(s);
        // Planches imprimées : jusqu'à la dernière utilisée (le RPG imprimait 8 planches, puis une 2e page pour 9 à 15)
        var derniere = Enumerable.Range(0, RepartitionDossierService.Planches)
            .LastOrDefault(n => s.Planches[n].Poses is > 0 || s.Planches[n].Code != "" || s.Lignes.Any(l => l.Poses[n] is > 0), -1);
        var nombre = Math.Max(derniere + 1, 1);
        // Articles triés par poses décroissantes, planche après planche (ORDER BY LDPOS1 DESC, …, LDPO15 DESC)
        var lignes = s.Lignes
            .Select(l => new LigneRepartitionEditee(l.Quantite, l.Article, l.Indice, l.Designation, l.ReferenceImprimee,
                l.MatiereUc is 0 or RepartitionDossierService.MatiereIgnoree ? ""
                    : $"{complement.Matieres.GetValueOrDefault(l.MatiereUc, "")} ({l.MatiereUc})".TrimStart(),
                l.EmballagePar, [.. l.Poses.Select(p => p ?? 0)], l.MatiereUc))
            .Order(Comparer<LigneRepartitionEditee>.Create((x, y) =>
            {
                for (var n = 0; n < RepartitionDossierService.Planches; n++)
                    if (x.Poses[n] != y.Poses[n]) return y.Poses[n].CompareTo(x.Poses[n]);
                return 0;
            }))
            .ToList();
        // Poses vides : seulement avec une étude d'imposition (DOSREPP : poses de la planche − poses des articles)
        IReadOnlyList<int>? vides = s.Etude is > 0 ? totaux.Vides : null;
        return new ModeleRepartitionEditee(complement.Entete, s.Etude is > 0 ? s.Etude : null, complement.DesignationEtude, nombre,
            s.Planches, lignes, vides, totaux, complement.AvecConditionnement ? Conditionnements(lignes, complement.Matieres) : [],
            complement.Dorures ?? []);
    }

    // Tableau TEMBP / TCAIS de DOSREPP : caisses cumulées par (emballage, matière UC), dans l'ordre des lignes
    internal static IReadOnlyList<ConditionnementEdite> Conditionnements(IEnumerable<LigneRepartitionEditee> lignes, IReadOnlyDictionary<int, string> matieres) =>
        [.. lignes.Where(l => l.Emballage > 0).Select(l => l.MatiereUc == RepartitionDossierService.MatiereIgnoree ? l with { MatiereUc = 0 } : l).GroupBy(l => (l.Emballage, l.MatiereUc))
            .Select(g => new ConditionnementEdite(g.Sum(l => l.Caisses), g.Key.MatiereUc, matieres.GetValueOrDefault(g.Key.MatiereUc, ""), g.Key.Emballage))];

    // Bobines de dorure : (m² / laize en m) / hauteur de la bobine, arrondi au supérieur ; 0 sans laize ou sans hauteur
    internal static long Bobines(decimal metresCarres, decimal laizeMm, decimal hauteur) =>
        laizeMm == 0 || hauteur == 0 ? 0 : (long)Math.Ceiling(metresCarres / (laizeMm / 1000m) / hauteur);
}
