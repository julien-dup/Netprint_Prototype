using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Sortie de stock - Prépa (lot SA4) : règles de getOpr et de controleSSCC PREP
public class ReglesPrepaTests
{
    private static readonly (string, string, string) Adresse = ("Livraison", "31000", "Toulouse");
    private static readonly (string, string, string) Ligne = ("Saisie", "75001", "Paris");
    private static readonly (string, string, string) Client = ("Client", "69000", "Lyon");

    [Fact]
    public void Livraison_adresse_de_la_ligne_de_commande() => Assert.Equal(Adresse, ReglesPrepa.Livraison(3, Adresse, Ligne, Client));

    [Fact]
    public void Livraison_saisie_sur_la_ligne() => Assert.Equal(Ligne, ReglesPrepa.Livraison(0, Adresse, Ligne, Client));

    [Fact]
    public void Livraison_du_client() => Assert.Equal(Client, ReglesPrepa.Livraison(0, Adresse, ("  ", "", ""), Client));

    [Fact]
    public void Texte_des_colonnes() => Assert.Equal("Fragile à poser", ReglesPrepa.Texte(["Fragile ", "", " à poser", "  "]));
}
