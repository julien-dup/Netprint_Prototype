using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P6b : articles à fabriquer d'un OF (DOS591)
public sealed class EcranArticlesAFabriquerTests : ContexteEcran
{
    private readonly IArticlesAFabriquer service = Substitute.For<IArticlesAFabriquer>();

    public EcranArticlesAFabriquerTests() => Services.AddSingleton(service);

    private void Dossier(bool sousTraite = false) =>
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new ArticlesAFabriquerLus(96334, "A", "Étiquettes", false, sousTraite, !sousTraite,
            12_000, new DateOnly(2026, 12, 15),
            [
                new LigneArticle { Ligne = 1, Article = "663177", QuantiteLancee = 5000, QuantiteAffectee = 5000, Commande = 25001, CleCommande = "A",
                    DateFin = new DateOnly(2026, 12, 15), Fabriquee = 1200, Designation = "Étiquette 50 x 30", Bag = PastilleBag.Retourne },
                new LigneArticle { Ligne = 2, Article = "663178", QuantiteLancee = 0, Commande = 25002, CleCommande = "A", Type = "S",
                    DateFin = new DateOnly(2026, 12, 15), Designation = "Étiquette 80 x 40" },
                new LigneArticle { Ligne = 3, Article = "663179", QuantiteLancee = 100, Commande = 25003, CleCommande = "A",
                    DateFin = new DateOnly(2026, 12, 15), Designation = "Étiquette 30 x 20", Bag = PastilleBag.EnAttente },
            ], "emp"));

    private IRenderedComponent<PageArticlesAFabriquer> Ouvrir()
    {
        var ecran = Render<PageArticlesAFabriquer>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Lignes_fabriquee_et_protegee()
    {
        Dossier();
        var ecran = Ouvrir();

        var lignes = ecran.FindAll(".grille-articles tbody tr");
        Assert.Equal(3, lignes.Count);
        Assert.True(lignes[0].QuerySelector("input[title='Article']")!.HasAttribute("disabled"));   // déjà fabriquée : article figé
        Assert.Empty(lignes[0].QuerySelectorAll("button[title='Supprimer la ligne']"));
        Assert.Contains("protegee", lignes[1].ClassName);
        Assert.Contains("stock restant", lignes[1].TextContent);
        Assert.NotNull(lignes[0].QuerySelector(".pastille-bag.vert"));
        Assert.Null(lignes[1].QuerySelector(".pastille-bag"));
        Assert.Equal("B!", lignes[2].QuerySelector(".pastille-bag.rouge")!.TextContent);
        Assert.Empty(lignes[1].QuerySelectorAll(".actions-ligne button"));
    }

    [Fact]
    public void Pastille_oubliee_quand_l_article_change()
    {
        Dossier();
        var ecran = Ouvrir();

        Changer(ecran.FindAll(".grille-articles tbody tr")[2].QuerySelector("input[title='Article']")!, "663180");

        Assert.Null(ecran.FindAll(".grille-articles tbody tr")[2].QuerySelector(".pastille-bag"));
    }

    [Fact]
    public async Task Chargement_d_une_commande_puis_enregistrement()
    {
        Dossier();
        service.LignesCommandeAsync(96334, "A", 26000, "B", Arg.Any<CancellationToken>()).Returns(
            [new LigneArticle { Article = "700001", QuantiteLancee = 300, QuantiteAffectee = 300, Commande = 26000, CleCommande = "B", DateFin = new DateOnly(2026, 12, 15) }]);
        var ecran = Ouvrir();

        Changer(ecran.Find("input[title='N° de la commande à charger']"), "26000");
        Changer(ecran.Find("input[title='Clé de la commande']"), "B");
        Clic(Bouton(ecran, "Charger"));
        ecran.WaitForAssertion(() => Assert.Equal(4, ecran.FindAll(".grille-articles tbody tr").Count));
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<LigneArticle>>(l => l.Count == 4 && l[3].Article == "700001" && l[3].Ligne == 0),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreurs_par_ligne()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieArticlesInvalideException([new ErreurArticle(0, "QuantiteAffectee", "La quantité affectée ne peut pas dépasser la quantité lancée.")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("ne peut pas dépasser", ecran.Find(".grille-articles .en-erreur .message-erreur").TextContent));
    }

    [Fact]
    public void Dossier_sous_traite_en_lecture_seule()
    {
        Dossier(sousTraite: true);
        var ecran = Ouvrir();

        Assert.Contains("sous-traité", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("button.bouton-principal"));
    }
}
