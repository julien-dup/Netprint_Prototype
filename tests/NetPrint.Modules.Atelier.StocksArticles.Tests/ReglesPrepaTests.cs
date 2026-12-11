using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Sortie de stock - Prépa (lot SA4) : règles de getOpr et de controleSSCC PREP
public class ReglesPrepaTests
{
    private static readonly AdresseLivraison Adresse = new("Livraison", "1 rue A", "", "31000", "Toulouse");
    private static readonly AdresseLivraison Ligne = new("Saisie", "2 rue B", "", "75001", "Paris");
    private static readonly AdresseLivraison Client = new("Client", "3 rue C", "", "69000", "Lyon");

    [Fact]
    public void Livraison_adresse_de_la_ligne_de_commande() => Assert.Equal(Adresse, ReglesPrepa.Livraison(3, Adresse, Ligne, Client));

    [Fact]
    public void Livraison_saisie_sur_la_ligne() => Assert.Equal(Ligne, ReglesPrepa.Livraison(0, Adresse, Ligne, Client));

    [Fact]
    public void Livraison_du_client() => Assert.Equal(Client, ReglesPrepa.Livraison(0, Adresse, Ligne with { Nom = "  " }, Client));

    [Fact]
    public void Texte_des_colonnes() => Assert.Equal("Fragile à poser", ReglesPrepa.Texte(["Fragile ", "", " à poser", "  "]));

    // StocksArticles PETREL (PETgetOpr) : commentaires de l'OPR gardés sur leurs lignes, lignes vides retirées
    [Fact]
    public void Lignes_des_colonnes() => Assert.Equal("Fragile\nà poser", ReglesPrepa.Lignes(["Fragile ", "", " à poser", "  "]));

    private const int Aujourdhui = 20261209;

    private static string? Refus(string statut = "2", string article = "ART", string indice = "", int dlu = 0) =>
        ReglesPrepa.Refus("S1", statut, article, indice, dlu, "ART", "", Aujourdhui);

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    public void Unite_a_preparer_acceptee(string statut) => Assert.Null(Refus(statut));

    [Theory]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("5")]
    public void Unite_deja_en_prepa_refusee(string statut) =>
        Assert.Equal("L'unité S1 est déjà en préparation ou conditionnée ou expédiée.", Refus(statut));

    [Fact]
    public void Dlu_depassee_refusee() => Assert.Equal("L'unité S1 a une DLU dépassée (08/12/2026).", Refus(dlu: 20261208));

    [Theory]
    [InlineData(0)]
    [InlineData(20261209)]
    public void Dlu_du_jour_ou_absente_acceptee(int dlu) => Assert.Null(Refus(dlu: dlu));

    [Fact]
    public void Autre_article_refuse() => Assert.Equal("L'unité S1 n'est pas de l'article de la ligne (ART).", Refus(article: "AUTRE"));

    [Fact]
    public void Autre_indice_refuse() => Assert.NotNull(Refus(indice: "B"));
}
