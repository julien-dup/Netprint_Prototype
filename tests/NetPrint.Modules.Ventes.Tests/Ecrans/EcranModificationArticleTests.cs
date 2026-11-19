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
            .Returns(new ListesSaisieArticle([new("LM", "Le mille", 1000), new("MI", "Millier", 1000)], [new("32 15 19 00", "ENCRE IMPRESSION")]));
        articles.LireAsync("037625", "", Arg.Any<CancellationToken>()).Returns((FicheArticle?)null);
    }

    private IRenderedComponent<PageModificationArticle> Ouvrir(bool preBl = false)
    {
        articles.PreparerModificationAsync("037625", "", Arg.Any<CancellationToken>()).Returns(new ModificationArticle
        {
            Article = "037625", Designation = "CE. LA CLARTE", Unite = "LM", EmballagePar = 2500, UniteConditionnement = "R",
            EmballageBloque = preBl, CompteGeneral = 411100, CompteClient = 376,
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

        Assert.Equal(["Fiche article", "Textes commercial et technique", "Conditionnement", "Qualité", "Appro/Stock", "Navigateur", "Étiquettes", "BAG"],
            ecran.FindAll(".onglets button").Select(b => b.TextContent.Trim()));
    }

    [Fact]
    public void Appro_stock_recherche_d_emplacement_et_gestion_par_unite()
    {
        var ecran = Ouvrir();
        Onglet(ecran, "Appro/Stock");

        Assert.NotNull(ecran.Find("#emplacement").ParentElement!.QuerySelector("button.bouton-liste"));
        Assert.Equal(["Aucune", "SSCC - BL auto", "Palette - BL manuel"], ecran.FindAll("#gestionunite option").Select(o => o.TextContent.Trim()));
    }

    [Fact]
    public void Changer_de_modele_d_etiquette_relit_ses_champs()
    {
        articles.ChampsEtiquetteAsync("standard", 411100, 376, Arg.Any<CancellationToken>())
            .Returns([new ChampEtiquette("N° de coupe", "C1"), new ChampEtiquette("", ""), new ChampEtiquette("Opérateur", "")]);
        var ecran = Ouvrir();
        Onglet(ecran, "Étiquettes");
        Assert.Contains("Aucun modèle", ecran.Find(".champs-etiquette").TextContent);

        Changer(ecran.Find("#modeleetiq"), "standard");

        ecran.WaitForAssertion(() => Assert.Equal(["N° de coupe", "Opérateur"], ecran.FindAll(".champs-etiquette label").Select(l => l.TextContent)));
        // Valeur par défaut du modèle, en vert
        Assert.Equal("C1", ecran.Find("#valetiq0").GetAttribute("value"));
        Assert.Contains("defaut-modele", ecran.Find("#valetiq0").ClassName);
    }

    [Fact]
    public void Revenir_au_modele_lu_rend_les_valeurs_de_l_article()
    {
        ChampEtiquette[] standard = [new("N° de coupe", "C1")];
        articles.ChampsEtiquetteAsync("standard", 411100, 376, Arg.Any<CancellationToken>()).Returns(standard);
        articles.ChampsEtiquetteAsync("autre", 411100, 376, Arg.Any<CancellationToken>()).Returns([new ChampEtiquette("Lot", "")]);
        articles.PreparerModificationAsync("037625", "", Arg.Any<CancellationToken>()).Returns(new ModificationArticle
        {
            Article = "037625", Designation = "CE. LA CLARTE", Unite = "LM", CompteGeneral = 411100, CompteClient = 376,
            Origine = new Dictionary<string, object?> { ["AMODLE"] = "standard" }, ModeleEtiquette = "standard",
            ChampsEtiquette = standard, ValeursEtiquetteLues = ["C99", "", "", "", ""], ValeursEtiquette = ["C99", "", "", "", ""],
        });
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("ventes/articles/modifier?article=037625");
        var ecran = Render<PageModificationArticle>();
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        Onglet(ecran, "Étiquettes");

        Changer(ecran.Find("#modeleetiq"), "autre");
        ecran.WaitForAssertion(() => Assert.Equal(["Lot"], ecran.FindAll(".champs-etiquette label").Select(l => l.TextContent)));
        Changer(ecran.Find("#modeleetiq"), "standard");

        ecran.WaitForAssertion(() => Assert.Equal("C99", ecran.Find("#valetiq0").GetAttribute("value")));
    }

    [Fact]
    public void Double_clic_sur_une_date_vide_met_la_date_du_jour()
    {
        var ecran = Ouvrir();
        Onglet(ecran, "Qualité");

        DoubleClic(ecran.Find("#specrecue"));

        Assert.Equal(DateTime.Today.ToString("yyyy-MM-dd"), ecran.Find("#specrecue").GetAttribute("value"));
    }

    [Fact]
    public void Listes_de_l_unite_de_vente_et_du_code_douanier()
    {
        var ecran = Ouvrir();

        // Unités : « code · libellé », la valeur reste le code (revue du 17/11)
        Assert.Equal(["LM · Le mille", "MI · Millier"], ecran.FindAll("#uv option").Select(o => o.TextContent.Trim()));
        Assert.Equal(["LM", "MI"], ecran.FindAll("#uv option").Select(o => o.GetAttribute("value")));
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
        articles.ListesSaisieAsync(Arg.Any<CancellationToken>()).Returns(new ListesSaisieArticle([new("LM", "Le mille", 1000)], []));
        articles.LireAsync("037005", "", Arg.Any<CancellationToken>()).Returns(Fiche("037005", "ET. BORDEAUX ASSEMBLAGE 2015"));
        articles.PreparerModificationAsync("037005", "", Arg.Any<CancellationToken>()).Returns(new ModificationArticle
        {
            Article = "037005", Designation = "ET. BORDEAUX ASSEMBLAGE 2015", Unite = "LM", Couches = 4,
            DescriptionCommerciale = "Texte commercial", DescriptionTechnique = "Texte technique",
            Emplacement = "AC1.1", ObservationsBag = ["Vu avec le client", ""], LienProofscope = "https://proofscope.exemple/vue?id=12",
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

    [Fact]
    public void Onglets_appro_et_bag_en_lecture()
    {
        var ecran = Ouvrir();

        Clic(ecran.FindAll(".onglets button").Single(b => b.TextContent.Trim() == "Appro/Stock"));
        Assert.Equal("AC1.1", ecran.Find("#emplacement").GetAttribute("value"));
        Assert.True(ecran.Find("fieldset.onglets-article").HasAttribute("disabled"));

        Clic(ecran.FindAll(".onglets button").Single(b => b.TextContent.Trim() == "BAG"));
        Assert.Equal("https://proofscope.exemple/vue?id=12", ecran.Find(".lien-proofscope a").GetAttribute("href"));
    }
}
