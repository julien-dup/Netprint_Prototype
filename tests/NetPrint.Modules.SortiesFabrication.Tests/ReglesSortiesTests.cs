using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;

namespace NetPrint.Modules.SortiesFabrication.Tests;

// Règles de calcul des sorties de fabrication (DOS600, WinDev SortiesFabrication ; docs/analyse-sorties-fabrication.md § 4)
public class ReglesSortiesTests
{
    private static ParametresSorties Parametres(string sop20 = "", bool valoriser = true) =>
        new(sop20, valoriser, "NE", "P1", "P2", "P3", "SF", DepotPrincipal: 1, SolderParDefaut: false, RecopierEmballage: false,
            EmplacementDefaut: "", EvenementSoldeInsuffisant: false);

    private static ValorisationLigne Valorisation(
        decimal coefArticle = 1, int commande = 0, decimal coefCommande = 0, decimal prixVenteCommande = 0, decimal prixCommande = 0,
        decimal quantiteCommande = 0, decimal prixRevientArticle = 0, decimal prixVenteArticle = 0, decimal prixRevientDevis = 0,
        decimal quantiteDevis = 0) =>
        new(coefArticle, commande, coefCommande, prixVenteCommande, prixCommande, quantiteCommande, prixRevientArticle,
            prixVenteArticle, prixRevientDevis, quantiteDevis);

    [Theory]
    [InlineData("1", "", "NE")]
    [InlineData("2", "1", "P1")]
    [InlineData("2", "2", "P2")]
    [InlineData("2", "3", "P3")]
    [InlineData("2", " ", "")]       // produit fini sans type de facturation : aucun type de stock (WinDev)
    [InlineData("3", "", "SF")]
    [InlineData("4", "", "")]
    public void Type_de_stock_de_l_article(string typeArticle, string typeFacturation, string attendu) =>
        Assert.Equal(attendu, ReglesSorties.TypeStock(Parametres(), typeArticle, typeFacturation));

    [Theory]
    [InlineData(false, 100, 50, 200, false)]
    [InlineData(false, 100, 100, 200, true)]   // ≥ à fabriquer : soldé (WinDev)
    [InlineData(true, 0, 10, 200, true)]       // case « Solder »
    public void Article_solde(bool solder, int deja, int saisi, int aFabriquer, bool attendu) =>
        Assert.Equal(attendu, ReglesSorties.Soldee(solder, deja, saisi, aFabriquer));

    [Theory]
    [InlineData(1000, 50, 900, 150, false)]   // 1 050 = commandé + tolérance
    [InlineData(1000, 50, 900, 151, true)]
    [InlineData(1000, 0, 900, 500, false)]    // pas de tolérance : pas de contrôle (DOS600)
    [InlineData(0, 50, 900, 500, false)]      // pas de quantité commandée : pas de contrôle
    public void Type_1_cumul_au_plus_commande_plus_tolerance(int commandee, int tolerance, int deja, int saisi, bool depasse) =>
        Assert.Equal(depasse, ReglesSorties.DepasseCommande(commandee, tolerance, deja, saisi));

    [Fact]
    public void Dlu_de_la_ligne_sinon_mois_de_l_article()
    {
        var date = new DateOnly(2026, 12, 3);
        Assert.Equal(20270115, ReglesSorties.Dlu(20270115, 6, date));
        Assert.Equal(20270603, ReglesSorties.Dlu(0, 6, date));
        Assert.Equal(20270603, ReglesSorties.Dlu(20271345, 6, date));   // DLU de la ligne invalide : ignorée
        Assert.Equal(0, ReglesSorties.Dlu(0, 0, date));
    }

    [Theory]
    [InlineData(500, 1000, 2000, true)]   // moins que l'affecté
    [InlineData(1000, 1000, 2000, false)]
    [InlineData(1500, 0, 2000, true)]     // pas d'affecté : comparé à l'à fabriquer
    [InlineData(2000, 0, 2000, false)]
    public void Evenement_9011_solde_insuffisant(int cumul, int affecte, int aFabriquer, bool attendu) =>
        Assert.Equal(attendu, ReglesSorties.SoldeInsuffisant(cumul, affecte, aFabriquer));

    [Fact]
    public void Sans_valorisation_le_prix_est_nul() =>
        Assert.Equal(0m, ReglesSorties.PrixEntree(Parametres("3", valoriser: false), Valorisation(prixRevientArticle: 12.5m)));

    [Fact]
    public void Valorisation_au_prix_de_revient_du_devis()
    {
        // 1 200 € pour 10 000 ex., article au mille (coefficient 1 000) : 120,00 le mille
        Assert.Equal(120.00m, ReglesSorties.PrixEntree(Parametres("2"),
            Valorisation(coefArticle: 1000, prixRevientDevis: 1200, quantiteDevis: 10_000)));
        // quantité du devis à 0 : pas de division (WinDev)
        Assert.Equal(1200.00m, ReglesSorties.PrixEntree(Parametres("2"), Valorisation(coefArticle: 1, prixRevientDevis: 1200)));
    }

