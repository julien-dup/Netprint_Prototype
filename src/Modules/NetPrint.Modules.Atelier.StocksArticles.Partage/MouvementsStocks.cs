namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Mises en stock et transferts de StocksArticles (lot SA3) : fonctions 2, 4, 5 (emplacement, puis scan des unités ;
// controleSSCC types MSP / MSS / SVM) et 6 (toutes les unités d'un emplacement vers un autre)

// Types de contrôle de controleSSCC (et opération faite à la validation)
public static class TypesMouvementStocks
{
    public const string MiseEnStock = "MSP";          // fonction 2 : genereTransfertEmplacement
    public const string MiseEnStockSurplus = "MSS";   // fonction 4 : genereTransfertDepot vers le dépôt surplus
    public const string TransfertSurplus = "SVM";     // fonction 5 : genereTransfertDepot vers le dépôt principal
}

// Unités scannées pour un type et un emplacement de destination
public sealed record ControleMouvement(string Type, IReadOnlyList<string> Sscc, string Emplacement);

// Validation : unités contrôlées de nouveau, puis mouvement selon le type
public sealed record MouvementStocks(string Type, IReadOnlyList<string> Sscc, string Emplacement);

// Fonction 6 : unités (restées dans la liste) de l'emplacement d'origine vers celui de destination
public sealed record TransfertEmplacementStocks(string Origine, string Destination, IReadOnlyList<string> Sscc);

// Compte rendu d'une opération : message et avertissements (suites non faites après la validation : recalcul du stock)
public sealed record OperationStocks(string Message, IReadOnlyList<string> Avertissements);
