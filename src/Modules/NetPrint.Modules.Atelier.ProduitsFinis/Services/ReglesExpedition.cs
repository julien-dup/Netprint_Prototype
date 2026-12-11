using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Expédition (lot T6) : règles sans base reprises du PHP rest_netprint (PPGcontroleSSCC types PREPI et EXP,
// PPGpreBLPalettePicking, preBLExpediePalette, editeFicheExpedition) et des écrans PrepaPicking3 / ChargementExpedition2.
// Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesExpedition
{
    // Picking : la quantité saisie doit être la quantité prévue au pré-BL (contrôle du terminal) ; null si elle convient
    public static string? RefusPicking(decimal quantite, decimal prevue) =>
        quantite <= 0 ? "La quantité totale doit être renseignée."
        : quantite != prevue ? "La quantité totale est différente de la quantité prévue."
        : null;

    // Chargement (contrôle EXP) : unité pointée (statut 3), dans l'emplacement du pré-BL, prévue au pré-BL, pas en attente de
    // picking ; null si elle peut être chargée
    public static string? RefusChargement(string sscc, string statut, string emplacement, string emplacementPreBl,
        IReadOnlyList<LignePrevue> prevues, int preBl)
    {
        if (statut != "3") return $"L'unité {sscc} n'a pas été pointée ou est déjà expédiée.";
        if (emplacement.Trim() != emplacementPreBl.Trim()) return $"L'unité {sscc} n'est pas dans l'emplacement {emplacementPreBl.Trim()}.";
        if (prevues.Count == 0) return $"L'unité {sscc} n'est pas prévue dans le pré-BL {preBl}.";
        if (prevues.Any(p => p.Picking)) return $"L'unité {sscc} n'a pas été pickée.";
        return null;
    }

    // Palette du pré-BL dans les dépôts de la tablette (preBL de GRAPHIDECOR) : dépôt de stock payé si le pré-BL est en stock payé
    // (EXP509.HSTOCKP = O), de stock non payé s'il ne l'est pas (N), l'un ou l'autre sinon
    public static bool DansDepotsTablette(string? stockPaye, int depot, int nonPaye, int paye) => (stockPaye ?? "").Trim() switch
    {
        "O" => depot == paye,
        "N" => depot == nonPaye,
        _ => depot == nonPaye || depot == paye,
    };

    // Paramètre de la fiche d'expédition (DOS156NAV, DOS157NAV) : société sur 4, pré-BL sur 6, dépôt sur 3, profil d'impression sur 10
    public static string ParametreFiche(int societe, int preBl, int depot, string profil)
    {
        var p = profil.Trim().ToUpperInvariant();
        return $"{societe:0000}{preBl:000000}{depot:000}{(p.Length <= 10 ? p : p[..10]),-10}";
    }
}
