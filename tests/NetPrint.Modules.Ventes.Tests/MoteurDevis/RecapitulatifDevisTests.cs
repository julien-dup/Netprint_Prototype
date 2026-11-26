using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Récapitulatif PDF du devis sans l'IBM i (DEV100P2), lot R1. Valeurs attendues relevées sur les PDF de l'AS400
// (C:\SAAS\_claude\edition-devis) : devis 04201/1/7 (BACCARAT, éléments 1, 3 et 4) et 15417/0/9 (DIOR, élément 1).
public class RecapitulatifDevisTests
{
    private static PapierDev100P2.Entree Papier(decimal largeur, decimal hauteur, decimal feuillesParTour, int grammage,
        decimal tours, decimal gacheFixe, decimal gacheVariable, string unite, decimal prix, decimal toursMillePlus = 1000) =>
        new(largeur, hauteur, hauteur, feuillesParTour, grammage, tours, gacheFixe, gacheVariable, toursMillePlus, 0,
            "F", 0, "", 1, "CGB", "N", unite, prix, Pouces: false, MajorationPoids: 0, MillePlusParTour: false, PerteBobine: 0);

    [Fact]
    public void Papier_en_tonnes_04201_element_1()
    {
        var p = PapierDev100P2.Calculer(Papier(1000, 1200, 6, 792, 6600, 50, 10, "TO", 1135.00m));
        Assert.Equal(6650, p.FeuillesTirage);     // 6 000 utiles + 600 de gâche variable + 50 de gâche fixe
        Assert.Equal(1108, p.Feuilles);
        Assert.Equal(1053.4m, p.Poids);
        Assert.Equal(1195.56m, p.Valeur);
        Assert.Equal(179.78m, p.ValeurMillePlus);
    }

    [Theory]
    [InlineData(1000, 800, 4, 90, 6690, 1672, "147.2", "682.62", "1142.02", "170.70")]   // élément 3 : 1,673 mille feuilles
    [InlineData(1000, 750, 20, 140, 6740, 337, "27.8", "639.96", "215.66", "31.99")]      // élément 4
    public void Papier_au_mille_de_feuilles_04201(int largeur, int hauteur, int feuillesParTour, int gacheFixe, int toursAttendus,
        int feuillesAttendues, string poids, string prix, string valeur, string millePlus)
    {
        var p = PapierDev100P2.Calculer(Papier(largeur, hauteur, feuillesParTour, 110, 6600, gacheFixe, 10, "LM", D(prix)));
        Assert.Equal(toursAttendus, p.FeuillesTirage);
        Assert.Equal(feuillesAttendues, p.Feuilles);
        Assert.Equal(D(poids), p.Poids);
        Assert.Equal(D(valeur), p.Valeur);
        Assert.Equal(D(millePlus), p.ValeurMillePlus);
    }

    [Fact]
    public void Papier_15417_element_1_gache_variable_20_pour_cent()
    {
        var p = PapierDev100P2.Calculer(Papier(700, 1000, 1, 400, 60000, 960, 20, "TO", 1955.00m));
        Assert.Equal(60960, p.FeuillesTirage);
        Assert.Equal(60960, p.Feuilles);
        Assert.Equal(17068.8m, p.Poids);
        Assert.Equal(33369.50m, p.Valeur);
        Assert.Equal(547.40m, p.ValeurMillePlus);
    }

    [Fact]
    public void Papier_fourni_par_le_client_sans_valeur()
    {
        var p = PapierDev100P2.Calculer(Papier(1000, 1200, 6, 792, 6600, 50, 10, "TO", 1135.00m) with { Provenance = "C" });
        Assert.Equal(1053.4m, p.Poids);
        Assert.Equal(0, p.Valeur);
    }

    [Fact]
    public void Papier_unite_de_conditionnement_entiere()
    {
        // 6 650 tours / 6 = 1 108 feuilles, par paquets de 500 : 3 paquets achetés (1 500 feuilles)
        var p = PapierDev100P2.Calculer(Papier(1000, 1200, 6, 792, 6600, 50, 10, "KG", 1m)
            with { Conditionnement = 500, HorsStock = "N" });
        Assert.Equal(1426.0m, p.Poids);           // 1 053,36 × 3 / 2,216 (KOEFAU 1,353790)
    }

    // Recette du 23/11 (Dennis) : papier pris en stock (provenance « S ») : nombre exact de feuilles, pas d'arrondi au
    // conditionnement (écart volontaire avec DEV100P2, qui ne regardait que DDHSTK)
    [Fact]
    public void Papier_pris_en_stock_au_nombre_exact_de_feuilles()
    {
        var p = PapierDev100P2.Calculer(Papier(1000, 1200, 6, 792, 6600, 50, 10, "KG", 1m)
            with { Conditionnement = 500, HorsStock = "N", Provenance = "S" });
        Assert.Equal(1108, p.Feuilles);
        Assert.Equal(1053.4m, p.Poids);           // pas de KOEFAU
        Assert.Equal(1053.36m, p.Valeur);         // 1 053,36 kg × 1 €
    }

    [Fact]
    public void Mille_plus_d_une_matiere_04201_thermocollants() =>
        Assert.Equal(11.44m, RecapitulatifDevis.MillePlusLigne(68.64m, 3432, 57200));   // DDRSMP 572,00 → DDRSM2 = 5,72 × 100

    // Recette du 26/11 (devis 15458, WS6800 roulage roto) : 0,249 h pour 20 000 ex., mille plus 0,01245 h → DDRSMP 1,245 ; 151,23 €/h
    [Fact]
    public void Mille_plus_d_une_operation_roulage_15458() =>
        Assert.Equal(1.88m, RecapitulatifDevis.MillePlusLigne(37.65m, 0.249m, 1.245m));

    [Fact]
    public void Matieres_regroupees_par_reference()
    {
        var lignes = RecapitulatifDevis.Matieres(
        [
            new RecapMatiereBrut("", "000673", "", 2000, 40.00m, 0, 0.02m, "Thermocollants pour devis"),
            new RecapMatiereBrut("", "000673", "", 1432, 28.64m, 0, 0.02m, "Thermocollants pour devis"),
            new RecapMatiereBrut("", "999999", "Hausse spéciale", 1, 100.00m, 0, 100.00m, ""),
        ]);
        Assert.Equal(2, lignes.Count);
        Assert.Equal("Thermocollants pour devis (000673)", lignes[0].Designation);
        Assert.Equal(3432, lignes[0].Quantite);
        Assert.Equal(68.64m, lignes[0].Cout);
        Assert.Equal("Hausse spéciale (999999)", lignes[1].Designation);
    }

    [Fact]
    public void Texte_libre_de_l_en_tete_coupe_apres_la_derniere_ligne_remplie()
    {
        var blocs = RecapitulatifDevis.Textes(
        [
            new RecapTexteBrut(0, 1, "1 palette = 500 boites", false),
            new RecapTexteBrut(0, 2, "", false),
            new RecapTexteBrut(0, 3, "FRANCO", true),
            new RecapTexteBrut(0, 4, "", false),
            new RecapTexteBrut(2, 1, "Texte de l'élément 2", false),
        ]);
        Assert.Equal(2, blocs.Count);
        Assert.Equal(3, blocs[0].Lignes.Count);
        Assert.True(blocs[0].Lignes[2].Gras);
        Assert.Equal(2, blocs[1].Element);
    }

    private static decimal D(string v) => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
}
