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

        Assert.Equal(["Fiche article", "Textes commercial et technique", "Conditionnement"],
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

// Fiche d'un article en consultation (revue du 09/11) : mêmes onglets et mêmes zones que la modification, en lecture
public sealed class EcranFicheArticleTests : ContexteEcran
{
    private readonly IArticles articles = Substitute.For<IArticles>();

    public EcranFicheArticleTests()
    {
        Services.AddSingleton(articles);
        Services.AddSingleton(Substitute.For<NetPrint.Modules.Ventes.Services.IAnnexesArticle>());
        articles.DroitsAsync(Arg.Any<CancellationToken>()).Returns(DroitsArticle.Tous);
        articles.ListesSaisieAsync(Arg.Any<CancellationToken>()).Returns(new ListesSaisieArticle(["LM"], []));
        articles.LireAsync("037005", "", Arg.Any<CancellationToken>()).Returns(Fiche("037005", "ET. BORDEAUX ASSEMBLAGE 2015"));
        articles.PreparerModificationAsync("037005", "", Arg.Any<CancellationToken>()).Returns(new ModificationArticle
        {
            Article = "037005", Designation = "ET. BORDEAUX ASSEMBLAGE 2015", Unite = "LM", Couches = 4,
            DescriptionCommerciale = "Texte commercial", DescriptionTechnique = "Texte technique",
        });
    }

    // Fiche minimale : textes vides, codes vides, nombres à 0 (le reste de la fiche n'est pas l'objet du test)
    private static FicheArticle Fiche(string article, string designation)
    {
        var ctor = typeof(FicheArticle).GetConstructors().Single();
        var valeurs = ctor.GetParameters().Select(p => p.Name switch
        {
            "Article" => article,
            "Designation" => designation,
            _ when p.ParameterType == typeof(string) => "",
            _ when p.ParameterType == typeof(CodeTiers) => CodeTiers.Vide,
            _ when p.ParameterType == typeof(IReadOnlyList<string>) => Array.Empty<string>(),
            _ when p.ParameterType.IsValueType => Activator.CreateInstance(p.ParameterType),
            _ => null,
        }).ToArray();
        return (FicheArticle)ctor.Invoke(valeurs);
    }

    private IRenderedComponent<PageArticle> Ouvrir()
    {
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("ventes/articles/fiche?article=037005");
        var ecran = Render<PageArticle>();
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Memes_zones_que_la_modification_en_lecture()
    {
        var ecran = Ouvrir();

        Assert.Equal(["Fiche article", "Textes commercial et technique", "Conditionnement"],
            ecran.FindAll(".onglets button").Take(3).Select(b => b.TextContent.Trim()));
        Assert.True(ecran.Find("fieldset.onglets-article").HasAttribute("disabled"));
        Assert.Equal("LM", ecran.Find("#uv").GetAttribute("value"));
    }

    [Fact]
    public void Textes_commercial_et_technique_cote_a_cote()
    {
        var ecran = Ouvrir();

        Clic(ecran.FindAll(".onglets button").Single(b => b.TextContent.Trim() == "Textes commercial et technique"));

        Assert.Equal(["Texte commercial", "Texte technique"], ecran.FindAll(".textes-article textarea").Select(t => t.GetAttribute("aria-label")));
    }
}
