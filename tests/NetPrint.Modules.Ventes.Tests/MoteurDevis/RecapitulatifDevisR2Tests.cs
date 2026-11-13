using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Récapitulatif PDF du devis sans l'IBM i (DEV100P2), lot R2 : ateliers, sous-traitance, livraison.
// Valeurs relevées sur les PDF de l'AS400 04201/1/7 (société 29) et 15417/0/9.
public class RecapitulatifDevisR2Tests
{
    private static RecapOperationBrut Op(int element, string reference, decimal resultat, decimal valeur, decimal rsmp = 0,
        decimal baseOp = 1, decimal nombre = 0, decimal temps = 0, decimal cadence = 0, decimal diviseur = 0,
        string atelier = "1", string section = "MAS1", string operation = "Coupe", string regle = "01") =>
        new(atelier, element, 1, reference, regle, nombre, temps, cadence, 0, diviseur, "", 0, 36.00m, baseOp, resultat, rsmp,
            valeur, section, operation, TempsAffiche: true, CadenceAffichee: true, DiviseurAffiche: true, "PREPA",
            element == 1 ? "CARTON FOND" : "CARTON COUVERCLE");

    [Fact]
    public void Ligne_d_operation_par_element_04201_coupe()
    {
        // MAS1 Coupe : base 33 250 (6 650 × 5), « temps » = nombre 5, cadence 240, diviseur 115, 1h20, 43,34, mille + 7,22
        var at = Assert.Single(RecapitulatifDevis.Ateliers(
            [Op(1, "010001", 1.20m, 43.34m, rsmp: 20, baseOp: 6650, nombre: 5, cadence: 240, diviseur: 115)], parElement: true));
        var l = Assert.Single(Assert.Single(at.Groupes).Lignes);
        Assert.Equal(33250m, l.Base);
        Assert.Equal("5", l.Temps);
        Assert.Equal(240, l.Cadence);
        Assert.Equal(115, l.Diviseur);
        Assert.Equal(36.00m, l.Taux);
        Assert.Equal("1h20", RecapitulatifDevis.Heures(l.Heures));
        Assert.Equal(7.22m, l.CoutMillePlus);
    }

    [Fact]
    public void Base_sans_les_zones_affichees_par_la_regle()
    {
        var o = Op(1, "010001", 1, 1, baseOp: 6600, nombre: 2, temps: 0.5m, cadence: 1000, diviseur: 4) with
        {
            TempsAffiche = false, CadenceAffichee = false, DiviseurAffiche = false,
        };
        Assert.Equal(1.650m, RecapitulatifDevis.BaseOperation(o));   // 6 600 × 2 × 0,5 / 1 000 / 4
    }

    [Fact]
    public void Par_element_un_groupe_par_element_et_total_si_plusieurs_lignes()
    {
        var at = Assert.Single(RecapitulatifDevis.Ateliers(
        [
            Op(1, "010001", 0.01m, 0.36m, section: "FEUILL", operation: "gache fixe EMECCI"),
            Op(1, "020002", 0.25m, 9.00m, operation: "réglage"),
            Op(2, "010001", 0.01m, 0.36m, section: "FEUILL"),
        ], parElement: true));
        Assert.Equal(2, at.Groupes.Count);
        Assert.Equal("01  CARTON FOND", at.Groupes[0].Titre);
        Assert.Equal(9.36m, at.Groupes[0].Total!.Cout);
        Assert.Null(at.Groupes[1].Total);
        Assert.Equal(9.72m, at.Cout);
        Assert.Equal(0.27m, at.Heures);
    }

    [Fact]
    public void Par_section_lignes_identiques_cumulees_et_total_fixe_variable()
    {
        var at = Assert.Single(RecapitulatifDevis.Ateliers(
        [
            Op(1, "010001", 0.25m, 9.00m),
            Op(2, "010001", 0.25m, 9.00m),
            Op(1, "010002", 1.20m, 43.34m, rsmp: 20),
            Op(1, "020001", 1.00m, 36.00m),
        ], parElement: false));
        Assert.Equal(2, at.Groupes.Count);                 // sections 010 et 020
        var s010 = at.Groupes[0];
        Assert.Equal(2, s010.Lignes.Count);                // 010001 cumulée sur les deux éléments
        Assert.Equal(18.00m, s010.Lignes[0].Cout);
        Assert.Equal("Total sec. 010", s010.Total!.Libelle);
        Assert.Equal(18.00m, s010.Total.Fixes);
        Assert.Equal(43.34m, s010.Total.Variables);
        Assert.Null(at.Groupes[1].Total);                  // une seule ligne : pas de total de section
    }

    [Theory]
    [InlineData("45.62", "45h62")]
    [InlineData("0.01", "0h01")]
    [InlineData("16.21", "16h21")]
    public void Heures_au_format_du_RPG(string heures, string attendu) =>
        Assert.Equal(attendu, RecapitulatifDevis.Heures(decimal.Parse(heures, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Sous_traitance_15417_dorure()
    {
        var l = Assert.Single(RecapitulatifDevis.SousTraitances(
            [new RecapSousTraitanceBrut("", "001DOR", "SOUS TRAITANCE DORURE", 1, 540.00m, 2, 0, 540.00m, 50000, "X RITE")]));
        Assert.Equal("X RITE SOUS TRAITANCE DORURE", l.Designation);
        Assert.Equal(540.00m, l.Cout);
        Assert.Equal(10.80m, l.CoutMillePlus);
        Assert.Equal(50000, l.QuantiteProportionnelle);
    }

    [Fact]
    public void Livraison_15417_franco_par_livraison()
    {
        var liv = RecapitulatifDevis.Livraison(new RecapConditionsLivraisonBrut("A", "1", "F", 0, 1, 1, "45"),
            [new RecapLivraisonBrut("PRINTOR", "45804", "SAINT JEAN DE BRAYE", "45", 0, 0, 16800, 246.10m, 0, "")]);
        Assert.NotNull(liv);
        Assert.Equal(246.10m, liv.Transport);
        Assert.Contains("(45)", liv.Texte);
        Assert.Contains("Facturé par livraison", liv.Texte);
        Assert.Contains("Port Franco", liv.Texte);
        Assert.Contains("16 800 kg", liv.Texte.Replace(' ', ' ').Replace(' ', ' '));
    }

    [Fact]
    public void Pas_de_livraison_sans_clause_A() =>
        Assert.Null(RecapitulatifDevis.Livraison(new RecapConditionsLivraisonBrut("", "1", "F", 0, 1, 1, ""), []));
}
