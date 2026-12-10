using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Sortie destruction (lot SA6) : contrôle SOR (messages du PHP), code mouvement, n° de bon
public class ReglesSortieTests
{
    [Theory]
    [InlineData("1", null)]
    [InlineData("2", null)]
    [InlineData("0", "Unité S1 non fabriquée.")]
    [InlineData("3", "L'unité S1 est en prépa.")]
    [InlineData("4", "L'unité S1 est conditionnée.")]
    [InlineData("5", "L'unité S1 est expédiée.")]
    [InlineData("6", "L'unité S1 est détruite.")]
    [InlineData("7", "Unité S1 inutilisable.")]
    public void Controle_sor(string statut, string? attendu) => Assert.Equal(attendu, ReglesSortie.Refus("S1", statut));

    [Fact]
    public void Code_mouvement_de_chaque_type()
    {
        Assert.Equal(ParametresStocks.MouvementSortieSimple, ReglesSortie.Code(TypesSortie.Sortie)?.Parametre);
        Assert.Equal(ParametresStocks.MouvementDestruction, ReglesSortie.Code(TypesSortie.Destruction)?.Parametre);
        Assert.Null(ReglesSortie.Code("X"));
    }

    [Fact]
    public void Bon_de_10_caracteres_au_plus()
    {
        Assert.Null(ReglesSortie.RefusBon(" 1234567890 "));
        Assert.Null(ReglesSortie.RefusBon(null));
        Assert.NotNull(ReglesSortie.RefusBon("12345678901"));
    }
}
