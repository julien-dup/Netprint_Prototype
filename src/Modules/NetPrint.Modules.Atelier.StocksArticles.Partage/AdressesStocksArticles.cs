namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Adresses de la version « Stocks articles » de la tablette : menu, fonctions et API de la famille. Les adresses communes
// (connexion, choix de l'application, session) sont dans AdressesAtelier (socle). Les @page des écrans reprennent ces
// valeurs en dur (un @page ne lit pas une constante).
public static class AdressesStocksArticles
{
    // Menu « Stocks articles » (WebAssembly) et ses fonctions
    public const string Menu = "/atelier/stocks-articles";
    public const string Declaration = "/atelier/stocks-articles/declaration";
    public const string MiseEnStock = "/atelier/stocks-articles/mise-en-stock";
    public const string Prepa = "/atelier/stocks-articles/prepa";
    public const string Conditionner = "/atelier/stocks-articles/conditionner";
    public const string ContenuCarton = "/atelier/stocks-articles/contenu-carton";
    public const string Sortie = "/atelier/stocks-articles/sortie";
    public const string Inventaire = "/atelier/stocks-articles/inventaire";
    public const string MiseEnStockSurplus = "/atelier/stocks-articles/mise-en-stock-surplus";
    public const string TransfertSurplus = "/atelier/stocks-articles/transfert-surplus";
    public const string TransfertEmplacement = "/atelier/stocks-articles/transfert-emplacement";
    public const string InformationsUnite = "/atelier/stocks-articles/unite";
    public const string ConsultationReference = "/atelier/stocks-articles/reference";
    public const string ConsultationEmplacement = "/atelier/stocks-articles/emplacement";

    // API de la famille (session d'atelier et version de la famille exigées)
    public const string Api = AdressesAtelier.Api + "/stocks-articles";
}
