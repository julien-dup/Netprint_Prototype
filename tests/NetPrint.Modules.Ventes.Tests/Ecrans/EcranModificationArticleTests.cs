using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Ecrans.Articles;
using NetPrint.Noyau.Articles;
using NetPrint.Noyau.Tiers;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Modification d'un article (revue du 09/11) : onglets comme FEN_SaisieArticle, listes (unité de vente, code douanier),
// zones « emballage par » et « UC par palette » bloquées quand l'article est sur un pré-BL en cours
public sealed class EcranModificationArticleTests : ContexteEcran
{
    private readonly IArticles articles = Substitute.For<IArticles>();

    public EcranModificationArticleTests()
    {
        Services.AddSingleton(articles);
        articles.DroitsAsync(Arg.Any<CancellationToken>()).Returns(DroitsArticle.Tous);
        articles.ListesSaisieAsync(Arg.Any<CancellationToken>())
            .Returns(new ListesSaisieArticle(["LM", "MI"], [new("32 15 19 00", "ENCRE IMPRESSION")]));
        articles.LireAsync("037625", "", Arg.Any<CancellationToken>()).Returns((FicheArticle?)null);
    }

    private IRenderedComponent<PageModificationArticle> Ouvrir(bool preBl = false)
    {
        articles.PreparerModificationAsync("037625", "", Arg.Any<CancellationToken>()).Returns(new ModificationArticle
        {
            Article = "037625", Designation = "CE. LA CLARTE", Unite = "LM", EmballagePar = 2500, UniteConditionnement = "R",
            EmballageBloque = preBl,
        });
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("ventes/articles/modifier?article=037625");
        var ecran = Render<PageModificationArticle>();
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    private void Onglet(IRenderedComponent<PageModificationArticle> ecran, string titre) =>
        Clic(ecran.FindAll(".onglets button").Single(b => b.TextContent.Trim() == titre));

    [Fact]
    public void Onglets_comme_l_ecran_windev()
    {
        var ecran = Ouvrir();

        Assert.Equal(["Fiche article", "Texte commercial", "Texte technique", "Conditionnement"],
            ecran.FindAll(".onglets button").Select(b => b.TextContent.Trim()));
    }

    [Fact]
    public void Listes_de_l_unite_de_vente_et_du_code_douanier()
    {
        var ecran = Ouvrir();

        Assert.Equal(["LM", "MI"], ecran.FindAll("#uv option").Select(o => o.TextContent.Trim()));
        Assert.Contains("32 15 19 00 · ENCRE IMPRESSION", ecran.FindAll("#douane option").Select(o => o.TextContent.Trim()));
        Assert.Equal(3, ecran.FindAll("button.bouton-liste").Count(b => b.ParentElement!.QuerySelector("input[id^='stat']") is not null));
    }

    [Fact]
    public void Conditionnement_emballage_bloque_sur_un_pre_bl()
    {
        var ecran = Ouvrir(preBl: true);
        Onglet(ecran, "Conditionnement");

        Assert.Equal("R", ecran.Find("#unitecond").GetAttribute("value"));
        var bloquees = ecran.FindAll("input.nombre[disabled]");
        Assert.Equal(2, bloquees.Count);
        Assert.Equal("2500", bloquees[0].GetAttribute("value"));
    }

    [Fact]
    public void Enregistrement_envoie_la_saisie()
    {
        var ecran = Ouvrir();
        Onglet(ecran, "Conditionnement");
        Changer(ecran.Find("#calage"), "Calage carton");

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Enregistrer")));

        ecran.WaitForAssertion(() => articles.Received(1).ModifierAsync(Arg.Is<ModificationArticle>(m => m.Calage == "Calage carton"), Arg.Any<CancellationToken>()));
    }
}
