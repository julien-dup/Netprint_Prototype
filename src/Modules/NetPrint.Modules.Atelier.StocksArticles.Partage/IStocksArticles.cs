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
}

public sealed record ReeditionEtiquette(string Sscc);