    [Fact]
    public void Valorisation_au_prix_de_vente_de_la_commande_ramene_a_l_unite_de_l_article()
    {
        // 45 € le mille sur la commande (coefficient 1 000), article à l'unité : 0,045 → arrondi à 0,05
        Assert.Equal(0.05m, ReglesSorties.PrixEntree(Parametres("4"),
            Valorisation(coefArticle: 1, commande: 12345, coefCommande: 1000, prixVenteCommande: 45)));
        // unité de la commande « 999999999 » : ramené à la quantité commandée
        Assert.Equal(0.30m, ReglesSorties.PrixEntree(Parametres("4"),
            Valorisation(coefArticle: 1, commande: 12345, coefCommande: 999_999_999, prixVenteCommande: 3000, quantiteCommande: 10_000)));
        // sans commande : prix de vente de l'article ; mode 5 : prix de revient de l'article
        Assert.Equal(2.35m, ReglesSorties.PrixEntree(Parametres("4"), Valorisation(prixVenteArticle: 2.345m)));
        Assert.Equal(1.2m, ReglesSorties.PrixEntree(Parametres("5"), Valorisation(prixRevientArticle: 1.2m)));
    }

    [Fact]
    public void Prix_trop_grand_remplace_par_zero_mais_connu_avant_pour_l_avertissement()
    {
        Assert.Equal(0m, ReglesSorties.PrixEntree(Parametres("3"), Valorisation(prixRevientArticle: 100_000m)));
        Assert.Equal(100_000m, ReglesSorties.PrixEntreeBrut(Parametres("3"), Valorisation(prixRevientArticle: 100_000m)));
    }

    [Fact]
    public void Unite_999999999_vaut_1_pour_l_article()
    {
        Assert.Equal(1m, ReglesSorties.CoefficientArticle(999_999_999m));
        Assert.Equal(1000m, ReglesSorties.CoefficientArticle(1000m));
    }

    // ---------- SF2 : production déclarée (POPT01) et surplus (POPT07) ----------

    [Theory]
    [InlineData(100, 0, 10, false)]      // rien de pointé : pas de contrôle
    [InlineData(100, 100, 10, false)]
    [InlineData(101, 100, 10, true)]     // au-dessus du pointé
    [InlineData(90, 100, 10, false)]     // pointé moins 10 % : accepté
    [InlineData(89, 100, 10, true)]      // en dessous de la tolérance
    [InlineData(99, 100, 0, true)]
    public void Ecart_avec_la_production_declaree(int saisi, int declaree, int tolerance, bool ecart) =>
        Assert.Equal(ecart, ReglesSorties.EcartProductionDeclaree(saisi, declaree, tolerance) is not null);

    [Theory]
    [InlineData(12345, 1000, 600, 400, false)]   // 1 000 = affecté
    [InlineData(12345, 1000, 601, 400, true)]
    [InlineData(0, 1000, 5000, 0, false)]        // sans commande servie : pas de surplus
    [InlineData(12345, 1000, 0, 2000, false)]    // rien au dépôt principal
    public void Surplus(int commande, int affecte, int auPrincipal, int dejaSorti, bool attendu) =>
        Assert.Equal(attendu, ReglesSorties.EnSurplus(commande, affecte, auPrincipal, dejaSorti));

    [Fact]
    public void Ventilation_du_surplus_par_emplacement()
    {
        // affecté 1 000, déjà sorti 400 au dépôt principal : 600 au principal, le reste au dépôt de surplus 9
        var saisies = new[]
        {
            new RepartitionSortie { Quantite = 500, Depot = 1, Emplacement = "A1", Observation = "lot 1" },
            new RepartitionSortie { Quantite = 300, Depot = 1, Emplacement = "B2" },
            new RepartitionSortie { Quantite = 200, Depot = 1, Emplacement = "a1" },   // même emplacement que la 1re
        };
        var v = ReglesSorties.VentilationSurplus(saisies, depotPrincipal: 1, depotSurplus: 9, quantiteAffectee: 1000, dejaSortiAuDepotPrincipal: 400);
        Assert.Equal(
            new[] { (600, 1, "A1"), (100, 9, "A1"), (300, 9, "B2") },
            v.Select(r => (r.Quantite ?? 0, r.Depot ?? 0, r.Emplacement)).ToArray());
        Assert.Equal("lot 1", v[0].Observation);
    }

    [Fact]
    public void Ventilation_tout_au_surplus_quand_l_affecte_est_deja_sorti()
    {
        var v = ReglesSorties.VentilationSurplus([new RepartitionSortie { Quantite = 50, Depot = 1 }], 1, 9, quantiteAffectee: 100, dejaSortiAuDepotPrincipal: 120);
        Assert.Equal(new[] { (50, 9) }, v.Select(r => (r.Quantite ?? 0, r.Depot ?? 0)).ToArray());
    }

    // ---------- SF3 : caisses (DOS008) ----------

    [Theory]
    [InlineData(1000, 0, 250, 1, 4)]      // emballage de l'article
    [InlineData(1000, 300, 250, 1, 4)]    // emballage saisi d'abord : 3,33 → 4
    [InlineData(1000, 500, 250, 1.5, 3)]
    [InlineData(10, 0, 0, 0.5, 5)]        // sans emballage : quantité × PSCOEF
    [InlineData(1, 1000, 0, 1, 1)]        // arrondi supérieur
    public void Nombre_de_caisses(int quantite, int emballageSaisi, int emballageArticle, double coefficient, int attendu) =>
        Assert.Equal(attendu, ReglesSorties.NombreCaisses(quantite, emballageSaisi, emballageArticle, (decimal)coefficient));
}
