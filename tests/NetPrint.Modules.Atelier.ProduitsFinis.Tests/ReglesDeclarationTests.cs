using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Déclaration de fabrication (lot T1) : règles de GRAGenereSortieFab (PHP rest_netprint, GRAPPG), analyse
// docs/atelier/analyse-T1.md
public class ReglesDeclarationTests
{
    private static ValorisationDeclaration Valorisation(
        string mode, decimal prixRevientArticle = 0, int commande = 0, decimal coefArticle = 1, decimal coefCommande = 0,
        decimal prixVenteCommande = 0, decimal prixCommande = 0, decimal quantiteCommande = 0) =>
        new(mode, prixRevientArticle, commande, coefArticle, coefCommande, prixVenteCommande, prixCommande, quantiteCommande);

    private static UniteControlee Unite(string sscc, int of = 12345, string cle = "1", string article = "ART", string indice = "") =>
        new(sscc, article, indice, "Désignation", "REF", 1, "888", 100, of, cle, "Client");

    [Fact]
    public void Lot_et_cle_du_verrou()
    {
        Assert.Equal("012341", ReglesDeclaration.Lot(1234, "1"));
        Assert.Equal("0008012341", ReglesDeclaration.CleVerrou(8, 1234, "1"));
    }

    [Theory]
    [InlineData(true, "D")]
    [InlineData(false, "P")]
    public void Type_de_sortie(bool aSolder, string attendu) => Assert.Equal(attendu, ReglesDeclaration.TypeSortie(aSolder));

    [Theory]
    [InlineData(true, 1000, 0, 100, true)]       // l'opérateur solde
    [InlineData(false, 1000, 800, 100, false)]   // lancé non atteint
    [InlineData(false, 1000, 900, 100, true)]    // lancé atteint
    [InlineData(false, 1000, 950, 100, true)]    // lancé dépassé
    public void Article_solde(bool aSolder, int lance, int deja, int quantite, bool attendu) =>
        Assert.Equal(attendu, ReglesDeclaration.Soldee(aSolder, lance, deja, quantite));

    [Fact]
    public void Valorisation_3_prix_de_revient_de_l_article() =>
        Assert.Equal(12.5m, ReglesDeclaration.PrixEntree(Valorisation("3", prixRevientArticle: 12.5m)));

    [Fact]
    public void Valorisation_4_prix_de_vente_de_la_commande_ramene_a_l_unite_de_l_article() =>
        // DNPUS 30 le mille (coef 1000), article à l'unité (coef 1) : 30 × 1 / 1000
        Assert.Equal(0.03m, ReglesDeclaration.PrixEntree(Valorisation("4", commande: 5000, coefArticle: 1, coefCommande: 1000,
            prixVenteCommande: 30m)));

    [Fact]
    public void Valorisation_5_prix_de_la_commande_tronque_a_4_decimales() =>
        // 10 / 3 = 3,33333… → 3,3333 (bcdiv tronque)
        Assert.Equal(3.3333m, ReglesDeclaration.PrixEntree(Valorisation("5", commande: 5000, coefArticle: 1, coefCommande: 3,
            prixCommande: 10m)));

    [Fact]
    public void Valorisation_unite_de_commande_sans_coefficient_divise_par_la_quantite_commandee() =>
        Assert.Equal(0.25m, ReglesDeclaration.PrixEntree(Valorisation("4", commande: 5000, coefArticle: 1,
            coefCommande: ReglesDeclaration.CoefficientSansUnite, prixVenteCommande: 1000m, quantiteCommande: 4000m)));

    [Fact]
    public void Valorisation_article_sans_coefficient_compte_1() =>
        Assert.Equal(2m, ReglesDeclaration.PrixEntree(Valorisation("4", commande: 5000,
            coefArticle: ReglesDeclaration.CoefficientSansUnite, coefCommande: 10, prixVenteCommande: 20m)));

    [Theory]
    [InlineData("4", 0, 1000)]     // sans commande
    [InlineData("5", 5000, 0)]     // sans unité de commande
    [InlineData("1", 5000, 1000)]  // mode non valorisé par la tablette
    [InlineData("", 5000, 1000)]
    public void Valorisation_nulle(string mode, int commande, int coefCommande) =>
        Assert.Equal(0m, ReglesDeclaration.PrixEntree(Valorisation(mode, prixRevientArticle: 9m, commande: commande,
            coefCommande: coefCommande, prixVenteCommande: 50m, prixCommande: 50m)));

    [Fact]
    public void Valorisation_quantite_commandee_nulle_donne_0() =>
        Assert.Equal(0m, ReglesDeclaration.PrixEntree(Valorisation("4", commande: 5000,
            coefCommande: ReglesDeclaration.CoefficientSansUnite, prixVenteCommande: 50m, quantiteCommande: 0)));

    [Fact]
    public void Valorisation_au_dela_du_plafond_donne_0() =>
        Assert.Equal(0m, ReglesDeclaration.PrixEntree(Valorisation("3", prixRevientArticle: 100_000m)));

    [Fact]
    public void Unites_d_un_meme_article_d_un_meme_OF_acceptees() =>
        Assert.Null(ReglesDeclarationPpg.Refus([Unite("1"), Unite("2")]));

    [Fact]
    public void Unite_sans_OF_refusee() =>
        Assert.Equal("2", ReglesDeclarationPpg.Refus([Unite("1"), Unite("2", of: 0)])?.Sscc);

    [Theory]
    [InlineData(99999, "1", "ART", "")]
    [InlineData(12345, "2", "ART", "")]
    [InlineData(12345, "1", "AUTRE", "")]
    [InlineData(12345, "1", "ART", "A")]
    public void Unites_de_plusieurs_OF_ou_articles_refusees(int of, string cle, string article, string indice) =>
        Assert.Equal("2", ReglesDeclarationPpg.Refus([Unite("1"), Unite("2", of, cle, article, indice)])?.Sscc);

    [Theory]
    [InlineData("0", 100, null)]
    [InlineData("1", 100, "L'unité 1 a déjà été fabriquée.")]
    [InlineData("0", 0, "L'unité 1 est épuisée.")]
    public void Controle_du_scan_de_declaration(string statut, int quantite, string? attendu) =>
        Assert.Equal(attendu, ControlesUnites.Refus(TypesControle.DeclarationFab,
            new UniteLue("1", statut, quantite, "", Unite("1"))));

    [Fact]
    public void Fonction_1_livree_pour_le_droit_de_declaration()
    {
        var f = Assert.Single(FonctionsAtelier.Visibles([DroitsAtelier.DeclarationFab]));
        Assert.Equal(1, f.Rang);
        Assert.Equal(AdressesProduitsFinis.DeclarationFabrication, f.Adresse);
    }
}
