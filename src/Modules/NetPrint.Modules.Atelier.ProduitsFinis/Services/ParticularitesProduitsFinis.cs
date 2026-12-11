namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Ce qui distingue les versions de la famille Produits finis sans changer d'opération (analyse GraphiDecor § 6) : des données
// de la version, lues par le service de la famille. Opération remplaçable (AddOperationAtelier) : la famille fournit les
// valeurs de PPG, une version les remplace par les siennes (Versions/<Code>/). Jamais de test du code de version.
// =====================================================================
internal interface IParticularitesProduitsFinis
{
    // Déclaration de fabrication au dépôt de réception de la tablette (DEPOTRECEPNP, à défaut dépôt principal) ; sinon au dépôt
    // principal
    bool DeclarationAuDepotTablette { get; }

    // Stockage (fonction 5) : unités (hors palette groupée) exigées dans les dépôts de la tablette (DEPOTRECEPNP, DEPOTRECEPP)
    bool StockageDansDepotsTablette { get; }

    // Pré-BL : palettes des seuls dépôts de la tablette (stock payé si EXP509.HSTOCKP = O, non payé si N) ; sinon tous dépôts
    bool PreBlDansDepotsTablette { get; }

    // Programme IBM i de la fiche d'expédition (editeFicheExpedition du PHP)
    string ProgrammeFicheExpedition { get; }
}

// PPG (société 8) : articles_controllerGRAPPG.php de rest_netprint
internal sealed class ParticularitesPpg : IParticularitesProduitsFinis
{
    public bool DeclarationAuDepotTablette => false;
    public bool StockageDansDepotsTablette => false;
    public bool PreBlDansDepotsTablette => false;
    public string ProgrammeFicheExpedition => "DOS156NAV";
}
