using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Adresses de livraison (DEV100 SPCHAL, chargement de D50001, SPSOR) sur une fiche client fictive
public class AdressesLivraisonTests
{
    private static readonly AdresseLivraison Facturation = new(0, "SA", "CLIENT", "1 RUE A", "", "45000", "ORLEANS", 1, "45", "Quai 2");
    private static readonly AdresseLivraison Usine = new(12, "", "USINE", "ZI NORD", "", "37000", "TOURS", 2, "37");
    private static readonly AdresseLivraison Depot = new(13, "", "DEPOT", "ZA SUD", "", "41000", "BLOIS", 1, "41");
    private static readonly AdresseLivraison Routeur = new(0, "", "ROUTEUR", "PORT", "", "76600", "LE HAVRE", 3, "76");

    private static AdressesClient Client(int defaut = 0, int routeur = 0) =>
        new(false, Facturation, defaut, routeur, routeur > 0 ? Routeur : null, [Usine, Depot]);

    [Fact]
    public void Adresse_de_facturation_par_defaut_pour_la_quantite_du_devis()
    {
        var l = Assert.Single(AdressesLivraison.Charger(Client(), "F", 1, 5000, 7));
        Assert.Equal("CLIENT", l.RaisonSociale);
        Assert.Equal(5000, l.Quantite);
        Assert.Equal("45", l.Departement);
        Assert.Equal(7, l.Transporteur);
        Assert.Equal(0, l.Priorite);
    }

    [Fact]
    public void Adresse_par_defaut_du_carnet()
    {
        var l = Assert.Single(AdressesLivraison.Charger(Client(defaut: 13), "F", 1, 5000, 0));
        Assert.Equal("DEPOT", l.RaisonSociale);
        Assert.Equal(13, l.Priorite);              // DEPRIO = n° de l'adresse (ALNLIG)
        Assert.Equal(5000, l.Quantite);
    }

    [Fact]
    public void Carnet_d_adresses_quantites_a_saisir()
    {
        var lignes = AdressesLivraison.Charger(Client(), "L", 2, 5000, 0);
        Assert.Equal(new[] { "USINE", "DEPOT" }, lignes.Select(x => x.RaisonSociale));
        Assert.All(lignes, x => Assert.Equal(0, x.Quantite));
    }

    [Fact]
    public void Routeur_seulement_si_le_client_en_a_un()
    {
        Assert.Equal("ROUTEUR", Assert.Single(AdressesLivraison.Charger(Client(routeur: 5), "R", 1, 5000, 0)).RaisonSociale);
        Assert.Equal("CLIENT", Assert.Single(AdressesLivraison.Charger(Client(), "R", 1, 5000, 0)).RaisonSociale);
    }

    [Fact]
    public void Combine_facturation_routeur_puis_carnet()
    {
        var lignes = AdressesLivraison.Charger(Client(routeur: 5), "C", 3, 5000, 0);
        Assert.Equal(new[] { "CLIENT", "ROUTEUR", "USINE", "DEPOT" }, lignes.Select(x => x.RaisonSociale));
    }

    [Fact]
    public void Livraison_enregistree_sans_adresse_completee_puis_reduite()
    {
        var carnet = new LivraisonDevis { Priorite = 12, Quantite = 100, Departement = "99" };
        AdressesLivraison.Completer(carnet, Client());
        Assert.Equal("USINE", carnet.RaisonSociale);
        Assert.Equal("37", carnet.Departement);
        Assert.Equal((true, false), AdressesLivraison.Reduire(carnet, Client()));

        var facturation = new LivraisonDevis { Quantite = 100 };
        AdressesLivraison.Completer(facturation, Client());
        Assert.Equal("CLIENT", facturation.RaisonSociale);
        Assert.Equal("45", facturation.Departement);
        Assert.Equal((true, true), AdressesLivraison.Reduire(facturation, Client()));

        var saisie = new LivraisonDevis { RaisonSociale = "AUTRE", Ville = "PARIS", Departement = "75" };
        Assert.Equal((false, false), AdressesLivraison.Reduire(saisie, Client()));
    }
}
