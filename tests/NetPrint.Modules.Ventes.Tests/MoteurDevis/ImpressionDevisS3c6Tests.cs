using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Gâche fixe comme DEV100 (SPMODR / SPDFAB) : changement de couleurs, ajout / retrait de rubriques, hypothèse (*IN26),
// CDET10, lot S3c-6
public class ImpressionDevisS3c6Tests
{
    // Élément sans impression (pas de MULGACFIX) : r1 liée 50 / 4 poses = 12,5 ; r2 non liée 30 × réponse 2 = 60
    private static (ElementDevis e, RubriqueChoisie liee, RubriqueChoisie nonLiee) Element(string fraisFixesMultiplies = "N", int identiques = 1)
    {
        var e = new ElementDevis(new Devis(), 1, "Couverture")
        {
            SansImpression = true, Poses = 4, ElementsIdentiques = identiques, FraisFixesMultiplies = fraisFixesMultiplies, ToursGacheFixe = 999,
        };
        var etape = new EtapeProcess(e) { Ordre = 10 };
        var r1 = new RubriqueChoisie(etape)
        {
            rubrique = new Rubrique { Id = 1 }, LieMachine = true,
            lienMachineUtilise = new LienRubriqueMachine { GacheFixeEtape = 50, ExpressionGacheFixe = "2", LieMachine = true },
        };
        var r2 = new RubriqueChoisie(etape)
        {
            rubrique = new Rubrique { Id = 2 },
            lienMachineUtilise = new LienRubriqueMachine { GacheFixeEtape = 30, ReponseMultiplieLaGacheFixe = "1" },
        };
        r2.Reponses[0] = 2;
        etape.RubriquesChoisies.Add(r1);
        etape.RubriquesChoisies.Add(r2);
        e.EtapesProcess.Add(etape);
        return (e, r1, r2);
    }

    [Fact]
    public void Changement_de_couleurs_sans_changement_de_machine_garde_la_seule_gache_impression()
    {
        // RUM 'U' : gâche des rubriques retirée puis rajoutée après la remise à 0 → bilan nul (sans impression : 0)
        var (e, _, _) = Element();
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 1, rubriques: false);
        Assert.Equal(0, e.ToursGacheFixe);
        // IMPIMP 'R' : rubriques recomptées (12 + 60)
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 1);
        Assert.Equal(72, e.ToursGacheFixe);
    }

    [Fact]
    public void Hypothese_garde_la_gache_sauf_CDET10()
    {
        var (e, _, _) = Element(identiques: 3);
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 3, hypothese: true);
        Assert.Equal(999, e.ToursGacheFixe);
        // Frais fixes non multipliés, 2 → 3 éléments identiques : 999 × 3 / 2 = 1498,5 → 1498
        PapierMachineDevis.ReconstituerGacheFixe(e, 0, 2, hypothese: true);
        Assert.Equal(1498, e.ToursGacheFixe);
    }

    [Fact]
    public void Ajout_de_rubrique_non_liee_ajoute_sa_gache()
    {
        var (e, _, nonLiee) = Element();
        e.ToursGacheFixe = 100;
        Assert.Equal(160, RubriquesDevis.GacheApresChoix(e, [], [nonLiee], liee: false, gacheImpression: 500));
    }

    [Fact]
    public void Retrait_de_rubrique_non_liee_ne_retire_rien()
    {
        var (e, _, _) = Element();
        e.ToursGacheFixe = 100;
        Assert.Equal(100, RubriquesDevis.GacheApresChoix(e, [60m], [], liee: false, gacheImpression: 500));
    }

    [Fact]
    public void Retrait_de_rubrique_liee_reconstitue_la_gache()
    {
        // Remise à 0, − retirée (40), + liée gardée (−40 + 12,5 = −27,5 → −27, troncature vers 0 comme E4NTRG),
        // + impression (100) = 73 ; la non liée gardée n'est pas recomptée
        var (e, _, _) = Element();
        e.ToursGacheFixe = 100;
        Assert.Equal(73, RubriquesDevis.GacheApresChoix(e, [40m], [], liee: true, gacheImpression: 100));
    }

    [Fact]
    public void Ajout_de_rubrique_liee_reconstitue_la_gache()
    {
        // La liée (r1) est l'ajoutée : comptée une seule fois ; + non liée ajoutée dans le même choix
        var (e, liee, nonLiee) = Element();
        Assert.Equal(12 + 60 + 7, RubriquesDevis.GacheApresChoix(e, [], [liee, nonLiee], liee: true, gacheImpression: 7));
    }
}
