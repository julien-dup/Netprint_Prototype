using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Mises en stock et transferts de StocksArticles (lot SA3) : contrôles MSP, MSS et SVM de controleSSCC (messages du PHP),
// faits au scan et de nouveau à la validation. Règles sans base, testées par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesMouvementsStocks
{
    // Garde technique (liste IN des requêtes) : le PHP n'avait pas de limite
    public const int MaximumUnites = 100;

    // Droit exigé par un type (celui de la fonction qui l'emploie) ; null si le type est inconnu
    public static string? Droit(string type) => type switch
    {
        TypesMouvementStocks.MiseEnStock => DroitsStocks.MiseEnStock,
        TypesMouvementStocks.MiseEnStockSurplus => DroitsStocks.MiseEnStockSurplus,
        TypesMouvementStocks.TransfertSurplus => DroitsStocks.TransfertSurplus,
        _ => null,
    };

    // genereTransfertDepot : une unité d'un autre dépôt est transférée (A700F S / E) ; au dépôt de destination, elle change
    // seulement d'emplacement (A900F)
    public static bool TransfertDeDepot(int depotUnite, int destination) => depotUnite != destination;

    // Refus d'une unité pour un type ; null si elle passe. Emplacement : destination ; dépôt surplus : paramètre DEPOTSURPLUS.
    public static string? Refus(string type, UniteAtelier u, string emplacement, int depotSurplus)
    {
        var s = u.Sscc.Trim();
        var statut = u.Statut.Trim();
        switch (type)
        {
            case TypesMouvementStocks.MiseEnStock:
                if (statut == "0") return $"L'unité {s} n'a pas été fabriquée.";
                if (u.Emplacement.Trim() == emplacement.Trim()) return $"L'unité {s} est déjà dans l'emplacement {emplacement.Trim()}.";
                return statut is "1" or "2" or "3" ? null : $"L'unité {s} est conditionnée ou expédiée.";
            case TypesMouvementStocks.MiseEnStockSurplus:
                if (statut == "0") return $"L'unité {s} n'a pas été fabriquée.";
                return statut is "1" or "2" ? null : $"L'unité {s} est en préparation, conditionnée ou expédiée.";
            case TypesMouvementStocks.TransfertSurplus:
                if (u.Depot != depotSurplus) return $"L'unité {s} n'est pas en surplus.";
                if (statut == "0") return $"L'unité {s} n'a pas été fabriquée.";
                return statut is "1" or "2" ? null : $"L'unité {s} est en préparation, conditionnée ou expédiée.";
            default:
                return $"Type de contrôle « {type} » inconnu.";
        }
    }
}
