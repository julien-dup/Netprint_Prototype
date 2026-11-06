using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5i : copie vers une autre destination (SPCHCO / FCHCO, écran 0 de DEV100)
public class CopieDevisS5iTests
{
    private static readonly ReferentielEntete Referentiel = new(
        new Dictionary<int, RepresentantDevis> { [12] = new(12, "DUPONT", 4.5m, 1.25m) },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["JD"] = "JULIEN" },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private static EtatEntete Source() => new(
        "DEPLIANT", "", 20261105, "N", 0, "M. DURAND", "", "", 0, 12, 4.5m, "JD", 210, 297, 0, "M", 0, 0, 1, 0, 0,
        "E", 1, 0, "", 0, "", 5, "");

    private static Devis Devis() => new()
    {
        TypeDevis = "C", CollectifClient = 411000, ClientId = 25, enlevementAlivrer = "A", typePort = "F",
        transporteur = new Transporteur { Id = 4 }, nombreLieuxLivraison = 2, DestinationFacturation = "L",
        FractionLivraisons = 3, EspacementMois = 2, ModeFacturation = "1",
    };

    [Fact]
    public void Destination_normalisee()
    {
        Assert.Equal(new DestinationCopie("T", 0, 0, 0), new DestinationCopie("T", 411000, 25, 7).Normalisee());
        Assert.Equal(new DestinationCopie("C", 0, 0, 7), new DestinationCopie("C", 411000, 0, 7).Normalisee());
        Assert.Equal(new DestinationCopie("C", 411000, 25, 0), new DestinationCopie("C", 411000, 25, 7).Normalisee());
        Assert.Equal("prospect 7", new DestinationCopie("C", 0, 0, 7).Libelle);
    }

    [Fact]
    public void Devis_type_conditions_de_livraison_de_FCHCO()
    {
        var d = Devis();
        CopieDevis.Appliquer(d, new DestinationCopie("T", 0, 0, 0), null);
        Assert.Equal("T", d.TypeDevis);
        Assert.Equal(0, d.ClientId);
        Assert.Equal("E", d.enlevementAlivrer);
        Assert.Equal(0, d.transporteur.Id);
        Assert.Equal(0, d.nombreLieuxLivraison);
        Assert.Equal("2", d.ModeFacturation);
    }

    [Fact]
    public void Client_conditions_de_livraison_donnees()
    {
        var d = Devis();
        CopieDevis.Appliquer(d, new DestinationCopie("C", 411000, 99, 0),
            [("DECLAL", "A"), ("DEPORT", "P"), ("DETRS", 8), ("DELIEU", 1), ("DEFAC", "F"), ("DEFRAC", 1), ("DEMOIS", 0), ("DEFATL", "2")]);
        Assert.Equal(99, d.ClientId);
        Assert.Equal(0, d.ProspectId);
        Assert.Equal("P", d.typePort);
        Assert.Equal(8, d.transporteur.Id);
        Assert.Equal("F", d.DestinationFacturation);
        Assert.Equal(1, d.FractionLivraisons);
    }

    [Fact]
    public void Controle_du_tiers_destinataire()
    {
        static DonneesCreation D(int cli, int prosp, TiersCreation? t) => new("C", cli == 0 ? 0 : 411000, cli, prosp, t, "EUR", "1", "", null, null);
        var ferme = new TiersCreation("DURAND", 20250101, "1", "EUR", "", 0, 0, 0, 30, 0);
        var qualite3 = new TiersCreation("X", 0, "3", "", "", 0, 0, 0, 0, 0);
        Assert.Equal("Ce client est clôturé (74)", CreationDevis.ErreurTiers(D(25, 0, ferme)));
        Assert.Equal("Client 411000 25 inexistant (3)", CreationDevis.ErreurTiers(D(25, 0, null)));
        Assert.Equal("Il est interdit de faire un devis pour un prospect de qualité 3 (70)", CreationDevis.ErreurTiers(D(0, 7, qualite3)));
        Assert.Null(CreationDevis.ErreurTiers(D(25, 0, qualite3 with { Qualite = "2" })));   // sous-catégorie non contrôlée
    }

    [Fact]
    public void Autre_tiers_interlocuteur_efface_et_devis_type_fabricant_du_profil()
    {
        var c = EnteteDevis.DefautsCopie(Source(), new DefautsEnteteClient(false, 12, 0, "AB", "O"), [], Referentiel, "A", "1", "PR",
            autreTiers: true);
        Assert.Equal("", c.Contact);
        Assert.Equal("AB", c.Fabricant);
        var t = EnteteDevis.DefautsCopie(Source(), DefautsEnteteClient.Vide, [], Referentiel, "A", "1", "PR", devisType: true);
        Assert.Equal("PR", t.Fabricant);
        Assert.Equal(0, t.Representant);
    }
}
