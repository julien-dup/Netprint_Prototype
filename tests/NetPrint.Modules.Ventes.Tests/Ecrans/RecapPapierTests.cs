using Bunit;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Récapitulatif papiers (retour de Dennis du 24/11 ; écran D4 de DEV100, F15, SPFPAP) : une ligne par élément avec papier,
// prix, unité d'achat, conditionnement et fournisseur modifiables, contrôles de DEV100 à la validation, recopie Origine →
// Destination dans la fenêtre.
public sealed class RecapPapierTests : ContexteEcran
{
    // Deux éléments en feuille (carton du devis 3212 de Dennis : CF 14, 924 g, 740 × 1040, fournisseur 4) et un troisième
    // fourni par le client
    private static SessionSaisieDevis Session() => EcranSaisieDevisTests.Session(elements: 3, preparer: (d, r) =>
    {
        r.FournisseursSousTraitance = [new Fournisseur { Id = 4, RaisonSociale = "PAPETERIE" }, new Fournisseur { Id = 2, RaisonSociale = "ANTALIS" }];
        foreach (var e in d.Elements)
        {
            new EtatPapier("CF", "14", "B", "F", 924, "BLG", 544, 740, 1040, 14, "10", 4, "TO", 0, 1185m, "", 1, "", "").Appliquer(e, r);
            e.support!.Provenance = e.Id == 3 ? "C" : "N";
        }
    });

    private static SaisieRecapPapier Saisie(LigneRecapPapier l, decimal prix = 1100, string unite = "TO", int cdt = 1, int frn = 4) =>
        new(l.Element, prix, unite, cdt, frn);

    [Fact]
    public void Une_ligne_par_element_avec_papier()
    {
        var lignes = Session().RecapPapier();

        Assert.Equal(3, lignes.Count);
        Assert.Equal(1185m, lignes[0].PrixAchat);
        Assert.Equal("TO", lignes[0].UniteAchat);
        Assert.Equal(4, lignes[0].Fournisseur);
        Assert.False(lignes[0].Bobine);
        Assert.True(lignes[2].FournitureClient);
    }

    [Theory]
    [InlineData(0, "TO", 1, 4, "le prix est obligatoire")]
    [InlineData(1100, "ML", 1, 4, "unité d'achat « ML » refusée")]
    [InlineData(1100, "TO", 0, 4, "le conditionnement est obligatoire")]
    [InlineData(1100, "TO", 1, 99, "fournisseur 99 inconnu")]
    public void Controles_de_DEV100(double prix, string unite, int cdt, int frn, string message)
    {
        var s = Session();
        var lignes = s.RecapPapier();

        var refus = s.AppliquerRecapPapier([Saisie(lignes[0]), Saisie(lignes[1], (decimal)prix, unite, cdt, frn)]);

        Assert.Equal($"Papier de l'élément 2 : {message}", refus?.Split(" (")[0]);
        Assert.Equal(1185m, EtatPapier.De(lignes[0].Element).PrixAchat);   // rien d'appliqué tant qu'une ligne est refusée
    }

    [Fact]
    public void Validation_applique_les_prix_et_compte_les_modifications()
    {
        var s = Session();
        var lignes = s.RecapPapier();

        Assert.Null(s.AppliquerRecapPapier([Saisie(lignes[0], prix: 1100, unite: "kg", cdt: 500, frn: 2), Saisie(lignes[1]), Saisie(lignes[2])]));

        var p = EtatPapier.De(lignes[0].Element);
        Assert.Equal(1100m, p.PrixAchat);
        Assert.Equal("KG", p.UniteAchat);
        Assert.Equal(500, p.ConditionnementNumerique);
        Assert.Equal(2, p.Fournisseur);
        Assert.True(s.NombreModifications > 0);
    }

    [Fact]
    public void Papier_fourni_par_le_client_sans_prix()
    {
        var s = Session();
        var lignes = s.RecapPapier();

        Assert.Null(s.AppliquerRecapPapier([Saisie(lignes[2], prix: 999)]));

        var p = EtatPapier.De(lignes[2].Element);
        Assert.Equal(0m, p.PrixAchat);
        Assert.Equal("", p.UniteAchat);
        Assert.Equal(0, p.Fournisseur);
    }

    [Fact]
    public void Fenetre_recopie_l_origine_sur_les_destinations()
    {
        var lignes = Session().RecapPapier();
        IReadOnlyList<SaisieRecapPapier>? validees = null;
        var fenetre = Render<FenetreRecapPapier>(p => p
            .Add(x => x.Lignes, lignes)
            .Add(x => x.NomElement, e => $"Élément {e.Id}")
            .Add(x => x.OnValider, s => { validees = s; return null; }));

        var rangees = fenetre.FindAll("tbody tr");
        Changer(rangees[0].QuerySelector("input[data-colonne='D60001.DDPA']")!, "1050.5");
        Changer(fenetre.FindAll("tbody tr")[0].QuerySelectorAll("input[type=checkbox]")[0], true);    // origine
        Changer(fenetre.FindAll("tbody tr")[1].QuerySelectorAll("input[type=checkbox]")[1], true);   // destination
        Clic(fenetre.FindAll("button").Single(b => b.TextContent.Contains("Copier")));
        Clic(fenetre.FindAll("button").Single(b => b.TextContent.Contains("Valider")));

        Assert.NotNull(validees);
        Assert.Equal(1050.5m, validees![0].PrixAchat);
        Assert.Equal(1050.5m, validees[1].PrixAchat);
        Assert.Equal(1185m, lignes[2].PrixAchat);   // fourni par le client : ni origine ni destination possibles
        Assert.Contains("Fourni par le client", fenetre.FindAll("tbody tr")[2].TextContent);
    }

    [Fact]
    public void Fenetre_sans_origine_le_dit()
    {
        var fenetre = Render<FenetreRecapPapier>(p => p
            .Add(x => x.Lignes, Session().RecapPapier())
            .Add(x => x.NomElement, e => $"Élément {e.Id}")
            .Add(x => x.OnValider, _ => null));

        Clic(fenetre.FindAll("button").Single(b => b.TextContent.Contains("Copier")));

        Assert.Contains("Origine", fenetre.Find("p.erreur").TextContent);
    }
}
