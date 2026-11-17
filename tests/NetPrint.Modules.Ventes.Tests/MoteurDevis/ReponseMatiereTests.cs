using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using Moteur = NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Revue du 17/11 : devis 45387 (façonnage) : type de palette changé dans les réponses, la ligne matière gardait la palette
// enregistrée. Une ligne D60002 ne garde que son code matière, pas la réponse « Rn » de la ligne modèle C50011.
public class ReponseMatiereTests
{
    private static readonly RegleCalcul Palette = new() { Id = "PA", Nom = "Palettes" };
    private static readonly RegleCalcul Caisse = new() { Id = "E2", Nom = "Caisses" };

    private static readonly Matiere Europe = new() { Id = 332, Nom = "PALETTE EUROPE", PrixAchat = 8, Coefficient = 1 };
    private static readonly Matiere Box = new() { Id = 19, Nom = "PALETTES BOX", PrixAchat = 30, Coefficient = 1.2m };

    // Rubrique 40 : réponse 1 = poids, réponse 2 = type de palette ; ligne enregistrée : palette 332 au prix de l'époque (7,50)
    private static (RubriqueChoisie Rubrique, LigneFabricationMatiere Ligne) Enregistree()
    {
        var e = new ElementDevis(new Devis(), 32, "Façonnage");
        var lien = new LienRubriqueMachine();
        lien.LignesDetail.Add(new ModeleLigneRubriqueMatiere { regle = Palette, ReponseMatiere = 2 });
        var rubc = new RubriqueChoisie(new EtapeProcess(e))
        {
            rubrique = new Rubrique { Id = 40, Nom = "PALETTE/KG" },
            lienMachineUtilise = lien,
            Reponses = [500, 332, 0, 0, 0],
        };
        var ligne = new LigneFabricationMatiere(e) { regle = Palette, matiere = Europe, PrixAchat = 7.5m, Coefficient = 1 };
        rubc.LignesFabrication.Add(ligne);
        return (rubc, ligne);
    }

    private static Moteur.MoteurDevis Moteur()
    {
        var r = new ReferentielDevis(11);
        r.Matieres.AddRange([Europe, Box]);
        return new Moteur.MoteurDevis(r);
    }

    [Fact]
    public void Ligne_enregistree_reliee_a_sa_reponse()
    {
        var (rubc, ligne) = Enregistree();

        RubriquesDevis.RetrouverReponsesMatiere(rubc);

        Assert.Equal(2, ligne.ReponseMatiere);
    }

    [Fact]
    public void Reponse_inchangee_garde_le_prix_enregistre()
    {
        var (rubc, ligne) = Enregistree();
        RubriquesDevis.RetrouverReponsesMatiere(rubc);

        Moteur().TraitementReponses(ligne, rubc);

        Assert.Same(Europe, ligne.matiere);
        Assert.Equal(7.5m, ligne.PrixAchat);
    }

    [Fact]
    public void Reponse_changee_change_la_matiere_de_la_ligne()
    {
        var (rubc, ligne) = Enregistree();
        RubriquesDevis.RetrouverReponsesMatiere(rubc);

        rubc.Reponses[1] = 19;
        Moteur().TraitementReponses(ligne, rubc);

        Assert.Same(Box, ligne.matiere);
        Assert.Equal((30m, 1.2m), (ligne.PrixAchat, ligne.Coefficient));
    }

    [Fact]
    public void Ligne_d_une_autre_regle_ou_d_une_autre_matiere_non_reliee()
    {
        var (rubc, ligne) = Enregistree();
        var autre = new LigneFabricationMatiere(ligne.Element) { regle = Caisse, matiere = Europe };
        var saisie = new LigneFabricationMatiere(ligne.Element) { regle = Palette, matiere = Box };   // matière ≠ réponse
        rubc.LignesFabrication.InsertRange(0, [autre, saisie]);

        RubriquesDevis.RetrouverReponsesMatiere(rubc);

        Assert.Equal((0, 0, 2), (autre.ReponseMatiere, saisie.ReponseMatiere, ligne.ReponseMatiere));
    }
}
