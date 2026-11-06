using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5f : pied des méthodes B et C (SPRECA, REC250, SPCMAJ). Valeurs attendues calculées à la main avec les troncatures
// de DEV100 (zones 2 décimales, taux 8,4, Z184 18,4).
public class MethodesPiedS5fTests
{
    // Commission 5 % (ignorée en B et C), escompte 2 %, manutention 0,10 € / kg, frais administratifs 15 €
    private static readonly TauxPiedEnregistres Taux = new(5, 0, 0, 0, 0, 0, 0.10m, 15, 0, 0, 2, 0, 0);
    // TFM : FG papier 10, main d'œuvre 20, machine 30, sous-traitance 5, matière 8, PV mini 10, PV conseillé 25
    private static readonly decimal[] Tfm = [10, 20, 30, 5, 8, 10, 25, 0, 0, 0];
    private static readonly decimal[] Ratios = [1.10m, 1.20m, 1.30m, 1.40m, 1.50m, 1.60m, 1.70m, 1.80m, 1.90m, 2.00m];
    private static readonly decimal[] TauxCom = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private static EntreesMethodesPied Bc(decimal coefRep = 1, decimal pvRemis = 0, bool qj = true, bool stockage2 = false,
        bool cession = false, TranchesMethodeC? tranches = null) =>
        new(coefRep, pvRemis, 0, qj, 3, stockage2, 3, "2", [0.50m, 1.00m, 1.50m], cession, Ratios, TauxCom, tranches);

    // PRA = port 100 + papier 400 + matières 50 + sous-traitance 30 + ateliers 200 = 780 ; 1 000 exemplaires au mille
    private static ResultatPied Pied(string methode, EntreesMethodesPied bc) => CalculDev100.Pied(new EntreesPied(methode,
        100, 400, 400, 50, 30, 120, 80, 200, 50, Tfm, Taux, 1000, 1000, Methodes: bc));

    [Fact]
    public void Methode_B_sans_PV_remis()
    {
        var p = Pied("B", Bc());
        Assert.True(p.MethodePortee);
        // TPRAPG = 780 + majoration quantité juste 3 % (23,40) + manutention 5 + frais administratifs 15 = 823,40
        // taux total 0,02 ; PV mini : 823,40 / (0,9090 − 0,02) = 926,20 ; PV conseillé : 823,40 / 0,78 = 1 055,64
        Assert.Equal(926.20m, p.PvMini);
        Assert.Equal(1055.64m, p.PvConseille);
        // ratio : 1 055,64 / (823,40 + 21,1128 → 844,51) = 1,25 → tranche 1,30 → 3 % × 1,00
        Assert.Equal(3.00m, p.Detail!.TauxCommission);
        Assert.Equal(1055.64m, p.Detail.PvEnDehors);
        Assert.Equal(23.40m, p.Detail.MajorationQuantiteJuste);
        Assert.Equal(105.56m, p.FraisGeneraux);          // 10 % de 1 055,64
        Assert.Equal(21.11m, p.Escompte);                // 2 % de 1 055,64
        Assert.Equal(64.51m, p.Majorations);             // 21,11 + 20,00 + 23,40
        Assert.Equal(31.66m, p.FraisCommerciaux);        // 3 % de 1 055,64
        Assert.Equal(844.51m, p.Detail.PraTotal);        // 780 + 64,51
        Assert.Equal(981.73m, p.PrixRevient);            // 844,51 + 31,66 + 105,56
        Assert.Equal(926.20m, p.PvMiniUv);
    }

    [Fact]
    public void Methode_B_avec_PV_remis_et_coefficient_du_representant()
    {
        var p = Pied("B", Bc(coefRep: 0.80m, pvRemis: 1200));
        // V(38) = 1 200 ; ratio 1 200 / (823,40 + 24,00) = 1,416 → 1,42 → tranche 1,50 → 5 % × 0,80 = 4 %
        Assert.Equal(1200m, p.Detail!.PvEnDehors);
        Assert.Equal(4.00m, p.Detail.TauxCommission);
        Assert.Equal(120.00m, p.FraisGeneraux);
        Assert.Equal(67.40m, p.Majorations);             // 24,00 + 20,00 + 23,40
        Assert.Equal(48.00m, p.FraisCommerciaux);
        Assert.Equal(847.40m, p.Detail.PraTotal);
        Assert.Equal(1015.40m, p.PrixRevient);
        Assert.Equal(1055.64m, p.PvConseille);           // calculé sans commission, inchangé
    }

    [Fact]
    public void Methode_B_prix_de_cession_sans_PV_mini()
    {
        var p = Pied("B", Bc(cession: true));
        Assert.Equal(0m, p.PvMini);
        Assert.Equal(1055.64m, p.PvConseille);
    }

