using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Rangement et transferts (lot T3) : règles sans base reprises du PHP rest_netprint (GRAStockageKimmel,
// genereTransfertEmplacement, APGenereTransfertDepotDetail / Global, APGenereEntreeSimple, emplacement/{code}).
// Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesMouvements
{
    // Lignes de la saisie des palettes (10 au plus, comme le terminal)
    public const int MaximumLignesPalettes = 10;

    // Unités d'un transfert de dépôt en détail (20 zones de scan au terminal)
    public const int MaximumUnitesTransfert = 20;

    // Code d'emplacement mis en forme avec des points (STO005.PSEMP1 / 2 / 3 : longueurs des segments), comme le PHP : code
    // complété à 8, 2e segment si le code le dépasse, 3e segment (le reste) au-delà
    public static string FormaterEmplacement(string code, int longueur1, int longueur2, int longueur3)
    {
        var e = code.PadRight(8);
        var texte = Morceau(e, 0, longueur1);
        if (longueur2 > 0 && e.Length > longueur1 + longueur2) texte += "." + Morceau(e, longueur1, longueur2);
        if (longueur3 > 0 && e.Length > longueur1 + longueur2 + 1) texte += "." + Morceau(e, longueur1 + longueur2, e.Length);
        return texte.TrimEnd('.', ' ');
    }

    private static string Morceau(string texte, int debut, int longueur) =>
        debut >= texte.Length || longueur <= 0 ? "" : texte.Substring(debut, Math.Min(longueur, texte.Length - debut)).Trim();

    // Fusion de palettes : deux unités au moins, toutes du même article, indice et lot (OF), au même dépôt ; null si elles
    // peuvent fusionner (le PHP ne le vérifiait pas et prenait l'article de la dernière)
    public static (string Message, string Sscc)? RefusFusion(IReadOnlyList<NetPrint.Modules.Atelier.ProduitsFinis.Donnees.UniteMouvement> unites)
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

    // OF saisi (« 12345A » ou « 1234A ») : n° et clé, comme le PHP (complété à 6 par des zéros à gauche) ; null si invalide
    public static (int Numero, string Cle)? Of(string saisie)
    {
        var s = (saisie ?? "").Trim().Replace("/", "");
        if (s.Length is < 2 or > 6) return null;
        s = s.PadLeft(6, '0');
        return int.TryParse(s[..5], out var numero) && numero > 0 ? (numero, s[5..]) : null;
    }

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
