namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Frais annexes du devis (F18 de DEV100, Spfrais / Spctl19, écran DEV100D9 ; D50005, lot S3c-3).
// 10 lignes : article (SPF010) ou désignation libre, quantité, prix unitaire, % de marge ; prix de vente calculé
// (1 + marge / 100) × PU × quantité, tronqué au centime (Z-ADD de Z156 dans F15PVT). Les frais annexes ne
// sont pas dans le prix du devis : ils sont affichés et imprimés à part. D50005 est par devis et version
// (pas d'hypothèse) : comme DEV100, les écrire depuis une hypothèse les change pour toutes celles de la version.
// =====================================================================
public sealed class LigneFrais
{
    public string Article { get; set; } = "";
    public string Designation { get; set; } = "";
    public int Quantite { get; set; }
    public decimal PrixUnitaire { get; set; }
    public decimal Marge { get; set; }
    public decimal PrixVente { get; set; }

    public bool Vide => Article.Trim() == "" && Designation.Trim() == "" && Quantite == 0 && PrixUnitaire == 0;
    public LigneFrais Copie() => (LigneFrais)MemberwiseClone();
}

// Article trouvé par la recherche F4 (SPF010R), lots S3c-5 et S5e : colonnes de l'écran SPF01001 (article, indice,
// désignation, client et son mot directeur CMODIR, famille, sous-famille, n° de produit AMODEL) + référence imprimée et
// prix de revient ; Remplace : AREMPL = 'O' (affiché en rouge par SPF010R ; 'C' n'est jamais proposé).
public sealed record ArticleFrais(string Code, string Designation, decimal PrixRevient, string Indice = "", string Famille = "",
    string SousFamille = "", int CompteGeneral = 0, int CompteClient = 0, string MotDirecteur = "", int Modele = 0,
    string ReferenceImprime = "", bool Remplace = false);

// Critères de la recherche F4 des articles (écran SPF010C1 de SPF010R), lot S5e. Écart voulu : SPF010R se positionne
// sur un seul critère (famille > article > client > réf. imprimé > désignation / format > n° de produit) ; ici tous les
// critères saisis s'appliquent ensemble, le tri restant celui du critère prioritaire.
public sealed record CriteresArticleFrais(
    string Famille = "",
    string SousFamille = "",
    string Article = "",            // commence par
    int CompteGeneral = 0,
    int CompteClient = 0,
    string ReferenceImprime = "",   // commence par
    int Modele = 0,                 // n° de produit (AMODEL)
    string Designation = "",        // mots : ADES et les 19 descriptifs ; « * » final = commence par
    decimal Largeur = 0,            // format fini, valeurs exactes (ALRFF, AHAFF, A3COTE)
    decimal Hauteur = 0,
    decimal TroisiemeCote = 0);

// Ordre de la liste : index logique que SPF010R lit pour le critère prioritaire (SPF010L1 / L2 / L4 / L8 / L0 ;
// requête SQL ORDER BY ADES pour la désignation et le format)
internal enum TriArticlesFrais { Article, Famille, Client, ReferenceImprime, Designation, Modele }

internal static class RechercheArticlesFrais
{
    // Zones de SPF010 où chaque mot de la désignation est cherché (SPRQS de SPF010R)
    public static readonly string[] ZonesDesignation =
        ["ADES", .. Enumerable.Range(1, 9).Select(i => $"ADESC{i}"), .. Enumerable.Range(10, 10).Select(i => $"ADES{i}")];

    // Saisies de l'écran 5250 sans CHECK(LC) : majuscules ; la désignation (CHECK(LC)) est comparée en minuscules
    public static CriteresArticleFrais Normaliser(CriteresArticleFrais c) => c with
    {
        Famille = Maj(c.Famille), SousFamille = Maj(c.SousFamille), Article = Maj(c.Article),
        ReferenceImprime = Maj(c.ReferenceImprime), Designation = (c.Designation ?? "").Trim().ToLowerInvariant(),
        CompteGeneral = Math.Max(0, c.CompteGeneral), CompteClient = Math.Max(0, c.CompteClient), Modele = Math.Max(0, c.Modele),
    };

