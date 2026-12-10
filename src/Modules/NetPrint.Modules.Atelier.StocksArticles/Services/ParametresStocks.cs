namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// Paramètres de la tablette « Stocks articles » (SAASPARDEF / SAASPARVAL, domaine ATELIER, par société) : les clés du
// custom.ini de rest_netprint (analyse § 6), mêmes clés que la famille Produits finis quand le sens est le même
internal static class ParametresStocks
{
    public const string Domaine = "ATELIER";

    // custom.ini : partieFixeSSCC (début d'un SSCC saisi sur 9 chiffres)
    public const string PartieFixeSscc = "PARTIEFIXESSCC";

    // custom.ini : emplacementMiseEnStock (emplacement des unités déclarées, comme PPG) ; dépôt principal et type de stock des
    // produits finis : paramètres du socle (ParametresTablette)
    public const string EmplacementMiseEnStock = "EMPLMS";

    // custom.ini : codeMouvementTransfert (A700F des transferts de dépôt ; société 8 : TR), même clé que PPG
    public const string MouvementTransfert = "MVTTRANSFERT";

    // custom.ini : emplacementPrepa (emplacement des unités préparées sur un OPR ; PRINTOR : PREPA), même clé que PPG
    public const string EmplacementPrepa = "EMPLPREPA";

    // Étiquettes des cartons (lot SA5) : custom.ini cheminPDFCarton, etiquetteCartonLargeur / Hauteur (mm), nomSociete,
    // villeSociete (expéditeur) ; script db/db2/20261210-0900_SAASPARDEF_atelier_cartons.sql
    public const string DossierEtiquettesCarton = "DOSSIERETIQCARTON";
    public const string LargeurEtiquetteCarton = "ETIQCARTONL";
    public const string HauteurEtiquetteCarton = "ETIQCARTONH";
    public const string Expediteur = "ETIQEXPNOM";
    public const string VilleExpediteur = "ETIQEXPVILLE";

    // Sortie destruction (lot SA6) : custom.ini mouvementSortieSimple (SS), mouvementDestruction (PRINTOR : SD) ; script
    // db/db2/20261210-1000_SAASPARDEF_atelier_sorties.sql
    public const string MouvementSortieSimple = "MVTSORTIESIMPLE";
    public const string MouvementDestruction = "MVTDESTRUCTION";
}
