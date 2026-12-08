using NetPrint.Noyau.Articles;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Articles (GestionArticles) : contrôles de la recherche, lecture sur NP11F de test
public class ArticlesTests(ITestOutputHelper sortie)
{
    [Fact]
    public void Controles_de_la_recherche()
    {
        var aucun = Assert.Throws<RegleMetierException>(() =>
            ArticlesService.Controler(new CriteresRechercheArticles { AvecClotures = true, AvecNonGeres = true, Type = TypeArticle.Negoce }));
        Assert.Equal("Au moins un critère de recherche doit être renseigné.", aucun.Message);
        var deux = Assert.Throws<RegleMetierException>(() => ArticlesService.Controler(new CriteresRechercheArticles { Commande = 1, Of = 2 }));
        Assert.Equal("Le n° de commande et le N° d'OF ne peuvent pas être renseignés en même temps.", deux.Message);
        Assert.Throws<RegleMetierException>(() => ArticlesService.Controler(new CriteresRechercheArticles { SousFamille = "01" }));
        ArticlesService.Controler(new CriteresRechercheArticles { Designation = "etui" });
        // « * » seul n'est pas un critère
        Assert.Throws<RegleMetierException>(() => ArticlesService.Controler(ArticlesService.Normaliser(new CriteresRechercheArticles { Article = "*" })));
        Assert.Throws<RegleMetierException>(() => ArticlesService.Controler(new CriteresRechercheArticles { Designation = "* **" }));
        ArticlesService.Controler(new CriteresRechercheArticles { Classements = ["", "", "X", "", ""] });
    }

    [Fact]
    public void Mots_de_la_designation()
    {
        Assert.Equal([("ETUI", false), ("ROU", true), ("PARF", false)], ArticlesDb2.MotsDesignation("etui rou*ge *parf **").ToList());
    }

    [Fact]
    public void Normalisation_et_formats()
    {
        var c = ArticlesService.Normaliser(new CriteresRechercheArticles { Article = " 3494 ", Famille = "ab", Classements = ["x", "", "", "", ""] });
        Assert.Equal(("3494", "AB", "X"), (c.Article, c.Famille, c.Classements[0]));
        Assert.Equal("210x297", ArticlesDb2.Format(210, 297, 0));
        Assert.Equal("80x120,5x40", ArticlesDb2.Format(80, 120.5m, 40));
        Assert.Equal("", ArticlesDb2.Format(0, 0, 0));
        Assert.Equal(19, ArticlesDb2.ColonnesCommerciales.Length);
        Assert.Equal("ADES10", ArticlesDb2.ColonnesCommerciales[9]);
        Assert.Equal("ADET19", ArticlesDb2.ColonnesTechniques[^1]);
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    // Droits lus par le vrai service des droits sur PRT000P1 de NP11F (comme l'ancienne lecture de SPF010)
    private static ArticlesService Service()
    {
        var u = new Utilisateur();
        return new(new ArticlesDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u));
    }

    [FactDb2]
    public async Task Articles_d_un_client_et_par_designation()
    {
        // Articles de Dior 411100 20 (client d'essai de la disponibilité), dont 349473
        var r = await Service().RechercherAsync(new CriteresRechercheArticles { CompteGeneral = 411100, CompteClient = 20, AvecNonGeres = true });
        sortie.WriteLine($"{r.Lignes.Count} articles, tronqué {r.Tronque}");
        Assert.Contains(r.Lignes, a => a.Article == "349473");
        Assert.All(r.Lignes, a => Assert.Equal("411100 20", a.Client.Code));

        var a = r.Lignes.First(x => x.Article == "349473");
        var mot = a.Designation.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(m => m.Length).First();
        var parMot = await Service().RechercherAsync(new CriteresRechercheArticles { Article = "3494", Designation = mot.ToLowerInvariant(), AvecNonGeres = true });
        Assert.Contains(parMot.Lignes, x => x.Article == "349473");

        // « *texte » : contient
        var contient = await Service().RechercherAsync(new CriteresRechercheArticles { Article = "*9473", AvecNonGeres = true, AvecClotures = true });
        Assert.Contains(contient.Lignes, x => x.Article == "349473");
    }

    [FactDb2]
    public async Task Fiche_d_un_article()
    {
        var r = await Service().RechercherAsync(new CriteresRechercheArticles { Article = "349473", AvecNonGeres = true, AvecClotures = true, AvecRemplaces = true });
        var resume = Assert.Single(r.Lignes.Where(a => a.Article == "349473").Take(1));
        var f = await Service().LireAsync(resume.Article, resume.Indice);
        Assert.NotNull(f);
        sortie.WriteLine($"{f.Article}/{f.Indice} {f.Designation} · {f.Type} · client {f.Client} · famille {f.Famille} / {f.SousFamille} · unité {f.Unite} · " +
            $"prix {f.PrixVente} · format {f.FormatFini} {f.UniteFormat} · emballage {f.TypeEmballage} par {f.EmballagePar} · stock {f.GereEnStock} · " +
            $"desc. {f.DescriptionCommerciale.Count}/{f.DescriptionTechnique.Count} lignes · évts {f.NombreEvenements} docs {f.NombreDocuments}");
        Assert.Equal(resume.Designation, f.Designation);
        Assert.Equal("411100 20", f.Client.Code);
        Assert.Null(await Service().LireAsync("ZZZ-INCONNU", ""));
    }
}
