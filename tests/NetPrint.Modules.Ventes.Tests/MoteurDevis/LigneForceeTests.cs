using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Ligne forcée (DDMDIF = '*', TNMDIF de DEV100) : ses tableaux ne sont relus que si un critère a changé depuis l'ouverture
public class LigneForceeTests
{
    private static readonly RegleCalcul Regle = new() { Id = "RM", UtilisationTableau = true };

    // Cadence selon la réponse R1 (abscisses 15 / 30) : 30 jusqu'à 15, 25 jusqu'à 30
    private static ReferentielDevis Referentiel()
    {
        var t = new TableauCalcul { regle = Regle, reference = "315301", critereX = "R1", critereY = "R2", TypeResultat = "C",
            modeRechercheX = ">", modeRechercheY = ">" };
        t.abcisses[0] = 15; t.abcisses[1] = 30;
        t.ordonnees[0] = 15;
        t.resultats[0] = 30; t.resultats[1] = 25;
        return new ReferentielDevis(9) { TableauxCalcul = [t] };
    }

    private static (ElementDevis, LigneFabricationOperation, RubriqueChoisie) Ligne(bool forcee)
    {
        var e = new ElementDevis(new Devis(), 1, "Étiquette");
        var etape = new EtapeProcess(e) { Ordre = 10 };
        var rubc = new RubriqueChoisie(etape);
        rubc.Reponses[0] = 1;
        var l = new LigneFabricationOperation(e)
        {
            regle = Regle, Cadence = 20, Forcee = forcee,
            operationMachine = new OperationMachine { section = new Section { Id = "315" }, Operation = 301 },
        };
        return (e, l, rubc);
    }

    [Fact]
    public void Ligne_forcee_garde_sa_cadence_tant_que_les_criteres_ne_changent_pas()
    {
        var moteur = new Moteur.MoteurDevis(Referentiel());
        var (e, l, rubc) = Ligne(forcee: true);

        moteur.TraitementTableaux(e, l, rubc);
        Assert.Equal(20, l.Cadence);
        moteur.TraitementTableaux(e, l, rubc);
        Assert.Equal(20, l.Cadence);

        rubc.Reponses[0] = 20;   // critère changé : le tableau est relu
        moteur.TraitementTableaux(e, l, rubc);
        Assert.Equal(25, l.Cadence);
    }

    [Fact]
    public void Ligne_non_forcee_prend_la_cadence_du_tableau()
    {
        var (e, l, rubc) = Ligne(forcee: false);

        new Moteur.MoteurDevis(Referentiel()).TraitementTableaux(e, l, rubc);

        Assert.Equal(30, l.Cadence);
    }
}
