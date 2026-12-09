using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Mises en stock et transferts (lot SA3) : contrôles MSP, MSS, SVM de controleSSCC (messages du PHP)
public class ReglesMouvementsStocksTests
{
    private const int Surplus = 2;

    private static UniteAtelier Unite(string statut = "2", int depot = 1, string emplacement = "A01") =>
        new("S1", statut, "", "", "ART", "", "", 12345, "A", "", "", 100, "", depot, "", emplacement, "", "", "", 0, "", 0, 0, "", 0,
            "", "", "", "", "", "", "", "");

    private static string? Refus(string type, UniteAtelier u) => ReglesMouvementsStocks.Refus(type, u, "B02", Surplus);

    [Theory]
    [InlineData("1", null)]
    [InlineData("2", null)]
    [InlineData("3", null)]
    [InlineData("0", "L'unité S1 n'a pas été fabriquée.")]
    [InlineData("4", "L'unité S1 est conditionnée ou expédiée.")]
    [InlineData("5", "L'unité S1 est conditionnée ou expédiée.")]
    public void Mise_en_stock_magasin(string statut, string? attendu) =>
        Assert.Equal(attendu, Refus(TypesMouvementStocks.MiseEnStock, Unite(statut)));

    [Fact]
    public void Mise_en_stock_magasin_refuse_l_emplacement_de_l_unite() =>
        Assert.Equal("L'unité S1 est déjà dans l'emplacement B02.", Refus(TypesMouvementStocks.MiseEnStock, Unite(emplacement: "B02")));

    [Theory]
    [InlineData("1", null)]
    [InlineData("2", null)]
    [InlineData("0", "L'unité S1 n'a pas été fabriquée.")]
    [InlineData("3", "L'unité S1 est en préparation, conditionnée ou expédiée.")]
    public void Mise_en_stock_surplus(string statut, string? attendu) =>
        Assert.Equal(attendu, Refus(TypesMouvementStocks.MiseEnStockSurplus, Unite(statut)));

    [Theory]
    [InlineData("2", Surplus, null)]
    [InlineData("2", 1, "L'unité S1 n'est pas en surplus.")]
    [InlineData("0", Surplus, "L'unité S1 n'a pas été fabriquée.")]
    [InlineData("4", Surplus, "L'unité S1 est en préparation, conditionnée ou expédiée.")]
    public void Transfert_surplus(string statut, int depot, string? attendu) =>
        Assert.Equal(attendu, Refus(TypesMouvementStocks.TransfertSurplus, Unite(statut, depot)));

    [Theory]
    [InlineData(TypesMouvementStocks.MiseEnStock, DroitsStocks.MiseEnStock)]
    [InlineData(TypesMouvementStocks.MiseEnStockSurplus, DroitsStocks.MiseEnStockSurplus)]
    [InlineData(TypesMouvementStocks.TransfertSurplus, DroitsStocks.TransfertSurplus)]
    [InlineData("MES", null)]
    public void Droit_de_chaque_type(string type, string? droit) => Assert.Equal(droit, ReglesMouvementsStocks.Droit(type));

    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(2, 2, false)]
    public void Meme_depot_change_seulement_d_emplacement(int depotUnite, int destination, bool transfert) =>
        Assert.Equal(transfert, ReglesMouvementsStocks.TransfertDeDepot(depotUnite, destination));
}
