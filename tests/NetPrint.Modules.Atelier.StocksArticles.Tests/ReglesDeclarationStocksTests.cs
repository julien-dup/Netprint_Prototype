using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Contrôle MES des unités scannées pour la ligne d'OF choisie (lot SA2) : refus au premier SSCC en défaut, dans l'ordre du scan
public class ReglesDeclarationStocksTests
{
    private static readonly ArticleOf Ligne = new(2, "ART001", "01", "IMP", "Étui", 1000, 400, 0, false, 0, "", 0, true);

    private static UniteAtelier Unite(string sscc, string statut = "0", string article = "ART001", string indice = "01",
        int of = 12345, string cle = "A") =>
        new(sscc, statut, "", "", article, indice, "", of, cle, "", "", 100, "", 0, "", "", "", "", "", 0, "", 0, 0, "", 0, "", "",
            "", "", "", "", "", "");

    private static (string Message, string Sscc)? Refus(params UniteAtelier[] lues) =>
        ReglesDeclarationStocks.Refus(["S1", "S2"], lues, Ligne, 12345, "A");

    [Fact]
    public void Unites_de_la_ligne_acceptees() => Assert.Null(Refus(Unite("S1"), Unite("S2")));

    [Fact]
    public void Unite_inexistante_refusee() => Assert.Equal(("Unité inexistante.", "S2"), Refus(Unite("S1")));

    [Fact]
    public void Unite_deja_fabriquee_refusee() =>
        Assert.Equal(("L'unité S1 a déjà été fabriquée.", "S1"), Refus(Unite("S1", statut: "1"), Unite("S2")));

    [Fact]
    public void Autre_indice_refuse() =>
        Assert.Equal("S2", Refus(Unite("S1"), Unite("S2", indice: "02"))?.Sscc);

    [Fact]
    public void Autre_article_refuse() =>
        Assert.Equal(("L'unité S1 n'est pas de l'article ART001 / 01 (ART002 / 01).", "S1"), Refus(Unite("S1", article: "ART002"), Unite("S2")));

    [Fact]
    public void Autre_of_refuse() =>
        Assert.Equal(("L'unité S2 n'est pas de l'OF 12345/A (OF 12345/B).", "S2"), Refus(Unite("S1"), Unite("S2", cle: "B")));

    [Fact]
    public void Doublon_trouve() => Assert.Equal("S1", ReglesDeclarationStocks.Doublon(["S1", "S2", "S1"]));

    [Fact]
    public void Sans_doublon() => Assert.Null(ReglesDeclarationStocks.Doublon(["S1", "S2"]));
}
