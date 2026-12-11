using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

// Version CFP « Produits finis CFP » (société 20, lot CF1 ; analyse docs/atelier/analyse-cfp.md) : même serveur que GraphiDecor
// (rest_netprintGRA), donc mêmes règles hors expédition :
// - déclaration au dépôt de réception de la tablette (FEN_DeclarationFab2 de CFP) ;
// - stockage refusé hors des dépôts de la tablette (FEN_StockageKimmel2 de CFP) ;
// - pré-BL et fiche d'expédition : valeurs de GraphiDecor, en attendant l'expédition propre à CFP (lots CF2, CF3).
internal sealed class ParticularitesCfp : IParticularitesProduitsFinis
{
    public bool DeclarationAuDepotTablette => true;
    public bool StockageDansDepotsTablette => true;
    public bool PreBlDansDepotsTablette => true;
    public string ProgrammeFicheExpedition => "DOS157NAV";
}
