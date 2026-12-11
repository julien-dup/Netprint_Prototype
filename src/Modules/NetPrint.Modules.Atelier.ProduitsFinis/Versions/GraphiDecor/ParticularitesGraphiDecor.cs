using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.GraphiDecor;

// Version GRAPHIDECOR « Produits finis GRAPHIDECOR » (société 29, lot GD1 ; analyse docs/atelier/analyse-graphidecor.md § 2-3,
// serveur rest_netprintGRA) :
// - déclaration au dépôt de réception de la tablette (FEN_DeclarationFab2 envoie DepotRecepStkNonPaye, GRAGenereSortieFab) ;
// - stockage refusé hors des dépôts de la tablette (FEN_StockageKimmel2) ;
// - pré-BL limité aux dépôts de la tablette selon le stock payé ou non (preBL) ;
// - fiche d'expédition par DOS157NAV (editeFicheExpedition).
// L'expédition (picking, dépointage, chargement) suit les règles de PPG (recommandation de l'analyse § 6).
internal sealed class ParticularitesGraphiDecor : IParticularitesProduitsFinis
{
    public bool DeclarationAuDepotTablette => true;
    public bool StockageDansDepotsTablette => true;
    public bool PreBlDansDepotsTablette => true;
    public string ProgrammeFicheExpedition => "DOS157NAV";
}
