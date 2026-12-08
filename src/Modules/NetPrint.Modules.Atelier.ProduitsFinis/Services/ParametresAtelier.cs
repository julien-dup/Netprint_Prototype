namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// Paramètres de la tablette, par société (décision de Julien du 07/12/2026) : SAASPARDEF / SAASPARVAL, domaine ATELIER
// (db/db2/20261207-1200_SAASPARDEF_atelier.sql). Ils remplacent les paramètres du terminal (FEN_Param) et le custom.ini de
// l'installation PHP (WebServicesPHP.md § 2.4).
internal static class ParametresAtelier
{
    public const string Domaine = "ATELIER";

    // Terminal : dépôts de réception stock non payé / payé (DepotRecepStkNonPaye / DepotRecepStkPaye)
    public const string DepotReceptionNonPaye = "DEPOTRECEPNP";
    public const string DepotReceptionPaye = "DEPOTRECEPP";

    // custom.ini : dépôts
    public const string DepotPrincipal = "DEPOTPRINCIPAL";
    public const string DepotSurplus = "DEPOTSURPLUS";
    public const string DepotPrincipalPaye = "DEPOTPRINCIPALP";
    public const string DepotKimmel = "DEPOTKIMMEL";
    public const string DepotKimmelPaye = "DEPOTKIMMELP";
    public const string DepotsDeprecies = "DEPOTSDEPRECIES";

    // custom.ini : emplacements, type de stock, préfixe SSCC
    public const string EmplacementMiseEnStock = "EMPLMS";
    public const string EmplacementPrepa = "EMPLPREPA";
    public const string EmplacementPreBl = "EMPLPREBL";
    public const string EmplacementTransit = "EMPLTRANSIT";
    public const string EmplacementDestockage = "EMPLDESTOCK";
    public const string TypeStockProduitsFinis = "TYPESTOCKPF";
    public const string PartieFixeSscc = "PARTIEFIXESSCC";

    // Terminal : profil d'impression des étiquettes (paramètre « operateur » de FEN_Param, transmis à DOS158NAV). Par opérateur
    // (PAUSER = login) ou pour la société.
    public const string ProfilImpression = "PROFILIMPR";

    // custom.ini : codes mouvement de stock (transfert de dépôt « TD », entrée simple « ES »)
    public const string MouvementTransfert = "MVTTRANSFERT";
    public const string MouvementEntreeSimple = "MVTENTREESIMPLE";

    // custom.ini : code mouvement des transferts logistiques (réception Kimmel, « TK »)
    public const string MouvementTransfertLogistique = "MVTTRANSFERTLOG";

    // custom.ini : code des transferts d'emplacement vers le pré-BL et le chargement (A900F, « TP »)
    public const string MouvementPrepa = "MVTPREPA";
}
