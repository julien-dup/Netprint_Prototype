namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// Paramètres de la tablette « Stocks articles » (SAASPARDEF / SAASPARVAL, domaine ATELIER, par société) : les clés du
// custom.ini de rest_netprint (analyse § 6), mêmes clés que la famille Produits finis quand le sens est le même
internal static class ParametresStocks
{
    public const string Domaine = "ATELIER";

    // custom.ini : partieFixeSSCC (début d'un SSCC saisi sur 9 chiffres)
    public const string PartieFixeSscc = "PARTIEFIXESSCC";
}
