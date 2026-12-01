using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Recette du 01/12 (décision de Julien) : copie liée. Jusqu'à l'enregistrement, une copie d'élément reprend chaque
// modification de son élément d'origine ; ce que la copie a de propre est gardé (sauf si la même chose change sur
// l'origine) ; le lien se rompt si l'un des deux est supprimé, ou à l'annulation. La copie reste un objet distinct (rien de partagé avec l'origine).
public sealed class CopieElementTests
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");

    // Élément avec une rubrique et une ligne (premier élément de la session d'essai), copié
    private static (SessionSaisieDevis S, ElementDevis Origine, ElementDevis Copie) Copie(ModeSaisie mode = ModeSaisie.Creation)
    {
        var s = EcranSaisieDevisTests.Session(Cle, mode);
        var origine = s.Devis.Elements[0];
        var (copie, erreur) = s.CopierElement(origine);
        Assert.Null(erreur);
        return (s, origine, copie!);
    }

    [Fact]
    public void Copie_liee_a_son_origine()
    {
        var (s, o, c) = Copie();
        Assert.Same(o, s.OrigineLiee(c));
        Assert.Null(s.OrigineLiee(o));
    }

    [Theory]
    [InlineData(nameof(ModeSaisie.Creation))]
    [InlineData(nameof(ModeSaisie.Modifier))]
    public void Modifications_de_l_origine_reportees_sur_la_copie(string mode)
    {
        var (s, o, c) = Copie(Enum.Parse<ModeSaisie>(mode));   // ModeSaisie est interne : passé par son nom

        o.CouleursRecto = 5;
        o.Poses = 7;
        o.GacheVariable = 9;
        if (o.formatFini is not null) o.formatFini.Largeur = 123;
        foreach (var rub in o.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) rub.Reponses[0] = 42;
        foreach (var l in Moteur.MoteurDevis.Lignes(o)) l.Nombre = 3;
        s.ElementChange();

        Assert.Same(c, s.Devis.Elements.Single(x => x.Id == c.Id));   // même objet : l'écran le garde
        // La copie a l'état de l'origine (les valeurs peuvent avoir été recalculées : comparées à celles de l'origine)
        Assert.Equal(5, c.CouleursRecto);
        Assert.Equal(o.Poses, c.Poses);
        Assert.Equal(9, c.GacheVariable);
        if (o.formatFini is not null) Assert.Equal(123, c.formatFini!.Largeur);
        Assert.Equal(o.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Select(r => r.Reponses[0]),
            c.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Select(r => r.Reponses[0]));
        Assert.Equal(Moteur.MoteurDevis.Lignes(o).Select(l => l.Nombre), Moteur.MoteurDevis.Lignes(c).Select(l => l.Nombre));
        Assert.Same(o, s.OrigineLiee(c));

        // Rien de partagé : étapes, rubriques et lignes de la copie sont à elle
        Assert.All(c.EtapesProcess, x => Assert.Same(c, x.element));
        Assert.All(Moteur.MoteurDevis.Lignes(c), l => Assert.Same(c, l.Element));
        Assert.Empty(Moteur.MoteurDevis.Lignes(c).Intersect(Moteur.MoteurDevis.Lignes(o)));

        // Écriture de la copie : ses valeurs, reprises de l'origine
        var ecriture = s.Ecriture();
        Assert.Equal(ecriture.Elements.Single(x => x.Element == o.Id).Poses, ecriture.Elements.Single(x => x.Element == c.Id).Poses);
        Assert.Equal(5, ecriture.Elements.Single(x => x.Element == c.Id).CouleursRecto);
        Assert.Equal(Moteur.MoteurDevis.Lignes(c).Select(l => l.Nombre).OrderBy(x => x),
            ecriture.LignesReecrites.Single(x => x.Element == c.Id).Lignes.Select(l => l.Nombre).OrderBy(x => x));
    }

    [Fact]
    public void Ligne_supprimee_sur_l_origine_supprimee_sur_la_copie()
    {
        var (s, o, c) = Copie();
        var ligne = Moteur.MoteurDevis.Lignes(o).First();

        s.SupprimerLigne(o, ligne);

        Assert.Equal(Moteur.MoteurDevis.Lignes(o).Count(), Moteur.MoteurDevis.Lignes(c).Count());
    }

    // Retour de Dennis du 01/12 : copie renommée (TIRAGE B) puis rubriques et lignes changées sur l'origine : reportées
    [Fact]
    public void Copie_renommee_reste_liee_et_reprend_les_lignes_de_l_origine()
    {
        var (s, o, c) = Copie();
        s.SaisirDesignation(c, "TIRAGE B");
        s.ElementChange();

        s.SupprimerLigne(o, Moteur.MoteurDevis.Lignes(o).First());

        Assert.Same(o, s.OrigineLiee(c));
        Assert.Equal("TIRAGE B", c.Designation);
        Assert.Equal(Moteur.MoteurDevis.Lignes(o).Count(), Moteur.MoteurDevis.Lignes(c).Count());
    }

    // Saisie propre à la copie gardée, sauf si la même zone change ensuite sur l'origine
    [Fact]
    public void Saisie_de_la_copie_gardee_tant_que_l_origine_ne_change_pas_la_meme_zone()
    {
        var (s, o, c) = Copie();

        c.Pages = 12;
        s.ElementChange();
        Assert.Same(o, s.OrigineLiee(c));

        o.CouleursRecto = 6;
        s.ElementChange();
        Assert.Equal(12, c.Pages);             // propre à la copie
        Assert.Equal(6, c.CouleursRecto);      // reporté

        o.Pages = 20;
        s.ElementChange();
        Assert.Equal(o.Pages, c.Pages);        // même zone changée sur l'origine : reportée
    }

    [Fact]
    public void Modifications_de_la_copie_jamais_reportees_sur_l_origine()
    {
        var (s, o, c) = Copie();
        var posesOrigine = o.Poses;

        c.Poses = posesOrigine + 6;
        s.ElementChange();

        Assert.Equal(posesOrigine, o.Poses);
    }

    [Fact]
    public void Annulation_lien_retire()
    {
        var (s, _, c) = Copie();
        s.Annuler();
        Assert.Null(s.OrigineLiee(c));
    }
}
