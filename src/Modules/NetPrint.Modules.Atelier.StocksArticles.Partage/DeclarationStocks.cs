namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Déclaration de fabrication de StocksArticles (fonction 1, lot SA2 ; FEN_DeclarationFab1 à 4, genereSortieFab)

// Écran 1 : dépôts proposés à la tablette et dépôt principal de la société (choisi par défaut ; 0 = non paramétré)
public sealed record ContexteDeclaration(IReadOnlyList<DepotAtelier> Depots, int DepotPrincipal);

// Écran 3 : unités scannées pour la ligne d'OF choisie (contrôle MES)
public sealed record ControleDeclaration(int NumeroOf, string CleOf, int Ligne, IReadOnlyList<string> Sscc);

// Écran 4 : déclaration demandée (ligne AB0020 choisie, dépôt choisi, « À solder »)
public sealed record DeclarationStocks(int NumeroOf, string CleOf, int Ligne, int Depot, IReadOnlyList<string> Sscc, bool ASolder);

// Déclaration enregistrée : OF et article, nombre d'unités, quantité (somme des unités), n° de sortie DOS010, article soldé,
// avertissements (suites non faites après la validation : recalcul du stock)
public sealed record DeclarationStocksFaite(
    int NumeroOf, string CleOf, string Article, string Indice, int NombreUnites, decimal Quantite, int NumeroSortie, bool Soldee,
    IReadOnlyList<string> Avertissements);
