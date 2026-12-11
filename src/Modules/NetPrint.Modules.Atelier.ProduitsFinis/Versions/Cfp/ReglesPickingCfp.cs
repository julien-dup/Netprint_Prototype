namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

// =====================================================================
// Picking prépa CFP (lot CF3) : règles de FEN_PrepaPicking1 à 3 (ProduitsFinisCFP) et de CFPcontroleSSCC (type PREPI),
// CFPpreBLPalettesExpe, CFPpreBLPalettePicking (articles_controllerCFP.php de rest_netprintGRA).
// Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesPickingCfp
{
    public const string FormePalette = "Le n° de palette expé doit être de forme 999999-99.";

    // N° de palette d'expédition saisi « n° pré-BL-n° palette » (FEN_PrepaPicking1) : début = n° du pré-BL, fin = 1 ou 2
    // chiffres. Rend le n° de palette, ou le refus.
    public static (int Numero, string? Refus) PaletteExpedition(string saisie, int preBl)
    {
        saisie = (saisie ?? "").Trim();
        if (saisie == "") return (0, "Le n° de palette expé doit être saisi.");
        var tiret = saisie.IndexOf('-');
        if (tiret < 0) return (0, FormePalette);
        if (!int.TryParse(saisie[..tiret], out var debut) || debut != preBl)
            return (0, "Le début du n° de palette expé doit être le n° du pré-BL.");
        var fin = saisie[(tiret + 1)..].Trim();
        if (fin.Length is 0 or > 2 || !fin.All(char.IsAsciiDigit)) return (0, FormePalette);
        return (int.Parse(fin), null);
    }

    // Unité scannée (FEN_PrepaPicking2) : « P » suivi de 8 caractères
    public static string? RefusSaisieUnite(string sscc) =>
        sscc == "" ? "L'unité doit être saisie."
        : sscc[0] != 'P' || sscc.Length != 9 ? "L'unité doit être de forme P99999999."
        : null;

    // Unité (contrôle PREPI) : non épuisée, en stock (statut 1 ou 2)
    public static string? RefusUnite(string sscc, string statut, decimal quantite) =>
        quantite == 0 ? $"L'unité {sscc} est épuisée."
        : statut is not ("1" or "2") ? $"L'unité {sscc} n'est pas en stock ou statut incorrect."
        : null;

    // Ligne choisie (contrôle PREPI) : en palette incomplète (DPALINCOM = O), de l'article, indice, dépôt et lot de l'unité ;
    // pas clôturée ni d'une autre palette d'expédition (la liste de FEN_PrepaPicking1 ne la montrait pas)
    public static string? RefusLigne(LignePourPicking ligne, string sscc, string article, string indice, int depot, string lot,
        int palette, int preBl)
    {
        if (ligne.Cloturee) return $"La ligne {ligne.Ligne} du pré-BL {preBl} est clôturée.";
        if (ligne.Palette != palette) return $"La ligne {ligne.Ligne} n'est pas sur la palette expé {preBl}-{palette}.";
        if (!ligne.PaletteIncomplete || ligne.Article != article || ligne.Indice != indice || ligne.Depot != depot || ligne.Lot != lot)
            return $"L'article-OF-dépôt de {sscc} ne correspondent pas à la ligne choisie du pré-BL {preBl}.";
        return null;
    }

    // Quantité hors palettes complètes : reste de la division par la palette de la ligne (colisage DEEMBPE × palettisation
    // DENPALE), à défaut celle de l'article (DEMBP1 × ANPAL) ; sans palette, toute la quantité (le PHP divisait par zéro)
    public static decimal HorsPalettesCompletes(decimal quantite, decimal colisageLigne, decimal palettisationLigne,
        decimal colisageArticle, decimal palettisationArticle)
    {
        var palette = colisageLigne > 0 ? colisageLigne * palettisationLigne : colisageArticle * palettisationArticle;
        return palette > 0 ? quantite % palette : quantite;
    }

    // Quantité saisie (Controle_SaisiePicking de FEN_PrepaPicking3) : renseignée, au plus la quantité à picker, la quantité de
    // l'unité et le reste à picker
    public static string? RefusQuantite(decimal quantite, decimal aPicker, decimal pickee, decimal unite) =>
        quantite <= 0 ? "La quantité totale doit être renseignée."
        : quantite > aPicker ? $"La quantité totale dépasse la quantité prévue ({aPicker:N0})."
        : quantite > unite ? $"La quantité totale dépasse la quantité de l'unité ({unite:N0})."
        : quantite > aPicker - pickee ? $"La quantité totale dépasse le reste à picker ({aPicker - pickee:N0})."
        : null;
}

// Ligne du pré-BL relue pour le picking (EXP516 et son élément EXP510)
internal sealed record LignePourPicking(
    int Ligne, string Article, string Indice, int Depot, string Lot, bool PaletteIncomplete, bool Cloturee, int Palette,
    decimal APicker, decimal Pickee);
