using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Sortie destruction de StocksArticles (lot SA6) : contrôle SOR de controleSSCC (messages du PHP), paramètre du code mouvement.
// Règles sans base, testées par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesSortie
{
    // Refus d'une unité à sortir ; null si elle est fabriquée ou en stock (statut 1 ou 2)
    public static string? Refus(string sscc, string statut) => statut.Trim() switch
    {
        "1" or "2" => null,
        "4" => $"L'unité {sscc} est conditionnée.",
        "5" => $"L'unité {sscc} est expédiée.",
        "6" => $"L'unité {sscc} est détruite.",
        "7" => $"Unité {sscc} inutilisable.",
        "3" => $"L'unité {sscc} est en prépa.",
        "0" => $"Unité {sscc} non fabriquée.",
        var s => $"L'unité {sscc} a un statut inconnu ({s}).",
    };

    // Paramètre du code mouvement A700F et libellé du type ; null si le type est inconnu
    public static (string Parametre, string Libelle)? Code(string type) => type switch
    {
        TypesSortie.Sortie => (ParametresStocks.MouvementSortieSimple, "sortie"),
        TypesSortie.Destruction => (ParametresStocks.MouvementDestruction, "destruction"),
        _ => null,
    };

    // N° de bon (A700F.MVBON) : nettoyé ; trop long : refus
    public static string? RefusBon(string? bon) =>
        (bon ?? "").Trim().Length > SortieStocks.LongueurBon ? $"Le n° de bon fait au plus {SortieStocks.LongueurBon} caractères." : null;
}
