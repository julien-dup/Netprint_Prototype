using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Ecrans.Edi;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Edi;
using NetPrint.Web.Commun;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Tableau de bord EDI (lot 1) : rien chargé à l'ouverture, lignes et couleurs, pastilles de statut, double-clic vers la fiche ;
// fiche d'une ligne EDI (lignes rattachées, ligne inconnue)
public sealed class EcransEdiTests : ContexteEcran
{
    private readonly ITableauBordEdi tableauBord = Substitute.For<ITableauBordEdi>();
    private readonly IPreferencesGrilles preferences = Substitute.For<IPreferencesGrilles>();

    public EcransEdiTests()
    {
        Services.AddSingleton(tableauBord);
        Services.AddSingleton(preferences);
        Services.AddScoped<EtatTableauBordEdi>();
        preferences.LireAsync(Arg.Any<string>()).Returns(_ => new PreferencesGrille());
    }

    private IRenderedComponent<PageTableauBordEdi> Rechercher()
    {
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Rien_n_est_charge_a_l_ouverture()
    {
        var ecran = Render<PageTableauBordEdi>();

        Assert.Empty(tableauBord.ReceivedCalls());
        Assert.Contains("Choisissez les critères", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("table"));
    }

    [Fact]
    public void Lignes_affichees_avec_couleurs_et_pastilles_de_statut()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
        [
            TableauBordEdiTests.Ligne(1, "AT"),
            TableauBordEdiTests.Ligne(2, "SU", contrat: ""),
            TableauBordEdiTests.Ligne(3, "CO", liees: 1, qteLiee: 500, qteLivree: 200),
        ], false, 4));
        var ecran = Rechercher();

        Assert.Contains("3 lignes EDI", Texte(ecran.Find(".compteur")));
        Assert.Contains("4 livrées non affichées", Texte(ecran.Find(".compteur")));
        var lignes = ecran.FindAll("table.grille-edi tbody tr[title]");
        Assert.Equal(3, lignes.Count);
        Assert.Contains("En attente", Texte(lignes[0]));
        Assert.Contains("Appel", Texte(lignes[0]));
        Assert.Contains("edi-supprimee", lignes[1].ClassName);
        Assert.Contains("Cde ferme", Texte(lignes[1]));
        Assert.Contains("edi-partielle", lignes[2].ClassName);

        // Pastille « Confirmée » : seule la ligne confirmée reste
        Clic(ecran.FindAll(".pastille-etat").Single(b => b.TextContent.Contains("Confirmée")));
        Assert.Single(ecran.FindAll("table.grille-edi tbody tr[title]"));
    }

    [Fact]
    public void Double_clic_ouvre_la_fiche_de_la_ligne()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatTableauBordEdi([TableauBordEdiTests.Ligne(8361)], false, 0));
        var ecran = Rechercher();

        DoubleClic(ecran.Find("table.grille-edi tbody tr[title]"));

        Assert.Equal("ventes/edi/8361", Adresse);
    }

    [Fact]
    public void Criteres_incoherents_signales()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>())
            .Returns<ResultatTableauBordEdi>(_ => throw new NetPrint.Socle.RegleMetierException("Saisissez le compte général du client."));
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal("Saisissez le compte général du client.", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Fiche_avec_lignes_rattachees_et_livraisons()
    {
        var ligne = TableauBordEdiTests.Ligne(8361, "CO", liees: 1, qteLiee: 500, qteLivree: 500);
        tableauBord.LireAsync(8361, Arg.Any<CancellationToken>()).Returns(new FicheLigneEdi(ligne, 3, ["PARFUMS DIOR", "RUE X", "45800 SAINT-JEAN-DE-BRAYE"],
            "F1", "M1", "G1", "G2", [],
            [new LigneRattacheeEdi(8361, 96334, "8", 12, 4, "4302458036-10", "398688", "", 500, 500, new DateOnly(2026, 4, 2), true, 979m, "LM", 3)],
            [new LivraisonLigneEdi(29379, new DateOnly(2026, 4, 2), 96334, "8", 12, 500)], []));

        var ecran = Render<PageLigneEdi>(p => p.Add(x => x.Id, 8361L));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Assert.Contains("Appel 4302458036 · poste 00010", Texte(ecran.Find("h1")));
        Assert.Contains("Livrée", Texte(ecran.Find("h1")));
        Assert.Contains("4302458036-10", Texte(ecran.Find(".entete-edi")));
        var tables = ecran.FindAll("table.grille");
        Assert.Equal(2, tables.Count);
        Assert.Contains("96334/8", Texte(tables[0]));
        Assert.Contains("29379", Texte(tables[1]));
        Assert.Contains("SAINT-JEAN-DE-BRAYE", Texte(ecran.Find(".cartes-edi")));
    }

    [Fact]
    public void Fiche_d_une_ligne_inconnue()
    {
        tableauBord.LireAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns((FicheLigneEdi?)null);

        var ecran = Render<PageLigneEdi>(p => p.Add(x => x.Id, 5L));
        ecran.WaitForAssertion(() => Assert.Contains("n'existe pas", ecran.Find(".avertissement").TextContent));
    }
}
