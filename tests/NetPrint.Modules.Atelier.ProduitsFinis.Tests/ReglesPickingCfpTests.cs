using NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Picking prépa CFP (lot CF3) : saisies de FEN_PrepaPicking1 à 3, contrôle PREPI, quantités de CFPpreBLPalettesExpe
public class ReglesPickingCfpTests
{
    [Theory]
    [InlineData("1234-1", 1)]
    [InlineData("001234-12", 12)]
    [InlineData(" 1234-07 ", 7)]
    public void Palette_expedition_bien_formee(string saisie, int numero) =>
        Assert.Equal((numero, (string?)null), ReglesPickingCfp.PaletteExpedition(saisie, 1234));

    [Theory]
    [InlineData("", "Le n° de palette expé doit être saisi.")]
    [InlineData("1234", ReglesPickingCfp.FormePalette)]
    [InlineData("1234-", ReglesPickingCfp.FormePalette)]
    [InlineData("1234-123", ReglesPickingCfp.FormePalette)]
    [InlineData("1234-A1", ReglesPickingCfp.FormePalette)]
    [InlineData("1235-1", "Le début du n° de palette expé doit être le n° du pré-BL.")]
    [InlineData("X-1", "Le début du n° de palette expé doit être le n° du pré-BL.")]
    public void Palette_expedition_refusee(string saisie, string refus) =>
        Assert.Equal(refus, ReglesPickingCfp.PaletteExpedition(saisie, 1234).Refus);

    [Theory]
    [InlineData("", "L'unité doit être saisie.")]
    [InlineData("G12345678", "L'unité doit être de forme P99999999.")]
    [InlineData("P1234567", "L'unité doit être de forme P99999999.")]
    [InlineData("P12345678", null)]
    public void Saisie_de_l_unite(string sscc, string? refus) => Assert.Equal(refus, ReglesPickingCfp.RefusSaisieUnite(sscc));

    [Theory]
    [InlineData("2", 0, "L'unité P1 est épuisée.")]
    [InlineData("3", 10, "L'unité P1 n'est pas en stock ou statut incorrect.")]
    [InlineData("1", 10, null)]
    [InlineData("2", 10, null)]
    public void Unite_en_stock(string statut, int quantite, string? refus) =>
        Assert.Equal(refus, ReglesPickingCfp.RefusUnite("P1", statut, quantite));

    private static readonly LignePourPicking Ligne = new(3, "ART", "01", 2, "01234A", true, false, 5, 40, 10);

    [Fact]
    public void Ligne_qui_correspond_a_l_unite() =>
        Assert.Null(ReglesPickingCfp.RefusLigne(Ligne, "P1", "ART", "01", 2, "01234A", 5, 1234));

    [Fact]
    public void Ligne_refusee()
    {
        const string Ecart = "L'article-OF-dépôt de P1 ne correspondent pas à la ligne choisie du pré-BL 1234.";
        Assert.Equal(Ecart, ReglesPickingCfp.RefusLigne(Ligne, "P1", "AUTRE", "01", 2, "01234A", 5, 1234));
        Assert.Equal(Ecart, ReglesPickingCfp.RefusLigne(Ligne, "P1", "ART", "01", 9, "01234A", 5, 1234));
        Assert.Equal(Ecart, ReglesPickingCfp.RefusLigne(Ligne, "P1", "ART", "01", 2, "09999A", 5, 1234));
        Assert.Equal(Ecart, ReglesPickingCfp.RefusLigne(Ligne with { PaletteIncomplete = false }, "P1", "ART", "01", 2, "01234A", 5, 1234));
        Assert.Equal("La ligne 3 du pré-BL 1234 est clôturée.",
            ReglesPickingCfp.RefusLigne(Ligne with { Cloturee = true }, "P1", "ART", "01", 2, "01234A", 5, 1234));
        Assert.Equal("La ligne 3 n'est pas sur la palette expé 1234-6.",
            ReglesPickingCfp.RefusLigne(Ligne, "P1", "ART", "01", 2, "01234A", 6, 1234));
    }

    [Theory]
    [InlineData(250, 10, 10, 0, 0, 50)]    // palette de la ligne : 100
    [InlineData(250, 0, 0, 20, 4, 10)]     // à défaut, celle de l'article : 80
    [InlineData(200, 10, 10, 0, 0, 0)]
    [InlineData(250, 0, 0, 0, 0, 250)]     // sans palette : toute la quantité
    public void Quantite_hors_palettes_completes(int quantite, int colisageLigne, int palettisationLigne, int colisageArticle,
        int palettisationArticle, int attendu) =>
        Assert.Equal(attendu, ReglesPickingCfp.HorsPalettesCompletes(quantite, colisageLigne, palettisationLigne, colisageArticle,
            palettisationArticle));

    [Theory]
    [InlineData(0, "La quantité totale doit être renseignée.")]
    [InlineData(41, "La quantité totale dépasse la quantité prévue (40).")]
    [InlineData(35, "La quantité totale dépasse la quantité de l'unité (30).")]
    [InlineData(25, "La quantité totale dépasse le reste à picker (20).")]
    [InlineData(20, null)]
    public void Quantite_saisie(int quantite, string? refus) =>
        Assert.Equal(refus?.Replace("(40)", $"({40:N0})").Replace("(30)", $"({30:N0})").Replace("(20)", $"({20:N0})"),
            ReglesPickingCfp.RefusQuantite(quantite, aPicker: 40, pickee: 20, unite: 30));
}
