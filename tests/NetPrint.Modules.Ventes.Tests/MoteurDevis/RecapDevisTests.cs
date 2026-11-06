using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Récap et prix remis (écran DEV10016) et hypothèses automatiques (DEV10022), lot S3b-3
public class RecapDevisTests
{
    private static readonly List<UniteVente> Unites =
    [
        new() { Id = "MI", Designation = "LE MILLE", DiviseurQuantite = 1000 },
        new() { Id = "UN", Designation = "L'UNITE", DiviseurQuantite = 1 },
        new() { Id = "FO", Designation = "FORFAIT", DiviseurQuantite = 999999999, Autout = true },
    ];

    [Theory]
    [InlineData("85.50", "5000", "1000", "427.50")]
    [InlineData("12.345", "333", "1000", "4.11")]       // 4,110885 tronqué
    [InlineData("1500", "5000", "999999999", "1500")]   // forfait
    [InlineData("10", "5000", "0", "0")]                // unité inconnue
    public void Pv_remis_total_REC400(string pv, string qte, string div, string attendu) =>
        Assert.Equal(decimal.Parse(attendu, System.Globalization.CultureInfo.InvariantCulture),
            RecapDevis.PvRemisTotal(D(pv), D(qte), D(div)));

    [Fact]
    public void Saisie_du_total_donne_le_prix_par_unite()
    {
        Assert.Equal(85.5m, RecapDevis.PvRemisDepuisTotal(427.5m, 5000, 1000));
        Assert.Equal(1500m, RecapDevis.PvRemisDepuisTotal(1500m, 5000, RecapDevis.Forfait));
        Assert.Equal(0m, RecapDevis.PvRemisDepuisTotal(100m, 0, 1000));
    }

    [Theory]
    [InlineData("1200", "1000", "1.2")]
    [InlineData("1000", "300", "3.333")]
    [InlineData("5000", "400", "0")]       // rapport ≥ 10 : non affiché
    [InlineData("0", "400", "0")]
    public void Coefficient_de_vente(string pv, string pr, string attendu) =>
        Assert.Equal(D(attendu), RecapDevis.Coefficient(D(pv), D(pr)));

    [Fact]
    public void Unite_inconnue_746()
    {
        Assert.Empty(RecapDevis.Controler(new EtatRecap("MI", 10, 0, 20261105, ""), Unites));
        Assert.Contains(RecapDevis.Controler(new EtatRecap("XX", 10, 0, 20261105, ""), Unites), e => e.Contains("746"));
    }

    [Fact]
    public void Ecriture_date_du_jour_si_vide_et_zero_sans_prix()
    {
        var jour = new DateTime(2026, 11, 5);
        Assert.Equal(20261105, RecapDevis.Ecriture(new EtatRecap("MI", 10, 0, 0, ""), jour).DatePrix);
        Assert.Equal(20261001, RecapDevis.Ecriture(new EtatRecap("MI", 10, 0, 20261001, ""), jour).DatePrix);
        Assert.Equal(0, RecapDevis.Ecriture(new EtatRecap("MI", 0, 5, 20261001, ""), jour).DatePrix);
    }

    [Fact]
    public void Remise_a_zero_et_application()
    {
        var d = new Devis { uniteVente = Unites[0], PVRemisEnUV = 85.5m, PVRemisMillePlus = 9m, DateProposition = new DateTime(2026, 10, 1), ObservationPrix = "OK" };
        var e = EtatRecap.De(d).SansPrix() with { Unite = "UN" };
        e.Appliquer(d, Unites);
        Assert.Equal("UN", d.uniteVente.Id);
        Assert.Equal(1, d.uniteVente.DiviseurQuantite);
        Assert.Equal(0m, d.PVRemisEnUV);
        Assert.Equal(default, d.DateProposition);
        Assert.Equal("OK", d.ObservationPrix);
        Assert.Equal(4, EtatRecap.De(d).Differences(new EtatRecap("MI", 85.5m, 9m, 20261001, "OK")));
    }

    [Fact]
    public void Hypotheses_automatiques_controles()
    {
        Assert.Empty(RecapDevis.ControlerHypotheses([1000, 2000, 0, 0, 0], [0, 8, 0, 0, 0]));
        Assert.Contains(RecapDevis.ControlerHypotheses([1000, 2000, 1000, 0, 0], [0, 0, 0, 0, 0]), e => e.Contains("853"));
        Assert.Contains(RecapDevis.ControlerHypotheses([1000, 0, 0, 0, 0], [0, 5, 0, 0, 0]), e => e.Contains("sans quantité"));
        var h = RecapDevis.HypothesesAuto([0, 2000, 0, 3000, 0], [0, 8, 0, 0, 0]);
        Assert.Equal([new HypotheseAuto(2000, 8), new HypotheseAuto(3000, 0)], h);
    }

    private static decimal D(string v) => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
}
