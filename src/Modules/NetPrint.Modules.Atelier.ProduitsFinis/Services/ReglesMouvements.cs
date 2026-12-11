using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Rangement et transferts (lot T3) : règles sans base reprises du PHP rest_netprint (GRAStockageKimmel,
// genereTransfertEmplacement, APGenereTransfertDepotDetail / Global, APGenereEntreeSimple).
// Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesMouvements
{
    // Stockage de GRAPHIDECOR (FEN_StockageKimmel2) : première unité (hors palette groupée « G ») qui n'est dans aucun des dépôts
    // de la tablette ; null si toutes y sont
    public static string? HorsDepotsTablette(IEnumerable<UniteControlee> unites, int nonPaye, int paye) =>
        unites.FirstOrDefault(u => !u.Sscc.StartsWith('G') && u.Depot != nonPaye && u.Depot != paye)?.Sscc;

    // Lignes de la saisie des palettes (10 au plus, comme le terminal)
    public const int MaximumLignesPalettes = 10;

    // Unités d'un transfert de dépôt en détail (20 zones de scan au terminal)
    public const int MaximumUnitesTransfert = 20;

    // Fusion de palettes : deux unités au moins, toutes du même article, indice et lot (OF), au même dépôt ; null si elles
    // peuvent fusionner (le PHP ne le vérifiait pas et prenait l'article de la dernière)
    public static (string Message, string Sscc)? RefusFusion(IReadOnlyList<NetPrint.Modules.Atelier.Donnees.UniteMouvement> unites)
    {
        if (unites.Count < 2) return ("Au moins deux unités doivent être saisies.", "");
        var p = unites[0];
        foreach (var u in unites.Skip(1))
            if (u.Article != p.Article || u.Indice != p.Indice || u.Lot != p.Lot || u.Depot != p.Depot)
                return ($"L'unité {u.Sscc} n'est pas du même article, du même OF ou du même dépôt que l'unité {p.Sscc}.", u.Sscc);
        return null;
    }

    // Prélèvement (picking sur groupage, reconditionnement) : quantité positive, au plus celle de l'unité ; null si elle convient
    public static string? RefusPrelevement(decimal quantite, decimal stock) =>
        quantite <= 0 ? "La quantité totale doit être renseignée."
        : quantite > stock ? "La quantité saisie doit être inférieure ou égale à la quantité en stock."
        : null;

    // Palette groupée : « G » + n° du compteur AA00082 (table GG) sur 8 chiffres
    public static string SsccGroupage(long numero) => $"G{numero:00000000}";

    // Réception Kimmel : dépôt de réception payé si le dépôt Kimmel de l'unité est facturé (B100F.DFACTUR = O), sinon non payé
    public static int DepotReception(bool depotFacture, int depotPaye, int depotNonPaye) => depotFacture ? depotPaye : depotNonPaye;

    // Pseudo-unité d'un dépôt géré en global : dépôt sur 3, article sur 15, indice sur 2 (calé à droite, comme le PHP), lot
    public static string SsccGlobal(int depot, string article, string indice, string lot) =>
        $"{depot:000}{article.Trim(),-15}{indice.Trim(),2}{lot}";

    // Palette créée par la tablette : « P » + n° du compteur GS1 (AA00082, table G1) sur 8 chiffres
    public static string SsccPalette(long numero) => $"P{numero:00000000}";

    public static (int Numero, string Cle)? Of(string saisie) => ReglesConsultationCommunes.Of(saisie);

    // Saisie des palettes : lignes complètes (nombre et quantité tous deux renseignés ou tous deux vides), 10 au plus, total
    // non nul ; null si elle est bonne
    public static string? RefusPalettes(IReadOnlyList<PalettesSaisies> palettes)
    {
        var lignes = palettes.Where(p => p.Nombre != 0 || p.Quantite != 0).ToList();
        if (lignes.Count == 0) return "Le nombre de palettes et leur quantité doivent être renseignés.";
        if (lignes.Count > MaximumLignesPalettes) return $"Au plus {MaximumLignesPalettes} lignes de palettes.";
        foreach (var p in lignes)
        {
            if (p.Nombre < 0 || p.Quantite < 0) return "Le nombre de palettes et la quantité doivent être positifs.";
            if (p.Quantite != 0 && p.Nombre == 0) return "Le nombre de palettes doit être renseigné.";
            if (p.Quantite == 0 && p.Nombre != 0) return "La quantité doit être renseignée.";
        }
        return null;
    }

    public static IReadOnlyList<PalettesSaisies> Lignes(IReadOnlyList<PalettesSaisies> palettes) =>
        [.. palettes.Where(p => p.Nombre > 0 && p.Quantite > 0)];

    public static int NombrePalettes(IReadOnlyList<PalettesSaisies> palettes) => Lignes(palettes).Sum(p => p.Nombre);

    public static decimal QuantitePalettes(IReadOnlyList<PalettesSaisies> palettes) => Lignes(palettes).Sum(p => p.Nombre * p.Quantite);
}
