namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Droits de USERS_TAB lus par login (ArticlesController de rest_netprint) : noms renvoyés au terminal (colonnes AUTO_* :
// voir StocksArticlesDb2.ColonnesDroits). Six d'entre eux ont le même nom et la même colonne que dans PPG.
public static class DroitsStocks
{
    public const string DeclarationFab = "auto_declaration_fab";
    public const string MiseEnStock = "auto_mise_en_stock";
    public const string SortiePrepa = "auto_sortie_prepa";
    public const string MiseEnStockSurplus = "auto_mise_en_stock_surplus";
    public const string TransfertSurplus = "auto_transfert_surplus";
    public const string TransfertEmplacement = "auto_transfert_emplacement";
    public const string Conditionnement = "auto_conditionnement";
    public const string Consultation = "auto_consultation";
    public const string Destruction = "auto_destruction";
    public const string Inventaire = "auto_inventaire";
}

public static class FonctionsStocksArticles
{
    // Ordre, libellés (relevés sur le terminal le 08/12/2026) et droits de FEN_Menu (ZM_Boutons 1 à 13) ; analyse § 2.
    // Adresse vide : fonction pas encore livrée (bouton grisé « bientôt »).
    public static readonly IReadOnlyList<FonctionAtelier> Toutes =
    [
        new(1, "Déclaration de fabrication", DroitsStocks.DeclarationFab, AdressesStocksArticles.Declaration),
        new(2, "Mise en stock magasin", DroitsStocks.MiseEnStock, AdressesStocksArticles.MiseEnStock),
        new(3, "Sortie de stock - Prépa", DroitsStocks.SortiePrepa, AdressesStocksArticles.Prepa),
        new(4, "Mise en stock surplus", DroitsStocks.MiseEnStockSurplus, AdressesStocksArticles.MiseEnStockSurplus),
        new(5, "Transfert surplus", DroitsStocks.TransfertSurplus, AdressesStocksArticles.TransfertSurplus),
        new(6, "Transfert total d'un emplacement", DroitsStocks.TransfertEmplacement, AdressesStocksArticles.TransfertEmplacement),
        new(7, "Conditionner", DroitsStocks.Conditionnement, AdressesStocksArticles.Conditionner),
        new(8, "Contenu d'un conditionnement", DroitsStocks.Conditionnement, AdressesStocksArticles.ContenuCarton),
        new(9, "Informations unité", DroitsStocks.Consultation, AdressesStocksArticles.InformationsUnite),
        new(10, "Consultation d'une référence", DroitsStocks.Consultation, AdressesStocksArticles.ConsultationReference),
        new(11, "Consultation d'un emplacement", DroitsStocks.Consultation, AdressesStocksArticles.ConsultationEmplacement),
        new(12, "Sortie destruction", DroitsStocks.Destruction, AdressesStocksArticles.Sortie),
        new(13, "Inventaire SSCC", DroitsStocks.Inventaire, AdressesStocksArticles.Inventaire),
    ];
}

// Versions de la famille Stocks articles (docs/atelier/conception-tablettes-sscc.md § 2) : STOCKSARTICLES (PRINTOR, société 8)
// et PET « Stocks articles PETREL » (société 31, lot PET1 ; docs/atelier/stocks-articles/analyse-petrel.md) : même menu, mêmes
// fonctions et mêmes droits ; ce qui les distingue est côté serveur (Versions/Pet).
public static class VersionsStocksArticles
{
    public const string Famille = "STOCKS_ARTICLES";

    public static readonly VersionAtelier StocksArticles =
        new("STOCKSARTICLES", "Stocks articles", Famille, AdressesStocksArticles.Menu, FonctionsStocksArticles.Toutes);

    public static readonly VersionAtelier Petrel =
        new("PET", "Stocks articles PETREL", Famille, AdressesStocksArticles.Menu, FonctionsStocksArticles.Toutes);

    public static readonly IReadOnlyList<VersionAtelier> Toutes = [StocksArticles, Petrel];

    // Version de la famille d'après le code de la session (menu commun) ; StocksArticles si le code n'en est pas une
    public static VersionAtelier De(string? code) =>
        Toutes.FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase)) ?? StocksArticles;
}