    [Fact]
    public void Methode_B_frais_de_stockage_deuxieme_formule()
    {
        // TPRAPG = 780 + 20 = 800 ; 800 × 3 mois / 100 = 24 × CMFS2 (1,00) = 24,00 → TPRAPG 824
        var p = Pied("B", Bc(qj: false, stockage2: true));
        Assert.Equal(24.00m, p.Detail!.FraisStockageDeuxieme);
        Assert.Equal(24.00m, p.FraisStockage);           // F5TFST nul : le montant de la 2e formule reste
        Assert.Equal(1056.41m, p.PvConseille);           // 824 / 0,78 = 1 056,41
    }

    [Fact]
    public void Methode_B_sans_donnees_non_portee()
    {
        var p = CalculDev100.Pied(new EntreesPied("B", 100, 400, 400, 50, 30, 120, 80, 200, 50, Tfm, Taux, 1000, 1000));
        Assert.False(p.MethodePortee);
    }

    [Fact]
    public void Methode_C_tranches_F500F()
    {
        var tr = new TranchesMethodeC(V(500, 1000, 2000), V(0.10m, 0.20m, 0.30m), V(0.05m, 0.08m, 0.10m), V(0.20m, 0.25m, 0.30m),
            V(0.03m, 0.04m, 0.05m));
        var p = Pied("C", Bc(tranches: tr));
        // FG comme A : 5 + 40 + 1,50 + 4 + 16 + 36 + 15 = 117,50 ; TPRAPG 897,50 → tranche 2 (≤ 1 000) : mini 0,08, conseillée 0,25
        // marge 0,25 → tranche 3 de TMA (≤ 0,30) : commission 5 %
        Assert.Equal(117.50m, p.FraisGeneraux);
        Assert.Equal(5.00m, p.Detail!.TauxCommission);
        // taux total (2 + 5) / 100 = 0,07 ; PV conseillé 897,50 / 0,73 = 1 229,45
        Assert.Equal(1229.45m, p.PvConseille);
        Assert.Equal(24.58m, p.Majorations);
        Assert.Equal(61.47m, p.FraisCommerciaux);
        Assert.Equal(983.55m, p.PrixRevient);
        Assert.Equal(1062.26m, p.PvMini);               // 983,55 / 0,9259
    }

    [Fact]
    public void Rang_recule_sur_les_valeurs_nulles()
    {
        Assert.Equal(2, MethodesPied.Rang(897, V(500, 1000, 2000), V(1, 1, 1)));
        Assert.Equal(3, MethodesPied.Rang(5000, V(500, 1000, 2000), V(1, 1, 1)));
        Assert.Equal(2, MethodesPied.Rang(5000, V(500, 1000, 2000), V(1, 1, 0)));
        Assert.Equal(1, MethodesPied.Rang(100, V(500, 1000, 2000), V(1, 1, 1)));
    }

    [Fact]
    public void Table_de_commission()
    {
        Assert.Equal(0.0300m, MethodesPied.TauxTableCommission(1.25m, Ratios, TauxCom));
        Assert.Equal(0.1000m, MethodesPied.TauxTableCommission(2.50m, Ratios, TauxCom));
        Assert.Equal(0.0100m, MethodesPied.TauxTableCommission(0.50m, Ratios, TauxCom));
    }

    [Fact]
    public void Coefficient_quantite_juste_DEV041F()
    {
        var table = new[]
        {
            new CoefficientsQuantite("A", "01", "", V(500, 1000, 5000), V(5, 3, 1)),
            new CoefficientsQuantite("", "", "", V(1000), V(9)),
        };
        Assert.Equal(3m, MethodesPied.CoefficientQuantiteJuste(table, "A", "01", "02", 800));    // clé type + catégorie
        Assert.Equal(0m, MethodesPied.CoefficientQuantiteJuste(table, "A", "01", "", 9000));     // aucune quantité ≥
        Assert.Equal(9m, MethodesPied.CoefficientQuantiteJuste(table, "B", "07", "", 1000));     // cas général
    }

    [Fact]
    public void Lecture_des_tranches_F500F()
    {
        var un = "0000500" + "0001000" + new string('0', 13 * 7) + "1000" + "2000" + new string('0', 13 * 4);
        var deux = "0500" + new string('0', 14 * 4) + "2000" + new string('0', 14 * 4) + "0300" + new string('0', 14 * 4);
        var f500f = new List<(string, string)> { ("000110  ", un), ("00012A  ", deux) };
        var tr = MethodesPied.Tranches(f500f, 1, "A", "01")!;     // catégorie 01 absente : catégorie à blanc
        Assert.Equal(new[] { 500m, 1000m, 0m }, tr.Valeurs[..3]);
        Assert.Equal(new[] { 0.1m, 0.2m }, tr.Marges[..2]);
        Assert.Equal(0.05m, tr.MargesMini[0]);
        Assert.Equal(0.2m, tr.MargesConseillees[0]);
        Assert.Equal(0.03m, tr.Commissions[0]);
    }

    private static decimal[] V(params decimal[] v) => [.. v, .. new decimal[15 - v.Length]];
}
