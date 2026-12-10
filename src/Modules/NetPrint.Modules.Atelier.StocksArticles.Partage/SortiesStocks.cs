namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Sortie destruction et inventaire SSCC de StocksArticles (fonctions 12 et 13, lot SA6)

// Type de sortie (genereSortie) : sortie simple ou destruction
public static class TypesSortie
{
    public const string Sortie = "S";
    public const string Destruction = "D";
}

// Sortie demandée : type, n° de bon (facultatif, A700F.MVBON), unités
public sealed record SortieStocks(string Type, string Bon, IReadOnlyList<string> Sscc)
{
    public const int LongueurBon = 10;
}

// Pointage d'un inventaire (pointeSSCC) : SSCC trouvés sur un emplacement
public sealed record PointageInventaire(int Inventaire, string Emplacement, IReadOnlyList<string> Sscc);
