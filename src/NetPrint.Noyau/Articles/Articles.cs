using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Articles;

// =====================================================================
// Article (GestionArticles, FEN_GestionArticles et FEN_SaisieArticle) : recherche multicritère et fiche, en lecture.
// Table SPF010 (clé : article sur 15 + indice sur 2). Pas de suppression physique : statut AREMPL N actif, O remplacé,
// C clôturé (R10). Les parties stock, production et qualité de la fiche relèvent de leurs modules (rétro-doc § 11).
// =====================================================================
public interface IArticles
{
    // RegleMetierException si aucun critère ou critères incompatibles (R1, R2)
    Task<ResultatRecherche<ArticleResume>> RechercherAsync(CriteresRechercheArticles criteres, CancellationToken ct = default);

    // null si l'article n'existe pas
    Task<FicheArticle?> LireAsync(string article, string indice, CancellationToken ct = default);
}

public enum TypeArticle { Tous, Negoce, ProduitFini, SemiFini }

public sealed class CriteresRechercheArticles
{
    // Code et référence imprimée : début du code, ou « *texte » = contient
    public string Article { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    // Chaque mot dans la désignation ou les descriptions commerciale et technique ; « mot* » = commence par
    public string Designation { get; set; } = "";
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Famille { get; set; } = "";
    public string SousFamille { get; set; } = "";
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";
    public decimal? LargeurFini { get; set; }
    public decimal? HauteurFini { get; set; }
    public decimal? TroisiemeCote { get; set; }
    public decimal? LargeurOuvert { get; set; }
    public decimal? HauteurOuvert { get; set; }
    public int? Produit { get; set; }
    public string Ean { get; set; } = "";              // commence par
    public string NumeroBox { get; set; } = "";
    public string Marche { get; set; } = "";
    public string Norme { get; set; } = "";
    public string[] Classements { get; set; } = ["", "", "", "", ""];   // AFORM1 à AFORM5
    public string Approvisionneur { get; set; } = "";
    public TypeArticle Type { get; set; } = TypeArticle.Tous;
    public string CodeOnglet { get; set; } = "";
    public string Fabricant { get; set; } = "";
    public int? Process { get; set; }
    public int? Commande { get; set; }
    public string CleCommande { get; set; } = "";
    public int? Of { get; set; }
    public string CleOf { get; set; } = "";
    public DateOnly? SansCommandeNiOfDepuis { get; set; }
    // Par défaut : actifs et gérés en stock seulement (R1)
    public bool AvecRemplaces { get; set; }
    public bool AvecClotures { get; set; }
    public bool AvecNonGeres { get; set; }

    public CriteresRechercheArticles Copier()
    {
        var c = (CriteresRechercheArticles)MemberwiseClone();
        c.Classements = [.. Classements];
        return c;
    }
}

public sealed record ArticleResume(
    string Article, string Indice, string ReferenceImprimee, string Designation, CodeTiers Client, string Famille, string SousFamille,
    string FormatFini, string FormatOuvert, string Unite, decimal PrixVente, string Type, string Statut, int Produit, bool GereEnStock);

// Fiche article : identité (noyau), vente, conditionnement, descriptions, stock et navigateur (consultation)
public sealed record FicheArticle(
    string Article, string Indice, string Type, string Statut, string Designation, string ReferenceImprimee, string ReferenceColorimetrie,
    CodeTiers Client, CodeTiers Produit, CodeTiers Famille, CodeTiers SousFamille, CodeTiers Unite, string TypeFacturation,
    decimal PrixVente, decimal PrixRevient, DateOnly? DatePrixRevient, decimal PrixCession, int CompteAchat, int CompteVente,
    CodeTiers Stat1, CodeTiers Stat2, CodeTiers Stat3, IReadOnlyList<string> Classements, CodeTiers Norme, string Ean, string AutreCode,
    string CodeDouanier, string NumeroBox, string Marche, CodeTiers Fabricant, CodeTiers Process, int Formule, string FormatFini,
    string FormatOuvert, string UniteFormat, IReadOnlyList<string> DescriptionCommerciale, IReadOnlyList<string> DescriptionTechnique,
    string TypeEmballage, int EmballagePar, int UcParCarton, int UcParPalette, decimal PoidsUc, decimal PoidsExemplaire,
    bool FractionnableCommande, bool FractionnableLivraison, string GestionUnite, CodeTiers MatiereUc, CodeTiers MatierePalette,
    IReadOnlyList<string> RemarquesConditionnement, bool GereEnStock, int StockAlerte, int QuantiteReappro, int MiniLivraison,
    string Approvisionneur, string Emplacement, string CodeOnglet, string ReferenceClassement, string LibelleClassement,
    DateOnly? DerniereCommande, DateOnly? DerniereFabrication, string DernierDossier, CodeTiers AncienArticle, int Devis,
    int NombreEvenements, int NombreDocuments);

// Article et indice tels qu'ils sont enregistrés dans SPF010 (clé commune à la fiche et aux annexes des modules)
public static class CodesArticle
{
    public static string Normaliser(string code) => code.Trim().ToUpperInvariant();
}

// Libellés des codes (FEN_GestionArticles, FEN_SaisieArticle)
public static class LibellesArticle
{
    public static string Type(string code) => code switch { "1" => "Négoce", "2" => "Produit fini client", "3" => "Semi-fini", _ => code };

