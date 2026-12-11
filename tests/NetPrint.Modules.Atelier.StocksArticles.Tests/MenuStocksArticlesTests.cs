using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Menu de la version STOCKSARTICLES : ordre, libellés du terminal et droits de FEN_Menu (analyse § 2)
public class MenuStocksArticlesTests
{
    [Fact]
    public void Treize_fonctions_dans_l_ordre_du_terminal()
    {
        string[] attendus =
        [
            "Déclaration de fabrication", "Mise en stock magasin", "Sortie de stock - Prépa", "Mise en stock surplus",
            "Transfert surplus", "Transfert total d'un emplacement", "Conditionner", "Contenu d'un conditionnement",
            "Informations unité", "Consultation d'une référence", "Consultation d'un emplacement", "Sortie destruction",
            "Inventaire SSCC",
        ];
        var fonctions = VersionsStocksArticles.StocksArticles.Fonctions;
        Assert.Equal(Enumerable.Range(1, 13), fonctions.Select(f => f.Rang));
        Assert.Equal(attendus, fonctions.Select(f => f.Libelle));
        Assert.DoesNotContain(fonctions, f => f.Masquee);
    }

    [Fact]
    public void Consultation_ouvre_les_fonctions_9_10_11() =>
        Assert.Equal([9, 10, 11], VersionsStocksArticles.StocksArticles.Visibles([DroitsStocks.Consultation]).Select(f => f.Rang));

    [Fact]
    public void Conditionnement_ouvre_les_fonctions_7_et_8() =>
        Assert.Equal([7, 8], VersionsStocksArticles.StocksArticles.Visibles([DroitsStocks.Conditionnement]).Select(f => f.Rang));

    // StocksArticles PETREL (lot PET1) : même menu (FEN_Menu identique), libellé propre
    [Fact]
    public void Petrel_a_le_menu_de_StocksArticles()
    {
        var petrel = VersionsStocksArticles.Petrel;
        Assert.Equal(("PET", "Stocks articles PETREL", VersionsStocksArticles.Famille), (petrel.Code, petrel.Libelle, petrel.Famille));
        Assert.Equal(VersionsStocksArticles.StocksArticles.AdresseMenu, petrel.AdresseMenu);
        Assert.Same(VersionsStocksArticles.StocksArticles.Fonctions, petrel.Fonctions);
    }

    [Theory]
    [InlineData("PET", "PET")]
    [InlineData("pet", "PET")]
    [InlineData("STOCKSARTICLES", "STOCKSARTICLES")]
    [InlineData("", "STOCKSARTICLES")]
    [InlineData(null, "STOCKSARTICLES")]
    public void Menu_de_la_version_de_la_session(string? code, string attendu) =>
        Assert.Equal(attendu, VersionsStocksArticles.De(code).Code);

    [Fact]
    public void Chaque_droit_du_menu_a_sa_colonne() =>
        Assert.All(VersionsStocksArticles.StocksArticles.Fonctions,
            f => Assert.True(Donnees.StocksArticlesDb2.ColonnesDroits.ContainsKey(f.Droit), $"{f.Droit} sans colonne USERS_TAB"));
}
