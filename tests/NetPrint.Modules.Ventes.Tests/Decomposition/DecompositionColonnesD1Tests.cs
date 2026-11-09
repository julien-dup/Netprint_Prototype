using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Decomposition;

// Lot D1 : chapitres A à O saisissables sans légende (la légende ne sert qu'à nommer)
public class DecompositionColonnesD1Tests
{
    private static readonly CibleVentilation Cible = new(TableVentilation.Transport, 0, new[] { 0 });

    private static VentilationLigne Ligne(int id, params (int Chapitre, int Valeur, int Pourcent)[] cases)
    {
        var v = new int[LimitesDecomposition.Chapitres];
        var p = new int[LimitesDecomposition.Chapitres];
        foreach (var (c, val, pc) in cases) { v[c] = val; p[c] = pc; }
        return new VentilationLigne(id, Cible, v, p);
    }

    [Fact]
    public void Sans_legende_une_valeur_dans_un_chapitre_quelconque_est_acceptee()
    {
        var erreur = DecompositionDevisService.ControlerVentilation(new List<ChapitreLegende>(), new[] { Ligne(1, (4, 7, 0)) });
        Assert.Null(erreur);
    }

    [Fact]
    public void Valeur_non_nommee_dans_la_legende_est_acceptee()
    {
        var legende = new List<ChapitreLegende> { new("Atelier", new[] { "Impression" }) };
        var erreur = DecompositionDevisService.ControlerVentilation(legende, new[] { Ligne(1, (0, 5, 0)) });
        Assert.Null(erreur);
    }

    [Fact]
    public void Ventilation_sur_deux_chapitres_hors_legende_exige_les_pourcentages()
    {
        var erreur = DecompositionDevisService.ControlerVentilation(new List<ChapitreLegende>(),
            new[] { Ligne(1, (2, 1, 60), (11, 3, 0)) });
        Assert.NotNull(erreur);
        Assert.Equal(11, erreur!.Chapitre);
        Assert.Equal("Le pourcentage doit être renseigné.", erreur.Message);
    }

    [Fact]
    public void Ligne_sans_aucune_valeur_reste_refusee()
    {
        var erreur = DecompositionDevisService.ControlerVentilation(new List<ChapitreLegende>(), new[] { Ligne(1) });
        Assert.Equal("Au moins une valeur doit être renseignée.", erreur?.Message);
    }

    [Fact]
    public void Chapitre_intermediaire_vide_ignore_par_le_controle_de_la_legende()
    {
        var legende = new List<ChapitreLegende>
        {
            new("Atelier", new[] { "Impression" }),
            new("", new[] { "" }),
            new("Client", new[] { "Interne" }),
        };
        Assert.Null(DecompositionDevisService.ControlerLegende(legende));
    }
}
