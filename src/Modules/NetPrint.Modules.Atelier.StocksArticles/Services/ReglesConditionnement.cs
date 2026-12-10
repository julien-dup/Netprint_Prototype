using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Conditionnement de StocksArticles (lot SA5) : contrôle COL de controleSSCC (messages du PHP) et état des cartons.
// Règles sans base, testées par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesConditionnement
{
    // Poids maximal d'un carton (kg) : garde de saisie
    public const decimal PoidsMaximum = 9999;

    // Refus d'une unité à mettre dans un carton de l'OPR ; null si elle passe (préparée, statut 3, sur cet OPR)
    public static string? Refus(string sscc, string statut, int numeroOpr, int opr) => statut.Trim() switch
    {
        "4" => $"L'unité {sscc} est déjà conditionnée.",
        "5" => $"L'unité {sscc} est expédiée.",
        "6" => $"L'unité {sscc} est détruite.",
        "7" => $"Unité {sscc} inutilisable.",
        not "3" => $"L'unité {sscc} n'est pas préparée.",
        _ when numeroOpr != opr => $"L'unité {sscc} est préparée sur un autre OPR ({numeroOpr}).",
        _ => null,
    };

    // Refus d'une opération sur un carton : inexistant ; sur un BL (le PHP l'acceptait : fiche WebServicesPHP) ; contenu modifié
    // ou clôture d'un carton clôturé ; null si elle est permise
    public static string? RefusCarton(CartonStocks? carton, bool ouvertExige)
    {
        if (carton is null) return "Le carton n'existe pas.";
        if (carton.SurBl) return $"Le carton {carton.Numero} est sur le BL {carton.NumeroBl} : il ne peut plus être modifié.";
        if (ouvertExige && carton.Cloture) return $"Le carton {carton.Numero} est clôturé : ouvrez-le d'abord.";
        return null;
    }

    public static string? RefusPoids(decimal poids) =>
        poids <= 0 ? "Le poids doit être renseigné."
        : poids > PoidsMaximum ? $"Le poids fait au plus {PoidsMaximum:0} kg."
        : null;
}
