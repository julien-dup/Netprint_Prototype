using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Liste donnée à <Virtualize> par les écrans de liste : gardée tant que ni le résultat ni le tri ne changent
public class ListeAfficheeTests
{
    private static IReadOnlyList<int> Resultat(params int[] valeurs) => Array.AsReadOnly(valeurs);

    [Fact]
    public void Sans_tri_le_resultat_est_affiche_tel_quel()
    {
        var resultat = new List<int> { 3, 1, 2 };

        Assert.Same(resultat, new ListeAffichee().Pour(resultat));
    }

    [Fact]
    public void Le_tri_n_est_refait_ni_a_chaque_rendu_ni_a_chaque_selection()
    {
        var affichage = new ListeAffichee();
        var resultat = Resultat(3, 1, 2);
        var tris = 0;
        IEnumerable<int> Trier(IReadOnlyList<int> l) { tris++; return l.Order(); }

        var premiere = affichage.Pour(resultat, ("valeur", false), Trier);
        var deuxieme = affichage.Pour(resultat, ("valeur", false), Trier);

        Assert.Equal([1, 2, 3], premiere);
        Assert.Same(premiere, deuxieme);
        Assert.Equal(1, tris);
    }

    [Fact]
    public void Un_autre_tri_refait_la_liste()
    {
        var affichage = new ListeAffichee();
        var resultat = Resultat(3, 1, 2);

        affichage.Pour(resultat, ("valeur", false), l => l.Order());
        var descendant = affichage.Pour(resultat, ("valeur", true), l => l.OrderDescending());

        Assert.Equal([3, 2, 1], descendant);
    }

    [Fact]
    public void Une_nouvelle_recherche_refait_la_liste()
    {
        var affichage = new ListeAffichee();

        affichage.Pour(Resultat(3, 1, 2), "valeur", l => l.Order());
        var suivante = affichage.Pour(Resultat(9, 8), "valeur", l => l.Order());

        Assert.Equal([8, 9], suivante);
    }

    [Fact]
    public void Sans_resultat_la_liste_est_vide()
    {
        Assert.Empty(new ListeAffichee().Pour<int>(null));
    }
}
