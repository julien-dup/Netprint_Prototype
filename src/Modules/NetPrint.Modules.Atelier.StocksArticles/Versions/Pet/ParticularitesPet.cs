using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Versions.Pet;

// Version PET « Stocks articles PETREL » (société 31, lot PET1 ; analyse docs/atelier/stocks-articles/analyse-petrel.md § 2-3) :
// - 160 unités par opération (écran de préparation du WinDev : 160 lignes prêtes ; décision de Julien du 10/12, PETREL seul) ;
// - réédition de l'étiquette d'une unité par DOS155NAV (PETediteEtiquetteSSCC) ;
// - lignes de l'OPR par commande puis article, commentaires sur leurs 4 lignes (PETgetOpr), pas affichés à la préparation
//   (FEN_SortieStockPrepa1 de PETREL) ; ils le restent au conditionnement.
internal sealed class ParticularitesPet : IParticularitesStocks
{
    public int MaximumUnites => 160;
    public string ProgrammeEtiquetteSscc => "DOS155NAV";
    public bool OprParCommande => true;
    public bool CommentairesOprEnPrepa => false;
    public bool CommentairesOprSurLignes => true;
}
