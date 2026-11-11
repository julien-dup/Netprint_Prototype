using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Matière supprimée (C000F.GTAG = '*') encore utilisée par des lignes de devis (société 9, matière 000002) : gardée pour
// le calcul de ces lignes, sans arrondi à l'unité, mais refusée à la saisie (code de matière d'une réponse, recherche)
public class MatieresSupprimeesTests
{
    private static ReferentielDevis Referentiel() => new(9)
    {
        Matieres =
        [
            new Matiere { Id = 2, Nom = "ENCRE SERIGRAPHIE", CodeRecherche = "EN", Supprimee = true, ArrondiUnite = true },
            new Matiere { Id = 7, Nom = "ENCRE OFFSET", CodeRecherche = "EN", ArrondiUnite = true },
        ],
    };

    [Fact]
    public void Matiere_supprimee_trouvee_seulement_pour_les_lignes_enregistrees()
    {
        var r = Referentiel();

        Assert.True(r.GetMatiereDesLignes("000002")?.Supprimee);
        Assert.Empty(r.Anomalies);
        Assert.Null(r.GetMatiere(2));          // réponses, rubriques : comme avant, matière non trouvée
        Assert.Equal(7, r.GetMatiereDesLignes("000007")?.Id);
    }

    // Une matière recréée sous le même n° : la fiche active l'emporte sur l'ancienne, supprimée
    [Fact]
    public void Matiere_active_preferee_a_une_supprimee_du_meme_numero()
    {
        var r = Referentiel();
        r.Matieres.Add(new Matiere { Id = 2, Nom = "ENCRE SERIGRAPHIE V2", CodeRecherche = "EN" });

        Assert.Equal("ENCRE SERIGRAPHIE V2", r.GetMatiereDesLignes("000002")?.Nom);
        Assert.Equal("ENCRE SERIGRAPHIE V2", r.MatiereSaisissable(2)?.Nom);
        Assert.Empty(r.Anomalies);
    }

    [Fact]
    public void Matiere_supprimee_refusee_a_la_saisie()
    {
        var r = Referentiel();

        Assert.Null(r.MatiereSaisissable(2));
        Assert.Equal(7, r.MatiereSaisissable(7)?.Id);
        Assert.Equal([7], r.GetMatieresByCodeRecherche("EN").Select(m => m.Id));
    }

    [Fact]
    public void Code_de_matiere_supprimee_refuse_dans_une_reponse()
    {
        var r = Referentiel();
        var question = new QuestionDefinition { Libelle = "Encre", codeRecherche = "EN", BorneMaxi = 999999 };

        Assert.Equal("Encre : code de matière 2 inexistant (783)", RubriquesDevis.ControlerReponse(question, 2, r.MatiereSaisissable));
        Assert.Null(RubriquesDevis.ControlerReponse(question, 7, r.MatiereSaisissable));
    }
}
