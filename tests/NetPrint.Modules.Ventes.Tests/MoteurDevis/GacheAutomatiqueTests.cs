using NetPrint.Modules.Ventes.Moteur;
using Moteur = NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Gâche automatique (SPGAcetape de DEV100, type de produit TPGACA = 'O') : taux progressif des rubriques qui ont une
// séquence de gâche et des lignes, de la plus grande séquence à la plus petite ; la gâche variable de l'élément est le
// taux progressif moins 100 (e4gacv).
public class GacheAutomatiqueTests
{
    private static ElementDevis Element(int poses, params LienRubriqueMachine[] liens)
    {
        var e = new ElementDevis { Id = 1, Poses = poses, formatTirage = new FormatBase(450, 640) };
        var etape = new EtapeProcess(e) { Ordre = 1 };
        foreach (var lien in liens)
        {
            var r = new RubriqueChoisie(etape) { rubrique = new Rubrique(), lienMachineUtilise = lien };
            r.LignesFabrication.Add(new LigneFabricationOperation(e));
            etape.RubriquesChoisies.Add(r);
        }
        e.EtapesProcess.Add(etape);
        return e;
    }

    private static int sequence;

    private static LienRubriqueMachine Lien(decimal taux, int fixe, string expression = "", int? seq = null, string reponse = "") =>
        new()
        {
            GacheVariableEtape = taux, GacheFixeEtape = fixe, ExpressionGacheFixe = expression, ReponseMultiplieLaGacheFixe = reponse,
            SequenceGache = seq ?? Interlocked.Increment(ref sequence),
        };

    private static void Calculer(ElementDevis e) => new Moteur.MoteurDevis(new ReferentielDevis(8)).GacheAutomatique(e);

    [Fact]
    public void La_gache_variable_est_le_taux_progressif_moins_100()
    {
        var e = Element(1, Lien(5, 50), Lien(10, 30));

        Calculer(e);

        // 100 × 1,10 × 1,05 = 115,5 → 15,5 arrondi à 16 (sub(h) de DEV100)
        Assert.Equal(16, e.GacheVariable);
        Assert.Equal(80, e.ToursGacheFixe);
    }

    [Fact]
    public void Chaque_rubrique_recoit_la_gache_des_rubriques_suivantes()
    {
        var e = Element(1, Lien(5, 50), Lien(10, 30));

        Calculer(e);

        var rubriques = e.EtapesProcess[0].RubriquesChoisies;
        Assert.Equal(30, rubriques[0].GacheFixe);
        Assert.Equal(115.5m, rubriques[0].TauxGacheVariable);
        Assert.Equal(0, rubriques[1].GacheFixe);
        Assert.Equal(110m, rubriques[1].TauxGacheVariable);
    }

    [Fact]
    public void Sans_gache_la_gache_variable_est_nulle()
    {
        var e = Element(1, Lien(0, 0));

        Calculer(e);

        Assert.Equal(0, e.GacheVariable);
        Assert.Equal(0, e.ToursGacheFixe);
    }

    [Fact]
    public void Gache_fixe_par_pose_et_au_mille()
    {
        var parPose = Element(4, Lien(0, 50, "2"));
        var auMille = Element(1, Lien(0, 64, "3"));

        Calculer(parPose);
        Calculer(auMille);

        Assert.Equal(12, parPose.ToursGacheFixe);    // 50 / 4 = 12,5 tronqué
        Assert.Equal(100, auMille.ToursGacheFixe);   // 64 × 1000 / 640
    }

    [Fact]
    public void Une_rubrique_sans_sequence_de_gache_ou_sans_ligne_est_ignoree()
    {
        var e = Element(1, Lien(5, 50), Lien(10, 30, seq: 0), Lien(20, 40));
        e.EtapesProcess[0].RubriquesChoisies[2].LignesFabrication.Clear();

        Calculer(e);

        Assert.Equal(5, e.GacheVariable);
        Assert.Equal(50, e.ToursGacheFixe);
    }

    [Fact]
    public void L_ordre_est_celui_des_sequences_de_gache()
    {
        // La rubrique de séquence 2 est traitée la première : la rubrique de séquence 1 reçoit sa gâche fixe
        var e = Element(1, Lien(0, 50, seq: 2), Lien(0, 30, seq: 1));

        Calculer(e);

        var rubriques = e.EtapesProcess[0].RubriquesChoisies;
        Assert.Equal(0, rubriques[0].GacheFixe);
        Assert.Equal(50, rubriques[1].GacheFixe);
    }

    [Fact]
    public void Le_coefficient_de_la_reponse_garde_ses_decimales()
    {
        var e = Element(1, Lien(0, 100, reponse: "1"));
        e.EtapesProcess[0].RubriquesChoisies[0].Reponses[0] = 2.5m;

        Calculer(e);

        Assert.Equal(250, e.ToursGacheFixe);
    }
}