    public static string Statut(string code) => code switch { "O" => "Remplacé", "C" => "Clôturé", _ => "" };

    public static string TypeFacturation(string code) => code switch
    {
        "1" => "À chaque livraison", "2" => "En totalité", "3" => "En totalité, multi-échéance", _ => code,
    };

    public static string TypeEmballage(string code) => code switch
    {
        "T" => "Barquette", "B" => "Bobine", "C" => "Carton", "F" => "Filtainer", "Q" => "Palette", "P" => "Paquet", "R" => "Rouleau",
        "S" => "Sans conditionnement", _ => code,
    };

    public static string GestionUnite(string code) => code switch
    {
        "1" => "SSCC, BL automatique", "2" => "Palette, BL manuel", _ => "",
    };

    public static string UniteFormat(string code) => code switch { "M" => "mm", "P" => "pouces", _ => code };
}

internal sealed class ArticlesService(ArticlesDb2 donnees, IUtilisateurCourant utilisateur) : IArticles
{
    public async Task<ResultatRecherche<ArticleResume>> RechercherAsync(CriteresRechercheArticles criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        Controler(c);
        return await donnees.RechercherAsync(u.Societe, c, ct);
    }

    public async Task<FicheArticle?> LireAsync(string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.LireAsync(u.Societe, CodesArticle.Normaliser(article), CodesArticle.Normaliser(indice), ct);
    }

    internal static CriteresRechercheArticles Normaliser(CriteresRechercheArticles criteres)
    {
        var c = criteres.Copier();
        static string Code(string x) => x.Trim().ToUpperInvariant();
        // « * » seul (ou « ** ») n'est pas un critère
        static string Debut(string x) => Code(x).Trim('*') == "" ? "" : Code(x);
        (c.Article, c.ReferenceImprimee, c.Designation) = (Debut(c.Article), Debut(c.ReferenceImprimee), c.Designation.Trim());
        (c.Famille, c.SousFamille, c.CodeStat1, c.CodeStat2, c.CodeStat3) =
            (Code(c.Famille), Code(c.SousFamille), Code(c.CodeStat1), Code(c.CodeStat2), Code(c.CodeStat3));
        (c.Ean, c.NumeroBox, c.Marche, c.Norme, c.Approvisionneur, c.CodeOnglet, c.Fabricant) =
            (c.Ean.Trim(), Code(c.NumeroBox), c.Marche.Trim(), Code(c.Norme), Code(c.Approvisionneur), Code(c.CodeOnglet), Code(c.Fabricant));
        (c.CleCommande, c.CleOf) = (Code(c.CleCommande), Code(c.CleOf));
        c.Classements = [.. c.Classements.Select(Code)];
        return c;
    }

    // Controle de FEN_GestionArticles : au moins un critère (R1), commande ou OF (R2), sous-famille avec sa famille.
    // Les cases (remplacés, clôturés, non gérés) et le type ne suffisent pas.
    internal static void Controler(CriteresRechercheArticles c)
    {
        var aucun = c.Article == "" && c.ReferenceImprimee == "" && !ArticlesDb2.MotsDesignation(c.Designation).Any() && c.CompteClient is null or 0
            && c.Famille == "" && c.SousFamille == "" && c.CodeStat1 == "" && c.CodeStat2 == "" && c.CodeStat3 == ""
            && c.LargeurFini is null or 0 && c.HauteurFini is null or 0 && c.TroisiemeCote is null or 0 && c.LargeurOuvert is null or 0
            && c.HauteurOuvert is null or 0 && c.Produit is null or 0 && c.Ean == "" && c.NumeroBox == "" && c.Marche == ""
            && c.Norme == "" && c.Classements.All(x => x == "") && c.Approvisionneur == "" && c.CodeOnglet == "" && c.Fabricant == ""
            && c.Process is null or 0 && c.Commande is null or 0 && c.Of is null or 0 && c.SansCommandeNiOfDepuis is null;
        if (aucun) throw new RegleMetierException("Au moins un critère de recherche doit être renseigné.");
        if (c.Commande is > 0 && c.Of is > 0)
            throw new RegleMetierException("Le n° de commande et le N° d'OF ne peuvent pas être renseignés en même temps.");
        if (c.SousFamille != "" && c.Famille == "") throw new RegleMetierException("La famille doit être renseignée.");
        if (c.CompteClient is > 0 && c.CompteGeneral is null or 0) throw new RegleMetierException("Le compte général du client doit être renseigné.");
    }
}
