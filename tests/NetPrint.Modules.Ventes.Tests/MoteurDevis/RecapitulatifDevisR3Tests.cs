using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Récapitulatif PDF du devis sans l'IBM i (DEV100P2), lot R3 : pied (totaux), valeur ajoutée, coefficients,
// récapitulatif total. Valeurs relevées sur les PDF de l'AS400 04201/1/7 (société 29) et 15417/0/9 (PRINTOR).
public class RecapitulatifDevisR3Tests
{
    // M[0] DEPRA, M[1] DEPRAM, M[2] DEMFG, M[3] DEMFGM, M[6] DEMES, M[7] DEMESM, M[20] DEPR, M[21] DEPRM,
    // M[22] DEPVM, M[23] DEPVMM, M[24] DEPVC, M[25] DEPVCM (prix de vente dans l'unité de vente)
    private static RecapPiedBrut Pied(decimal quantite, string unite, decimal diviseur, params (int Rang, decimal Valeur)[] montants)
    {
        var m = new decimal[28];
        foreach (var (rang, valeur) in montants) m[rang] = valeur;
        return new RecapPiedBrut(quantite, "", unite, diviseur, m, 0, 0, 0, "", 0, 0, false, "", "E", "", "", "A", "E", false,
            "", "", "", []);
    }

    private static readonly RecapPiedBrut Baccarat = Pied(6000, "L'Unité", 1,
        (0, 7051.04m), (1, 1054.92m), (2, 530.49m), (3, 79.87m), (20, 7581.53m), (21, 1134.79m),
        (22, 1.67m), (23, 1.50m), (24, 1.79m), (25, 1.61m));

    private static readonly RecapPiedBrut Dior = Pied(50000, "Le Mille", 1000,
        (0, 48771.41m), (1, 807.99m), (6, 4337.19m), (7, 72.02m), (2, 6176.90m), (3, 104.52m), (20, 59285.50m), (21, 984.53m),
        (22, 1482.14m), (23, 1230.66m), (24, 1577.16m), (25, 1309.57m));

    [Fact]
    public void Pied_methode_A_04201()
    {
        var p = RecapitulatifDevis.Pied(Baccarat, achats: 2840.17m + 550.12m, 0, []);
        Assert.Equal(new[] { "PRA devisé", "Frais généraux" }, p.Lignes.Select(l => l.Libelle));
        Assert.Equal(1.17m, p.Lignes[0].Unitaire);
        Assert.Equal(0.08m, p.Lignes[1].Unitaire);
        Assert.Equal(1.26m, p.PrixRevient.Unitaire);
        Assert.Equal(4191.24m, p.ValeurAjoutee);
        Assert.Equal(55.28m, p.PourcentValeurAjoutee);
        Assert.Equal("6000e", p.Quantite.Replace(" ", "").Replace(" ", ""));

        var mini = p.Prix[0];
        Assert.Equal(10020.00m, mini.Total);
        Assert.Equal(6629.71m, mini.ValeurAjoutee);
        Assert.Equal(66.16m, mini.PourcentValeurAjoutee);
        Assert.Equal("Coef : 1,325", mini.Coefficient);
        var conseille = p.Prix[1];
        Assert.Equal(10740.00m, conseille.Total);
        Assert.Equal(68.43m, conseille.PourcentValeurAjoutee);
        Assert.Equal("Coef : 1,420", conseille.Coefficient);
        Assert.Null(p.Coefficient);                       // coefficient du PV remis : méthode B seulement
    }

