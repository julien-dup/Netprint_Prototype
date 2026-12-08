using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Noyau.Articles;
using NetPrint.Noyau.Droits;
using NetPrint.Socle;
using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Droits des articles par le service unique IDroits (DroitsNoyau ; traduction : programme SPF010), sur des options PRT000P1
// simulées (DroitsSimules : les mêmes options pour tous les programmes). Sans base : le contrôle des droits précède toute
// lecture, la source de données n'est pas utilisée.
public sealed class DroitsArticlesTests
{
    //                                       Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
    private static readonly string[] TotalInterdit = ["**", "", "", "", "", "", "", ""];
    private static readonly string[] ModificationInterdite = ["", "", "**", "", "", "", "", ""];
    private static readonly string[] ClotureInterdite = ["", "", "", "**", "", "", "", ""];
    private static readonly string[] CreationInterdite = ["", "**", "", "", "", "", "", ""];

    private static ArticlesService Service(IDroits droits) =>
        new(null!, new ConsultationCommandesServiceTests.UtilisateurFactice(), droits);

    [Fact]
    public async Task Les_droits_des_articles_suivent_les_options_SPF010()
    {
        Assert.Equal(new DroitsArticle(Modification: false, Cloture: true),
            await Service(new DroitsSimules { Options = ModificationInterdite }).DroitsAsync());
        Assert.Equal(new DroitsArticle(Modification: true, Cloture: false),
            await Service(new DroitsSimules { Options = ClotureInterdite }).DroitsAsync());
        Assert.Equal(new DroitsArticle(Modification: false, Cloture: false),
            await Service(new DroitsSimules { Options = TotalInterdit }).DroitsAsync());
        // L'option Création est lue par l'ancien système et n'a jamais servi : elle ne retire rien
        Assert.Equal(DroitsArticle.Tous, await Service(new DroitsSimules { Options = CreationInterdite }).DroitsAsync());
        // Sans ligne : tout est permis
        Assert.Equal(DroitsArticle.Tous, await Service(new DroitsSimules()).DroitsAsync());
    }

    [Fact]
    public async Task Les_droits_d_un_ecran_se_lisent_en_une_seule_fois()
    {
        var droits = new DroitsSimules();

        await Service(droits).DroitsAsync();

        Assert.Equal(["SPF010"], droits.ProgrammesLus);
    }

    [Theory]
    [InlineData(nameof(ModificationInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Modifier_un_article_sans_le_droit_leve_AccesRefuse_avec_le_message(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.ModifierAsync(new ModificationArticle { Article = "111485" }));

        Assert.Equal("Vous n'êtes pas autorisé à modifier les articles.", ex.Message);
    }

    [Theory]
    [InlineData(nameof(ModificationInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Reactiver_un_article_exige_le_droit_de_modifier(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.ReactiverAsync("111485", ""));

        Assert.Equal("Vous n'êtes pas autorisé à modifier les articles.", ex.Message);
    }

    [Theory]
    [InlineData(nameof(ClotureInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Cloturer_un_article_exige_le_droit_de_cloturer(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.CloturerAsync("111485", ""));

        Assert.Equal("Vous n'êtes pas autorisé à clôturer les articles.", ex.Message);
    }

    // Les deux droits sont distincts : le droit de modifier ne suffit pas à clôturer, ni l'inverse
    [Fact]
    public async Task Cloturer_ne_demande_pas_le_droit_de_modifier_ni_l_inverse()
    {
        // Le droit passe : la suite échoue faute de source de données, mais jamais par un refus d'accès
        var cloture = await Record.ExceptionAsync(() => Service(new DroitsRefuses(DroitsNoyau.ModifierArticles)).CloturerAsync("111485", ""));
        var reactivation = await Record.ExceptionAsync(() => Service(new DroitsRefuses(DroitsNoyau.CloturerArticles)).ReactiverAsync("111485", ""));
        Assert.IsNotType<AccesRefuseException>(cloture);
        Assert.IsNotType<AccesRefuseException>(reactivation);
    }

    [Fact]
    public void Declarations_des_droits_des_articles()
    {
        var modifier = DroitsSimules.Catalogue.Lire(DroitsNoyau.ModifierArticles);
        Assert.Equal(("articles.modifier", "Articles : modifier (dont réactivation)"), (modifier.Code, modifier.Libelle));
        Assert.Equal(new TraductionAncienne.OptionEtTotal("SPF010", 3), modifier.Ancien);
        var cloturer = DroitsSimules.Catalogue.Lire(DroitsNoyau.CloturerArticles);
        Assert.Equal(("articles.cloturer", "Articles : clôturer"), (cloturer.Code, cloturer.Libelle));
        Assert.Equal(new TraductionAncienne.OptionEtTotal("SPF010", 4), cloturer.Ancien);
        var acceder = DroitsSimules.Catalogue.Lire(DroitsVentesCatalogue.AccederArticles);
        Assert.Equal(("articles.acceder", "Articles : accéder"), (acceder.Code, acceder.Libelle));
        Assert.Equal(["PCCONSART"], Assert.IsType<TraductionAncienne.AucunTotal>(acceder.Ancien).Programmes);
    }

    private static string[] Options(string nom) => nom switch
    {
        nameof(ModificationInterdite) => ModificationInterdite,
        nameof(ClotureInterdite) => ClotureInterdite,
        _ => TotalInterdit,
    };
}
