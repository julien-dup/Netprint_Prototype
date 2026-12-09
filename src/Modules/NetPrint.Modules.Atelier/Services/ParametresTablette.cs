namespace NetPrint.Modules.Atelier.Services;

// Paramètres de la tablette lus par le socle (SAASPARDEF / SAASPARVAL, domaine ATELIER, décision de Julien du 07/12/2026) ;
// les paramètres propres à une famille sont dans la famille (ParametresAtelier de Produits finis…).
// VERSIONS : versions de tablette de la société, codes séparés par des virgules (PPG, STOCKSARTICLES…), conception § 6.4
// (db/db2/20261208-1200_SAASPARDEF_atelier_versions.sql).
public static class ParametresTablette
{
    public const string Domaine = "ATELIER";
    public const string Versions = "VERSIONS";

    // Consultation d'une référence (fonction commune) : type de stock des produits finis, dépôts principal et surplus
    // (mêmes clés que dans les familles)
    public const string TypeStockProduitsFinis = "TYPESTOCKPF";
    public const string DepotPrincipal = "DEPOTPRINCIPAL";
    public const string DepotSurplus = "DEPOTSURPLUS";
}