    [Fact]
    public void Pied_au_mille_15417_avec_autres_majorations()
    {
        var achats = 33369.50m + 7645.40m + 540.00m + 246.10m;   // papier, matières, sous-traitance, transport
        var p = RecapitulatifDevis.Pied(Dior, achats, 0, []);
        Assert.Equal(new[] { "PRA devisé", "Autres majorations", "Frais généraux" }, p.Lignes.Select(l => l.Libelle));
        Assert.Equal(975.42m, p.Lignes[0].Unitaire);
        Assert.Equal(86.74m, p.Lignes[1].Unitaire);
        Assert.Equal(123.53m, p.Lignes[2].Unitaire);
        Assert.Equal(1185.71m, p.PrixRevient.Unitaire);
        Assert.Equal(17484.50m, p.ValeurAjoutee);
        Assert.Equal(29.49m, p.PourcentValeurAjoutee);
        Assert.Equal(74107.00m, p.Prix[0].Total);
        Assert.Equal(32306.00m, p.Prix[0].ValeurAjoutee);
        Assert.Equal(43.59m, p.Prix[0].PourcentValeurAjoutee);
        Assert.Equal("Coef : 1,250", p.Prix[0].Coefficient);
        Assert.Equal(78858.00m, p.Prix[1].Total);
        Assert.Equal(46.99m, p.Prix[1].PourcentValeurAjoutee);
    }

    [Theory]
    [InlineData("7051.04", "1", "6000", "1.17")]
    [InlineData("48771.41", "1000", "50000", "975.42")]
    [InlineData("1500", "999999999", "5000", "1500")]     // le tout : pas de conversion
    public void Conversion_vers_l_unite_de_vente(string montant, string diviseur, string quantite, string attendu) =>
        Assert.Equal(D(attendu), RecapitulatifDevis.VersUnite(D(montant), D(diviseur), D(quantite)));

    [Fact]
    public void Methode_B_coefficient_et_PRA_total()
    {
        var b = Pied(1000, "L'Unité", 1, (0, 1000m), (12, 20m), (20, 1200m), (22, 1.50m), (24, 1.80m), (26, 2.00m))
            with { Methode = "B" };
        var p = RecapitulatifDevis.Pied(b, 0, 0, []);
        Assert.True(p.MethodeB);
        Assert.Equal("Sous-total PRA devisé", p.Lignes[0].Libelle);
        var praTotal = Assert.Single(p.Lignes, l => l.Libelle == "PRA total");
        Assert.Equal(1020m, praTotal.Total);               // PRA + frais financiers
        Assert.Equal(1.960m, p.Coefficient);               // PV remis 2 000 / PRA total 1 020
    }

    [Fact]
    public void Recapitulatif_total_par_code_et_divers()
    {
        var r = RecapitulatifDevis.RecapTotal([("1", "PAPIER"), ("2", "IMPRESSION")],
        [
            ('O', "2", 100m, 0m),
            ('O', "2", 50m, 5m),
            ('M', "", 30m, 3m),
            ('S', "9", 999m, 0m),     // code absent de la table ST : ignoré, comme DEV100P2
        ]);
        Assert.Equal(new[] { "IMPRESSION", "DIVERS MATIERES", "Total" }, r.Select(l => l.Libelle));
        Assert.Equal(100m, r[0].Fixes);
        Assert.Equal(50m, r[0].Variables);
        Assert.Equal(180m, r[2].Total);
        Assert.Equal(8m, r[2].MillePlus);
    }

    // Recette du 27/11 (Dennis, 13239) : PRA devisé mille plus = somme des mille plus affichés (232,45 et non 232,20) ;
    // l'écart passe sur le prix de revient total, les prix de vente ne bougent pas
    [Fact]
    public void Mille_plus_du_PRA_egal_a_la_somme_des_lignes_affichees()
    {
        var brut = Pied(75000, "Le Mille", 1000, (0, 22509.90m), (1, 232.20m), (2, 722.72m), (3, 7.44m), (20, 23232.62m), (21, 239.64m),
            (23, 254.04m));

        var p = RecapitulatifDevis.Pied(RecapitulatifDevis.AvecPraMilleAffiche(brut, 232.45m), achats: 0, 0, []);

        Assert.Equal(232.45m, p.Lignes[0].MillePlus);
        Assert.Equal(7.44m, p.Lignes[1].MillePlus);
        Assert.Equal(239.89m, p.PrixRevient.MillePlus);
        Assert.Equal(254.04m, p.Prix[0].UniteSuivante);
        Assert.Equal(232.20m, brut.PraM);   // le brut lu n'est pas modifié
    }

    private static decimal D(string v) => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
}
