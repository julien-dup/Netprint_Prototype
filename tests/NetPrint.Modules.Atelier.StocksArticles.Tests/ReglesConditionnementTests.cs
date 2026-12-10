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
}