    public static TriArticlesFrais Tri(CriteresArticleFrais c) =>
        c.Famille != "" || c.SousFamille != "" ? TriArticlesFrais.Famille
        : c.Article != "" ? TriArticlesFrais.Article
        : c.CompteClient > 0 ? TriArticlesFrais.Client
        : c.ReferenceImprime != "" ? TriArticlesFrais.ReferenceImprime
        : c.Designation != "" || c.Largeur > 0 || c.Hauteur > 0 || c.TroisiemeCote > 0 ? TriArticlesFrais.Designation
        : c.Modele > 0 ? TriArticlesFrais.Modele
        : TriArticlesFrais.Article;

    // Motifs LIKE des mots de la désignation (GETTOK50 : mots séparés par des blancs) : « mot » → %mot%, « mot* » → mot%
    // (la zone commence par le mot). % et _ tapés sont cherchés tels quels (échappement par \).
    public static List<string> Motifs(string? designation)
    {
        var motifs = new List<string>();
        foreach (var mot in (designation ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (mot.EndsWith('*'))
            {
                var debut = mot.TrimEnd('*');
                if (debut != "") motifs.Add(Echapper(debut) + "%");
            }
            else motifs.Add("%" + Echapper(mot) + "%");
        }
        return motifs;
    }

    public static string Echapper(string s) => s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static string Maj(string? s) => (s ?? "").Trim().ToUpperInvariant();
}

internal static class FraisAnnexesDevis
{
    public const int Lignes = 10;
    public const int LongueurArticle = 15;       // F15ART
    public const int LongueurDesignation = 40;   // F15DES

    public static decimal PrixVente(int quantite, decimal prixUnitaire, decimal marge) =>
        quantite <= 0 ? 0 : Math.Truncate((1 + marge / 100m) * (prixUnitaire * quantite) * 100m) / 100m;

    public static decimal Total(IEnumerable<LigneFrais> lignes) => lignes.Sum(x => x.PrixVente);

    // Spctl19 : null si les lignes sont correctes (désignations des articles complétées, prix de vente calculés),
    // sinon le message de la première ligne en erreur. designations : désignation SPF010 par code article connu.
    public static string? Controler(IList<LigneFrais> lignes, IReadOnlyDictionary<string, string> designations)
    {
        if (lignes.Count > Lignes) return $"{Lignes} lignes de frais annexes au plus";
        for (var i = 0; i < lignes.Count; i++)
        {
            var l = lignes[i];
            l.Article = ElementsDevis.Tronquer(l.Article.Trim().ToUpperInvariant(), LongueurArticle);
            l.Designation = ElementsDevis.Tronquer(l.Designation.Trim(), LongueurDesignation);
            l.PrixVente = 0;
            if (l.Vide) continue;
            var n = $"Ligne {i + 1} : ";
            if (l.Article == "" && l.Designation == "") return n + "article ou désignation obligatoire";
            if (l.Quantite <= 0) return n + "quantité obligatoire";
            if (l.Quantite > 99_999_999) return n + "quantité trop grande (8 chiffres)";
            if (l.Article != "")
            {
                if (!designations.TryGetValue(l.Article, out var des)) return n + $"article {l.Article} inconnu (SPF010)";
                if (l.Designation == "") l.Designation = ElementsDevis.Tronquer(des.Trim(), LongueurDesignation);
            }
            if (l.PrixUnitaire <= 0) return n + "prix unitaire obligatoire";
            if (l.PrixUnitaire >= 10_000_000m) return n + "prix unitaire trop grand";
            if (Math.Abs(l.Marge) >= 100m) return n + "marge entre -99,99 et 99,99 %";
            l.PrixVente = PrixVente(l.Quantite, l.PrixUnitaire, l.Marge);
            if (l.PrixVente >= 10_000_000m) return n + "prix de vente trop grand";
        }
        return null;
    }

    public static bool Identiques(IEnumerable<LigneFrais> a, IEnumerable<LigneFrais> b)
    {
        var x = a.Where(l => !l.Vide).ToList();
        var y = b.Where(l => !l.Vide).ToList();
        return x.Count == y.Count && x.Zip(y).All(t => t.First.Article.Trim() == t.Second.Article.Trim()
            && t.First.Designation.Trim() == t.Second.Designation.Trim() && t.First.Quantite == t.Second.Quantite
            && t.First.PrixUnitaire == t.Second.PrixUnitaire && t.First.Marge == t.Second.Marge);
    }
}
