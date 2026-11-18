using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Port des livraisons (DEV100 SPCLAD / SPCPOR / SPRCTR) sur des barèmes fictifs : cas non présents dans la base de test
// (transporteur le moins cher, « payant pour »), résultats calculés à la main d'après le RPG.
public class CalculPortTests
{
    // Tranches : 100, 200, 500, 1000, 3000, 9999 kg ; département 45
    private static ReferentielPort Referentiel(bool payantPour) => new(
        [100, 200, 500, 1000, 3000, 9999, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        [
            new BaremeTransport(1, 1, "45", 2, 10, 0, 0, "C", true),     // 10 € les 100 kg en tranche 200
            new BaremeTransport(1, 2, "45", 2, 12, 0, 0, "C", true),     // 12 € les 100 kg en tranche 200
            new BaremeTransport(1, 2, "45", 3, 5, 0, 0, "C", true),      // 5 € les 100 kg en tranche 500
            new BaremeTransport(1, 3, "45", 2, 1, 0, 0, "C", false),     // inactif : jamais retenu
        ],
        new Dictionary<int, decimal> { [1] = 2, [2] = 1 },
        payantPour, '2', 0, false);

    private static LivraisonPort Livraison(decimal port = 0) => new(0, 0, 1, "45", 0, 1000, 0, "", port, 0, 0);

    private static EntreesPort Entrees(string typePort = "F", decimal poidsEnregistre = 0, decimal port = 0) =>
        new("A", typePort, 0, 1, 1000, poidsEnregistre, 150, 0, [Livraison(port)]);

    [Fact]
    public void Le_transporteur_le_moins_cher_est_retenu()
    {
        var r = CalculPort.Calculer(Entrees(), Referentiel(payantPour: false));
        var l = Assert.Single(r.Livraisons);
        Assert.True(r.Recalcule);
        Assert.Equal(1, l.Transporteur);
        Assert.Equal("C", l.UnitePrix);
        Assert.Equal(150, l.PoidsALivrer);
        Assert.Equal(17.00m, l.MontantPort);              // 150 / 100 × 10 + 2 € de frais fixes
        Assert.Equal(15.00m, l.MontantPortMillePlus);     // 15 × 1000 / 1000 (sans les frais fixes)
        Assert.Equal(17.00m, r.Port);
    }

    [Fact]
    public void Payant_pour_le_poids_de_fin_de_tranche_dans_la_tranche_suivante()
    {
        var r = CalculPort.Calculer(Entrees(), Referentiel(payantPour: true));
        var l = Assert.Single(r.Livraisons);
        Assert.Equal(2, l.Transporteur);
        Assert.Equal(200, l.PoidsPayantPour);             // payé pour 200 kg au tarif de la tranche 500
        Assert.Equal(11.00m, l.MontantPort);              // 200 / 100 × 5 + 1 € de frais fixes
        Assert.Equal(10.00m, l.MontantPortMillePlus);
    }

    [Fact]
    public void Hors_franco_le_port_des_livraisons_est_nul()
    {
        var r = CalculPort.Calculer(Entrees(typePort: "D", port: 50), Referentiel(payantPour: false));
        Assert.Equal(0, r.Port);
        Assert.Equal(0, Assert.Single(r.Livraisons).MontantPort);
    }

    [Fact]
    public void Poids_inchange_le_port_enregistre_est_garde()
    {
        var r = CalculPort.Calculer(Entrees(poidsEnregistre: 150.2m, port: 99.99m), Referentiel(payantPour: false));
        Assert.False(r.Recalcule);
        Assert.Equal(99.99m, r.Port);
    }

    // Recette du 18/11 : port forcé (F13 de DEV100) : montant saisi gardé, port au mille = montant × 1000 / quantité du devis
    [Theory]
    [InlineData(0)]          // recalculé (poids changé)
    [InlineData(150)]        // poids inchangé : port enregistré gardé, puis forcé
    public void Port_force_remplace_le_bareme(decimal poidsEnregistre)
    {
        var e = Entrees(poidsEnregistre: poidsEnregistre, port: 99.99m);
        e = e with { Livraisons = [e.Livraisons[0] with { PortForce = 40.5m }] };
        var r = CalculPort.Calculer(e, Referentiel(payantPour: false));
        var l = Assert.Single(r.Livraisons);
        Assert.Equal(40.50m, l.MontantPort);
        Assert.Equal(40.50m, l.MontantPortMillePlus);     // 40,50 × 1000 / 1000
        Assert.Equal(40.50m, r.Port);
    }

    [Fact]
    public void Port_force_ignore_hors_franco()
    {
        var e = Entrees(typePort: "D");
        e = e with { Livraisons = [e.Livraisons[0] with { PortForce = 40.5m }] };
        Assert.Equal(0, CalculPort.Calculer(e, Referentiel(payantPour: false)).Port);
    }

    [Fact]
    public void Enlevement_client_sans_port()
    {
        var e = Entrees() with { Enlevement = "E" };
        Assert.Equal(0, CalculPort.Calculer(e, Referentiel(payantPour: false)).Port);
    }
}
