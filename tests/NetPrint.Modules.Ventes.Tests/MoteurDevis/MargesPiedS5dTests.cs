using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5d : pied mille plus (SPRECA, méthodes A et F), coefficients de marge par poste (F17, SPKOEF), zones étendues
// d'AA000Z, coefficients prix (F14). Valeurs attendues calculées à la main avec les troncatures de DEV100.
public class MargesPiedS5dTests
{
    private static decimal D(string v) => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);

    // Commission 5 %, escompte 2 %, manutention 0,10 € / kg, frais administratifs 15 €
    private static readonly TauxPiedEnregistres Taux = new(5, 0, 0, 0, 0, 0, 0.10m, 15, 0, 0, 2, 0, 0);
    // TFM : FG papier 10, main d'œuvre 20, machine 30, sous-traitance 5, matière 8, PV mini 10, PV conseillé 25
    private static readonly decimal[] Tfm = [10, 20, 30, 5, 8, 10, 25, 0, 0, 0];

    private static ResultatPied Pied(decimal diviseur) => CalculDev100.Pied(new EntreesPied("A", 0, 0, 0, 0, 0, 0, 0, 0, 0, Tfm, Taux,
        1000, diviseur, new EntreesMillePlus(12.34m, 100, 100, 20, 30, 40, 60, 100, 50.5m)));

    [Fact]
    public void Pied_mille_plus_methode_A()
    {
        var m = Pied(1000).MillePlus!;
        // FG : manutention 5,05 + papier 10,00 + sous-traitance 1,50 + matière 1,60 + MO 12,00 + machine 12,00
        Assert.Equal(42.15m, m.FraisGeneraux);
        Assert.Equal(262.34m, m.Pra);
        // taux PV conseillé : 1 / 1,25 − (5 + 2) / 100 = 0,73 ; (262,34 + 42,15) / 0,73 = 417,1095… → 417,10
        Assert.Equal(417.10m, m.PvConseille);
        Assert.Equal(8.34m, m.Majorations);          // 2 % de 417,10 = 8,342
        Assert.Equal(20.85m, m.FraisCommerciaux);    // 5 % de 417,10 = 20,855
        Assert.Equal(333.68m, m.PrixRevient);
        // taux PV mini : 1 / 1,1 = 0,9090 ; 333,68 / 0,9090 = 367,0847… → 367,08
        Assert.Equal(367.08m, m.PvMini);
        Assert.Equal(367.08m, m.PvMiniUv);           // diviseur 1000 : 1000 / 1000 = 1
        Assert.Equal(417.10m, m.PvConseilleUv);
    }

    [Fact]
    public void Pied_mille_plus_a_l_unite_et_au_forfait()
    {
        var unite = Pied(1).MillePlus!;
        Assert.Equal(0.37m, unite.PvMiniUv);         // 367,08 / 1000 arrondi
        Assert.Equal(0.42m, unite.PvConseilleUv);    // 0,4171 arrondi
        var forfait = Pied(999999999).MillePlus!;
        Assert.Equal(417.10m, forfait.PvConseilleUv);
    }

    [Fact]
    public void Pied_sans_mille_plus() =>
        Assert.Null(CalculDev100.Pied(new EntreesPied("A", 0, 0, 0, 0, 0, 0, 0, 0, 0, Tfm, Taux, 1000, 1000)).MillePlus);

    // ---------- Postes (F17) ----------
    private static readonly decimal[] Tranches = [100, 500, 1000, 5000, 10000];
    private static readonly decimal[] CoefsTranches = [30, 25, 20, 15, 10];

    [Theory]
    [InlineData("50", "30")]
    [InlineData("100", "30")]
    [InlineData("101", "25")]
    [InlineData("5000", "15")]
    [InlineData("9999", "10")]
    [InlineData("20000", "10")]
    public void Coefficient_par_tranche(string montant, string attendu) =>
        Assert.Equal(D(attendu), MargesPostes.Tranche(D(montant), Tranches, CoefsTranches));

    [Fact]
    public void Valeur_d_un_poste_tronquee() => Assert.Equal(138.88m, MargesPostes.Valeur(123.45m, 12.5m));

    private static List<LigneMarge> Lignes() =>
    [
        new() { Code = "M   ", PrQuantite = 100, PrMillePlus = 10, Coef = 10 },
        new() { Code = "1ABC", PrQuantite = 33.33m, PrMillePlus = 3.33m, Coef = 15 },
    ];

    [Fact]
    public void Totaux_des_postes()
    {
        var t = MargesPostes.Totaux(Lignes(), 5000, 1000, 6.67m);
        Assert.Equal(133.33m, t.Pra);
        Assert.Equal(148.32m, t.PvRemis);            // 110,00 + 38,32
        Assert.Equal(14.82m, t.PvRemisMillePlus);    // 11,00 + 3,82
        Assert.Equal(29.66m, t.PvRemisUv);           // 148,32 / 5000 = 0,029664 × 1000
        Assert.Equal(1.0594m, t.CoefMoyen);          // 148,32 / 140,00
        Assert.Equal(148.32m, MargesPostes.Totaux(Lignes(), 5000, RecapDevis.Forfait, 0).PvRemisUv);
    }

    [Fact]
    public void Cumul_d_une_operation_dans_son_poste()
    {
        var postes = new Dictionary<string, PosteMarge>();
        var ordre = new List<string>();
        var section = new Section { Id = "ABC", Atelier = "1", NomCourt = "OFFSET", Marge = 12.5m };
        MargesPostes.Cumuler(postes, ordre, section, 50, 1.234m, 0.5555m);
        MargesPostes.Cumuler(postes, ordre, section, 50, 1.234m, 0.5555m);
        var p = Assert.Single(postes.Values);
        Assert.Equal(new[] { "1ABC" }, ordre);
        Assert.Equal("OFFSET", p.Libelle);
        Assert.Equal(12.5m, p.CoefDefaut);
        Assert.Equal(123.40m, p.PrQuantite);
        Assert.Equal(55.54m, p.PrMillePlus);         // 27,77 puis 27,77 + 27,775 = 55,545 → 55,54
        Assert.Equal(2.46m, p.Quantite);             // 1,23 puis 1,23 + 1,234 → 2,46
    }

    [Fact]
    public void Coefficient_du_devis_prioritaire()
    {
        var postes = new[] { new PosteMarge("M   ", "Matières", 0, 10, 1, 7), new PosteMarge("P   ", "Papiers", 0, 10, 1, 9) };
        var lignes = MargesPostes.Lignes(postes, new Dictionary<string, decimal> { ["P   "] = 3 });
        Assert.Equal(new[] { 7m, 3m }, lignes.Select(x => x.Coef));
    }

    // ---------- AA000Z (CFOPT3) ----------
    [Theory]
    [InlineData("0150", 2, "1.50")]
    [InlineData("    ", 2, "0")]
    [InlineData("015}", 2, "-1.50")]
    [InlineData("01A", 0, "11")]
    public void Zone_etendue(string texte, int decimales, string attendu) =>
        Assert.Equal(D(attendu), MargesPostes.Etendu(texte, decimales));

    [Fact]
    public void Zone_etendue_mal_formee() => Assert.Null(MargesPostes.Etendu("12X", 0));

    [Fact]
    public void Parametres_des_marges()
    {
        var tv = "00100005000100005000" + "10000";
        var cfopt3 = "1250" + "0500" + "0000" + tv + "0300002500020000150001000" + tv + "0200002000020000200002000";
        var p = new ParametresGeneraux();
        Assert.True(MargesPostes.LireParametres(cfopt3, p));
        Assert.Equal(12.50m, p.CoefMargeMatieres);
        Assert.Equal(5.00m, p.CoefMargeTransport);
        Assert.Equal(new[] { 100m, 500m, 1000m, 5000m, 10000m }, p.TranchesPapier);
        Assert.Equal(new[] { 30m, 25m, 20m, 15m, 10m }, p.CoefsPapier);
        Assert.Equal(new[] { 20m, 20m, 20m, 20m, 20m }, p.CoefsSousTraitance);
    }

    // ---------- Coefficients prix (F14) ----------
    [Fact]
    public void Coefficients_prix()
    {
        var a = new CoefficientsPrix("1", [1.5m, 2, 0, 0, 0, 0, 0, 0, 0, 0]);
        Assert.True(a.Identiques(new CoefficientsPrix("1 ", [1.5m, 2, 0, 0, 0, 0, 0, 0, 0, 0])));
        Assert.False(a.Identiques(CoefficientsPrix.Vide));
        Assert.Null(CoefficientsPrix.Controler("2", [9.999m]));
        Assert.NotNull(CoefficientsPrix.Controler("2", [10m]));
        Assert.NotNull(CoefficientsPrix.Controler("2", [1.2345m]));
    }
}
