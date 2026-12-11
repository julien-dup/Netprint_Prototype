using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Conditionnement (lot SA5) : contrôle COL (messages du PHP), état des cartons, poids
public class ReglesConditionnementTests
{
    [Theory]
    [InlineData("3", 100, null)]
    [InlineData("3", 200, "L'unité S1 est préparée sur un autre OPR (200).")]
    [InlineData("4", 100, "L'unité S1 est déjà conditionnée.")]
    [InlineData("5", 100, "L'unité S1 est expédiée.")]
    [InlineData("6", 100, "L'unité S1 est détruite.")]
    [InlineData("7", 100, "Unité S1 inutilisable.")]
    [InlineData("2", 100, "L'unité S1 n'est pas préparée.")]
    [InlineData("0", 100, "L'unité S1 n'est pas préparée.")]
    public void Controle_col(string statut, int oprUnite, string? attendu) =>
        Assert.Equal(attendu, ReglesConditionnement.Refus("S1", statut, oprUnite, 100));

    [Fact]
    public void Carton_inexistant() => Assert.Equal("Le carton n'existe pas.", ReglesConditionnement.RefusCarton(null, false));

    [Fact]
    public void Carton_sur_un_bl_non_modifiable() =>
        Assert.Equal("Le carton 2 est sur le BL 555 : il ne peut plus être modifié.",
            ReglesConditionnement.RefusCarton(new CartonStocks(2, 0, true, 555, []), false));

    [Fact]
    public void Carton_cloture_contenu_non_modifiable()
    {
        var c = new CartonStocks(2, 12, true, 0, []);
        Assert.Equal("Le carton 2 est clôturé : ouvrez-le d'abord.", ReglesConditionnement.RefusCarton(c, true));
        Assert.Null(ReglesConditionnement.RefusCarton(c, false));
    }

    [Theory]
    [InlineData(0.0, "Le poids doit être renseigné.")]
    [InlineData(-1.0, "Le poids doit être renseigné.")]
    [InlineData(12.5, null)]
    [InlineData(10000.0, "Le poids fait au plus 9999 kg.")]
    public void Poids(double poids, string? attendu) => Assert.Equal(attendu, ReglesConditionnement.RefusPoids((decimal)poids));

    // ---------- Cartons typés de StocksArticles PETREL (lot PET2) ----------

    // calculePoidsCarton : quantité × poids unitaire / conditionnement, plus le poids à vide du type de carton
    [Fact]
    public void Poids_propose_des_unites_et_du_carton_vide() =>
        Assert.Equal(13.25m, ReglesConditionnement.PoidsPropose([(1000m, 5m, 1000m), (500m, 12m, 1000m), (300m, 4m, 0m)], 2.25m));

    [Fact]
    public void Poids_propose_d_un_carton_vide() => Assert.Equal(0.4m, ReglesConditionnement.PoidsPropose([], 0.4m));

    [Theory]
    [InlineData(false, 0.0, null)]
    [InlineData(true, 0.0, "La hauteur de palette doit être renseignée.")]
    [InlineData(true, 120.0, null)]
    [InlineData(true, 10000.0, "La hauteur de palette fait au plus 9999.")]
    public void Hauteur_exigee_pour_une_palette(bool palette, double hauteur, string? attendu) =>
        Assert.Equal(attendu, ReglesConditionnement.RefusHauteur(palette, (decimal)hauteur));

    [Theory]
    [InlineData(0, "Carton 40x30", "AUCUN")]
    [InlineData(12, "  ", "AUCUN")]
    [InlineData(12, " Carton 40x30 ", "Carton 40x30")]
    public void Designation_du_type(int matiere, string nom, string attendu) =>
        Assert.Equal(attendu, ReglesConditionnement.DesignationType(matiere, nom));

    [Theory]
    [InlineData("2", true)]
    [InlineData(" 2 ", true)]
    [InlineData("1", false)]
    [InlineData(null, false)]
    public void Palette_si_type_d_emballage_2(string? type, bool attendu) => Assert.Equal(attendu, ReglesConditionnement.EstPalette(type));
}
