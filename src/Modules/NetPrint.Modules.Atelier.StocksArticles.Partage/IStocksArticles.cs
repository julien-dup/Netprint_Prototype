namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Service de la famille « Stocks articles » de la tablette (version STOCKSARTICLES), vu par les écrans ; la session et les
// fonctions communes (consultation d'une référence) sont dans IAtelier (socle). Implémentations : serveur (règles et DB2) et
// tablette (appels HTTP à l'API de la famille). Droits AUTO_* contrôlés par le serveur à chaque appel.
public interface IStocksArticles
{
    // Fiche d'une unité (getEntite) : SSCC de 9 caractères complété par la partie fixe de la société ; unité sans article, OF
    // ou client : « Unité inexistante » ; toutes les unités, même sorties ou détruites. Droit : consultation.
    Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default);

    // Réédition de l'étiquette (editeEtiquetteSSCC : DOS159NAV). Droit : consultation.
    Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default);

    // Contenu d'un emplacement (getUnitesEmplacements) : unités des emplacements commençant par la saisie, hors statuts 0, 5,
    // 6, 7. Droit : consultation. Emplacement vide : RefusAtelierException.
    Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default);

    // Déclaration de fabrication (lot SA2). Droit : déclaration de fabrication.
    // Dépôts proposés (APDepots) et dépôt principal de la société, pour l'écran 1.
    Task<ContexteDeclaration> ContexteDeclarationAsync(CancellationToken ct = default);

    // Contrôle MES des unités scannées (controleSSCC) : unités uniques, existantes, déclarées (statut 0), de l'article et de
    // l'OF de la ligne choisie ; renvoie les unités dans l'ordre du scan. Refus au premier SSCC en défaut.
    Task<IReadOnlyList<UniteAtelier>> ControlerDeclarationAsync(ControleDeclaration controle, CancellationToken ct = default);

    // Déclaration (genereSortieFab) : mêmes contrôles, dépôt proposé à la tablette ; écriture commune (socle).
    Task<DeclarationStocksFaite> DeclarerFabricationAsync(DeclarationStocks declaration, CancellationToken ct = default);

    // Mises en stock et transferts (lot SA3). Droit : celui de la fonction du type (mise en stock, mise en stock surplus,
    // transfert surplus).
    // Contrôle des unités scannées (controleSSCC MSP / MSS / SVM) pour l'emplacement de destination (existant) ; renvoie les
    // unités dans l'ordre du scan. Refus au premier SSCC en défaut.
    Task<IReadOnlyList<UniteAtelier>> ControlerMouvementAsync(ControleMouvement controle, CancellationToken ct = default);

    // Validation : mêmes contrôles, puis rangement (MSP, genereTransfertEmplacement) ou transfert de dépôt (MSS, SVM,
    // genereTransfertDepot) vers l'emplacement de destination.
    Task<OperationStocks> ValiderMouvementAsync(MouvementStocks mouvement, CancellationToken ct = default);

    // Fonction 6 (droit : transfert d'emplacement) : unités en stock de l'emplacement exact (hors statuts 0, 5, 6, 7) ; vide :
    // RefusAtelierException
    Task<IReadOnlyList<UniteAtelier>> UnitesEmplacementAsync(string emplacement, CancellationToken ct = default);

    // Fonction 6 : unités de la liste (toujours dans l'emplacement d'origine) rangées dans l'emplacement de destination
    Task<OperationStocks> TransfererEmplacementAsync(TransfertEmplacementStocks transfert, CancellationToken ct = default);

    // Sortie de stock - Prépa (lot SA4). Droit : sortie prépa.
    // OPR et ses lignes non livrées (getOpr), filtrées sur l'article s'il est donné ; OPR inexistant ou sans ligne restante,
    // article absent : RefusAtelierException.
    Task<OprStocks> OprAsync(int opr, string article = "", CancellationToken ct = default);

    // Stock de l'article par lot et emplacement, et total des dépôts surplus (getQuantitesStockArticle) ; vide si aucun stock
    Task<IReadOnlyList<StockArticleStocks>> StockArticleAsync(string article, CancellationToken ct = default);

    // Contrôle PREP des unités scannées pour la ligne d'OPR (non livrée) : unités uniques, existantes, statut 0, 1 ou 2, DLU non
    // dépassée, article de la ligne ; statut 0 : OF de la commande de la ligne. Renvoie les unités dans l'ordre du scan.
    Task<IReadOnlyList<UniteAtelier>> ControlerPrepaAsync(ControlePrepa controle, CancellationToken ct = default);

    // Préparation (generePrepa) : mêmes contrôles, puis unités en préparation sur la ligne d'OPR, au dépôt principal et à
    // l'emplacement de préparation ; les unités pas encore fabriquées sont déclarées au passage.
    Task<OperationStocks> PreparerAsync(PrepaStocks prepa, CancellationToken ct = default);

    // Conditionnement (lot SA5). Droit : conditionnement.
    // Cartons d'un OPR et leurs unités (colis de getOpr), avec l'en-tête de l'OPR ; OPR inexistant : RefusAtelierException.
    Task<ConditionnementOpr> ConditionnementAsync(int opr, CancellationToken ct = default);

    // Contenu d'un carton par son code (OPR sur 6 + carton sur 4) ; code incorrect ou carton inexistant : RefusAtelierException
    Task<ContenuCarton> ContenuCartonAsync(string code, CancellationToken ct = default);

    // Fonction 7 : OPR non livré ; carton existant et pas sur un BL ; contenu modifiable seulement si le carton est ouvert.
    // Nouveau carton (ajouteCarton) : n° = dernier de l'OPR + 1. StocksArticles PETREL (PETajouteCarton) : type de carton choisi
    // parmi TypesCartonAsync (0 = aucun) ; les autres versions n'en ont pas.
    Task<OperationStocks> NouveauCartonAsync(int opr, int matiere = 0, CancellationToken ct = default);

    // Types de carton de la société (PETgetMatieresCarton), « AUCUN » en dernier ; vide pour une version sans types de carton
    Task<IReadOnlyList<TypeCarton>> TypesCartonAsync(CancellationToken ct = default);

    // Poids proposé à la clôture (calculePoidsCarton) : poids des unités (quantité × poids unitaire / conditionnement de
    // l'article) plus le poids à vide du type de carton ; 0 pour une version sans types de carton
    Task<decimal> PoidsCartonAsync(CartonOpr carton, CancellationToken ct = default);

    // Clôture de l'OPR (StocksArticles PETREL, PETclotureOPR) : refusée s'il reste un carton ouvert, une unité non conditionnée
    // ou une ligne à préparer (RefusAtelierException) ; sinon courriel à l'assistante de chaque commande (un échec d'envoi est
    // un avertissement). Rien n'est écrit en base. Version sans clôture d'OPR : RefusAtelierException.
    Task<OperationStocks> CloturerOprAsync(ClotureOpr cloture, CancellationToken ct = default);

    // Contrôle COL des unités scannées (controleSSCC) : préparées (statut 3) sur cet OPR ; renvoie les unités
    Task<IReadOnlyList<UniteAtelier>> ControlerCartonAsync(UnitesCarton unites, CancellationToken ct = default);

    // Ajout (ajouteUnitesDansCarton : statut 4) et retrait (retireUnitesCarton : statut 3) d'unités
    Task<OperationStocks> AjouterUnitesAsync(UnitesCarton unites, CancellationToken ct = default);

    Task<OperationStocks> RetirerUnitesAsync(UnitesCarton unites, CancellationToken ct = default);

    // Suppression (supprimeCarton : ses unités repassent au statut 3), clôture avec le poids (clotureCarton), réouverture
    // (ouvreCarton)
    Task<OperationStocks> SupprimerCartonAsync(CartonOpr carton, CancellationToken ct = default);

    Task<OperationStocks> CloturerCartonAsync(ClotureCarton cloture, CancellationToken ct = default);

    Task<OperationStocks> OuvrirCartonAsync(CartonOpr carton, CancellationToken ct = default);

    // Étiquette carton (editeEtiquetteCarton) : PDF déposé dans le dossier de l'IFS de la société (DOSSIERETIQCARTON) ;
    // l'étiquette de contenu est faite à la clôture. Échec de dépôt : RefusAtelierException.
    Task<OperationStocks> EditerEtiquetteCartonAsync(CartonOpr carton, CancellationToken ct = default);

    // Sortie destruction (lot SA6). Droit : destruction.
    // Contrôle SOR des unités scannées (controleSSCC) : fabriquées, en stock (statut 1 ou 2) ; renvoie les unités
    Task<IReadOnlyList<UniteAtelier>> ControlerSortieAsync(SortieStocks sortie, CancellationToken ct = default);

    // Sortie (genereSortie) : mêmes contrôles, A700F de sortie (sortie simple ou destruction, n° de bon), unités sorties (statut 6)
    Task<OperationStocks> SortirAsync(SortieStocks sortie, CancellationToken ct = default);

    // Inventaire SSCC (lot SA6). Droit : inventaire.
    // Écran 1 : inventaire en cours (STOS10E.ETAT = E, sinon « Inventaire non trouvé ou soldé ») et emplacement existant
    Task<EmplacementAtelier> ControlerInventaireAsync(int inventaire, string emplacement, CancellationToken ct = default);

    // Pointage (pointeSSCC) : SSCC de l'emplacement écrits dans STOS20 (9 caractères : partie fixe ; complétés à 18 par des
    // zéros) ; un SSCC déjà pointé sur l'inventaire est refusé
    Task<OperationStocks> PointerAsync(PointageInventaire pointage, CancellationToken ct = default);
}

public sealed record ReeditionEtiquette(string Sscc);
