using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Cadence (CALCAD, réductions de SPDFAB) et contrôle des formats de la machine (SPMACH), lot S3c-4
public class ImpressionDevisS3c4Tests
{
    private static MachineImpression Machine(TypeMachineImpression type = TypeMachineImpression.plat) => new()
    {
        Id = "M1",
        Type = type,
        FormatMiniSupport = new FormatBase(300, 200, FormatBase.UNITEMM),
        FormatMaxiSupport = new FormatBase(700, 500, FormatBase.UNITEMM),
        FormatMaxiImpression = new FormatBase(680, 480, FormatBase.UNITEMM),
        grammages = [50, 100, 150, 200, 250, 300],
        quantites = [500, 1000, 5000, 10000, 50000, 100000],
        abattements = [100, 95, 90, 85, 80, 98, 93, 88, 83, 78, 96, 91, 86, 81, 76, 94, 89, 84, 79, 74, 92, 87, 82, 77, 72],
    };

    private static ElementDevis Element(decimal largeur, decimal hauteur, int verso = 0) =>
        new(new Devis(), 1, "Intérieur") { formatTirage = new FormatBase(largeur, hauteur, FormatBase.UNITEMM), CouleursVerso = verso };

    [Fact]
    public void Calcad_poste_grammage_et_tours()
    {
        // 120 g : colonne 2 ; 3 000 tours : ligne 2 → poste 7 (93 %)
        Assert.Equal(9300m, ImpressionDevis.Calcad(Machine(), 120, 3000, 10000));
    }

    [Fact]
    public void Calcad_hors_tableau_sans_abattement()
    {
        Assert.Equal(0m, ImpressionDevis.Calcad(Machine(), 40, 3000, 10000));
        Assert.Equal(0m, ImpressionDevis.Calcad(Machine(), 120, 200000, 10000));
    }

    [Fact]
    public void Calcad_grammage_maxi_comme_DEV100()
    {
        // Boucle DO sans sortie : indice 7 (poste 7 pour la première ligne de tours), tel quel
        Assert.Equal(9300m, ImpressionDevis.Calcad(Machine(), 300, 600, 10000));
    }

    [Fact]
    public void Reductions_P_R_S_L()
    {
        var e = new ElementDevis(new Devis(), 1, "Couverture");
        var etape = new EtapeProcess(e) { Ordre = 10 };
        etape.RubriquesChoisies.Add(new RubriqueChoisie(etape) { ReductionCadence = 10, typeReductionCadence = "R" });
        etape.RubriquesChoisies.Add(new RubriqueChoisie(etape) { ReductionCadence = 200, typeReductionCadence = "P" });
        etape.RubriquesChoisies.Add(new RubriqueChoisie(etape) { ReductionCadence = 20, typeReductionCadence = "S" });
        e.EtapesProcess.Add(etape);
        var l = new LigneFabricationOperation(e) { operationMachine = new OperationMachine { CadenceStandard = 10000 } };
        var red = ImpressionDevis.ReductionsDe(e);
        Assert.Equal(90m, red.PourcentCumul);
        Assert.Equal(-200m, red.Perte);
        // 9 000 − 200 = 8 800 ; limite 20 % : 8 000 → la plus petite
        Assert.Equal(8000m, ImpressionDevis.CadenceRoulage(e, l, QuantitesElement.Vide, red));
        etape.RubriquesChoisies.Add(new RubriqueChoisie(etape) { ReductionCadence = 7000, typeReductionCadence = "L" });
        Assert.Equal(7000m, ImpressionDevis.CadenceRoulage(e, l, QuantitesElement.Vide, ImpressionDevis.ReductionsDe(e)));
    }

    [Fact]
    public void Formats_machine_feuille()
    {
        var m = Machine();
        Assert.Null(ImpressionDevis.ControlerFormats(Element(650, 450), m));
        Assert.Null(ImpressionDevis.ControlerFormats(Element(450, 650), m));     // tourné
        Assert.Contains("(421)", ImpressionDevis.ControlerFormats(Element(800, 450), m));
        Assert.Contains("mini", ImpressionDevis.ControlerFormats(Element(150, 150), m));
        Assert.Null(ImpressionDevis.ControlerFormats(Element(0, 0), m));         // format maxi d'impression
        m.FormatMiniSupport = new FormatBase(0, 0, FormatBase.UNITEMM);
        Assert.Contains("(420)", ImpressionDevis.ControlerFormats(Element(650, 450), m));
    }

    // Alignement du 01/12 : même contrôle SPMACH sur des zones simples, pour les éléments d'un dossier (DOS520) ; format de
    // tirage, sinon format du papier
    [Fact]
    public void Formats_machine_sur_zones_d_un_element_de_dossier()
    {
        var m = Machine();
        Assert.Null(ImpressionDevis.ControlerFormats(m, 650, 450, 0, 0, "M", "1", 0));
        Assert.Contains("(421)", ImpressionDevis.ControlerFormats(m, 800, 450, 0, 0, "M", "1", 0));
        Assert.Contains("mini", ImpressionDevis.ControlerFormats(m, 0, 0, 150, 150, "M", "1", 0));
        Assert.Null(ImpressionDevis.ControlerFormats(null, 9999, 9999, 0, 0, "M", "1", 4));   // sans impression
        m.PlusieursPassages = false;
        m.RectoVersoEnUnPassage = false;
        Assert.Contains("(44)", ImpressionDevis.ControlerFormats(m, 650, 450, 0, 0, "M", "1", 4));
    }

    [Fact]
    public void Verso_sur_machine_un_passage()
    {
        var m = Machine();
        m.PlusieursPassages = false;
        m.RectoVersoEnUnPassage = false;
        Assert.Contains("(44)", ImpressionDevis.ControlerFormats(Element(650, 450, verso: 4), m));
        m.RectoVersoEnUnPassage = true;
        Assert.Null(ImpressionDevis.ControlerFormats(Element(650, 450, verso: 4), m));
    }

    [Fact]
    public void Roto_fixe_developpement()
    {
        var m = Machine(TypeMachineImpression.rotoFixe);
        m.Developpement = 600;
        Assert.Null(ImpressionDevis.ControlerFormats(Element(500, 600), m));
        Assert.Contains("(41)", ImpressionDevis.ControlerFormats(Element(500, 610), m));
        Assert.Contains("(421)", ImpressionDevis.ControlerFormats(Element(750, 600), m));
    }

    [Fact]
    public void Couleurs_comparees()
    {
        var e = Element(650, 450);
        var avant = ImpressionDevis.Couleurs(e);
        Assert.False(ImpressionDevis.CouleursDifferentes(avant, ImpressionDevis.Couleurs(e)));
        e.CouleursRecto = 4;
        Assert.True(ImpressionDevis.CouleursDifferentes(avant, ImpressionDevis.Couleurs(e)));
    }
}
