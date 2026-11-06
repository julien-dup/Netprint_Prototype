using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Nombre de passages (CALPAS), rubrique d'impression « > », gâche fixe reconstituée (SPDFAB), lot S3c-5
public class ImpressionDevisS3c5Tests
{
    private static MachineImpression Machine(TypeMachineImpression type, int groupes, bool retiration, bool plusieursPassages = true) => new()
    {
        Id = "M1",
        Type = type,
        NombreDeGroupes = groupes,
        RectoVersoEnUnPassage = retiration,
        PlusieursPassages = plusieursPassages,
    };

    private static ElementDevis Element(int recto, int verso, int basculee = 0) =>
        new(new Devis(), 1, "Intérieur") { CouleursRecto = recto, CouleursVerso = verso, CouleursBascule = basculee };

    [Fact]
    public void Calpas_feuille_sans_retiration()
    {
        var m = Machine(TypeMachineImpression.plat, 4, retiration: false);
        Assert.Equal(2, ImpressionDevis.Calpas(Element(4, 4), m));       // 1 + 1
        Assert.Equal(3, ImpressionDevis.Calpas(Element(5, 1), m));       // 2 + 1
        Assert.Equal(4, ImpressionDevis.Calpas(Element(5, 2, 1), m));    // basculée : plafond(5 / 4) × 2
        Assert.Equal(0, ImpressionDevis.Calpas(Element(0, 0), m));       // nombre du modèle gardé
    }

    [Fact]
    public void Calpas_feuille_avec_retiration()
    {
        var m = Machine(TypeMachineImpression.plat, 4, retiration: true);
        Assert.Equal(1, ImpressionDevis.Calpas(Element(2, 2), m));
        // 4 / 2 : demi-passages 8 / 4 = 2 et 4 / 4 = 1 → 3 / 2 arrondi au-dessus = 2
        Assert.Equal(2, ImpressionDevis.Calpas(Element(4, 2), m));
        // 5 / 0 : 10 / 4 = 2 reste 2 → 3 ; 0 : quotient nul → 1 ; 4 / 2 = 2
        Assert.Equal(2, ImpressionDevis.Calpas(Element(5, 0), m));
    }

    [Fact]
    public void Calpas_continu()
    {
        Assert.Equal(1, ImpressionDevis.Calpas(Element(6, 4), Machine(TypeMachineImpression.rotoFixe, 4, false, plusieursPassages: false)));
        Assert.Equal(3, ImpressionDevis.Calpas(Element(6, 4), Machine(TypeMachineImpression.rotoFixe, 4, retiration: false)));   // 2 + 1
        Assert.Equal(3, ImpressionDevis.Calpas(Element(6, 4), Machine(TypeMachineImpression.rotoFixe, 4, retiration: true)));    // 10 / 4
        Assert.Equal(1, ImpressionDevis.Calpas(Element(0, 0), Machine(TypeMachineImpression.rotoFixe, 4, false)));
    }

    [Fact]
    public void Calpas_roto_developpement_variable()
    {
        var m = Machine(TypeMachineImpression.rotoVariable, 4, retiration: true);
        m.DeveloppementsAuto = [508, 610, 0, 0, 0, 0, 0, 0];
        m.GroupesMaxiDeveloppement = [8, 6, 0, 0, 0, 0, 0, 0];
        var e = Element(4, 4);
        e.formatTirage = new FormatBase(500, 610, FormatBase.UNITEMM);
        Assert.Equal(2, ImpressionDevis.Calpas(e, m));                    // 8 / 6 groupes
        e.formatTirage = new FormatBase(500, 508, FormatBase.UNITEMM);
        Assert.Equal(1, ImpressionDevis.Calpas(e, m));                    // 8 / 8 groupes
    }

    [Fact]
    public void Rubrique_impression_plusieurs_passages()
    {
        var m = Machine(TypeMachineImpression.plat, 4, retiration: false);
        var r = new ReferentielDevis(1);
        var exacte = new RubriqueImpression { machine = m, CouleursRecto = 4, CouleursVerso = 0 };
        var multi = new RubriqueImpression { machine = m, MultiPassage = true };
        var generale = new RubriqueImpression { machine = m, CasGeneral = true };
        r.RubriquesImpression = [exacte, multi, generale];
        Assert.Same(exacte, ImpressionDevis.RubriqueImpression(r, Element(4, 0), m));
        Assert.Same(multi, ImpressionDevis.RubriqueImpression(r, Element(4, 4), m));      // 2 passages
        Assert.Same(generale, ImpressionDevis.RubriqueImpression(r, Element(2, 0), m));   // 1 passage
    }

    private static ElementDevis ElementAvecRubriques(string fraisFixesMultiplies, int identiques)
    {
        var e = new ElementDevis(new Devis(), 1, "Couverture")
        {
            SansImpression = true, Poses = 4, ElementsIdentiques = identiques, FraisFixesMultiplies = fraisFixesMultiplies, ToursGacheFixe = 999,
        };
        var etape = new EtapeProcess(e) { Ordre = 10 };
        var r1 = new RubriqueChoisie(etape) { lienMachineUtilise = new LienRubriqueMachine { GacheFixeEtape = 50, ExpressionGacheFixe = "2" } };
        var r2 = new RubriqueChoisie(etape) { lienMachineUtilise = new LienRubriqueMachine { GacheFixeEtape = 30, ReponseMultiplieLaGacheFixe = "1" } };
        r2.Reponses[0] = 2;
        etape.RubriquesChoisies.Add(r1);
        etape.RubriquesChoisies.Add(r2);
        e.EtapesProcess.Add(etape);
        return e;
    }

    [Fact]
    public void Gache_fixe_reconstituee()
    {
        // 50 / 4 poses = 12,5 → 12 ; 30 × réponse 2 = 60 ; saisie précédente (999) remplacée
        var e = ElementAvecRubriques("N", 1);
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 1);
        Assert.Equal(72, e.ToursGacheFixe);
    }

    [Fact]
    public void Gache_fixe_et_elements_identiques()
    {
        // Frais fixes non multipliés : 72 × 3 / 2 = 108 (CDET10 de DEV100)
        var e = ElementAvecRubriques("N", 3);
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 2);
        Assert.Equal(108, e.ToursGacheFixe);
        // Frais fixes multipliés : gâche de la rubrique sans réponse × 3 (50 × 3 / 4 = 37,5 → 37) + 60
        e = ElementAvecRubriques("O", 3);
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 2);
        Assert.Equal(97, e.ToursGacheFixe);
    }
}
