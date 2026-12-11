using System.Reflection;
using System.Text.RegularExpressions;
using NetArchTest.Rules;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Architecture.Tests;

// Tablettes SSCC : un socle, des familles, des versions (docs/atelier/conception-tablettes-sscc.md § 6.7, 08/12/2026)
//   - le socle ne référence aucune famille ;
//   - une famille ne référence ni une autre famille, ni la coque WebAssembly ;
//   - le code d'une version (…Versions.<Code>) ne dépend pas de celui d'une autre version ;
//   - les adresses de toutes les versions sont servies à une session d'atelier ;
//   - les codes de version sont ceux de la conception (valeurs du paramètre ATELIER / VERSIONS).
public partial class ReglesAtelierVersions
{
    private const string Prefixe = "NetPrint.Modules.Atelier";

    private static readonly Assembly[] Socle =
    [
        typeof(NetPrint.Modules.Atelier.AtelierModule).Assembly,
        typeof(VersionAtelier).Assembly,
    ];

    // À compléter à chaque nouvelle famille : son serveur, son Partage, son client
    private static readonly Dictionary<string, Assembly[]> Familles = new()
    {
        ["ProduitsFinis"] =
        [
            typeof(NetPrint.Modules.Atelier.ProduitsFinis.ProduitsFinisModule).Assembly,
            typeof(VersionsProduitsFinis).Assembly,
            typeof(NetPrint.Modules.Atelier.ProduitsFinis.Client.ServicesProduitsFinis).Assembly,
        ],
        ["StocksArticles"] =
        [
            typeof(NetPrint.Modules.Atelier.StocksArticles.StocksArticlesModule).Assembly,
            typeof(VersionsStocksArticles).Assembly,
            typeof(NetPrint.Modules.Atelier.StocksArticles.Client.ServicesStocksArticles).Assembly,
        ],
    };

    // À compléter à chaque nouvelle version
    private static readonly VersionAtelier[] Versions =
        [VersionsProduitsFinis.Ppg, VersionsProduitsFinis.GraphiDecor, VersionsProduitsFinis.Cfp, VersionsStocksArticles.StocksArticles,
         VersionsStocksArticles.Petrel];

    private static readonly string[] CodesConception = ["PPG", "GRAPHIDECOR", "CFP", "STOCKSARTICLES", "PET", "PALETTE"];

    private static IEnumerable<string> ReferencesAtelier(Assembly a) =>
        a.GetReferencedAssemblies().Select(r => r.Name ?? "").Where(n => n == Prefixe || n.StartsWith(Prefixe + "."));

    [Fact]
    public void Le_socle_de_l_atelier_ne_reference_aucune_famille()
    {
        foreach (var a in Socle)
        {
            var interdites = ReferencesAtelier(a).Where(n => n != Prefixe + ".Partage").ToList();
            Assert.True(interdites.Count == 0, $"{a.GetName().Name} (socle) référence : {string.Join(", ", interdites)}");
        }
    }

    [Fact]
    public void Une_famille_ne_reference_ni_une_autre_famille_ni_la_coque()
    {
        foreach (var (famille, assemblies) in Familles)
        foreach (var a in assemblies)
        {
            var interdites = ReferencesAtelier(a)
                .Where(n => n != Prefixe && n != Prefixe + ".Partage"
                            && n != $"{Prefixe}.{famille}" && !n.StartsWith($"{Prefixe}.{famille}."))
                .ToList();
            Assert.True(interdites.Count == 0, $"{a.GetName().Name} (famille {famille}) référence : {string.Join(", ", interdites)}");
        }
    }

    [Fact]
    public void Une_version_ne_depend_pas_d_une_autre_version()
    {
        foreach (var a in Familles.Values.SelectMany(x => x))
        {
            var espaces = a.GetTypes().Select(t => t.Namespace ?? "")
                .Select(n => EspaceVersion().Match(n)).Where(m => m.Success).Select(m => m.Value).Distinct().ToList();
            foreach (var espace in espaces)
            {
                var autres = espaces.Where(e => e != espace).ToArray();
                if (autres.Length == 0) continue;
                var r = Types.InAssembly(a).That().ResideInNamespace(espace).ShouldNot().HaveDependencyOnAny(autres).GetResult();
                Assert.True(r.IsSuccessful, $"{espace} dépend d'une autre version : {string.Join(", ", r.FailingTypeNames ?? [])}");
            }
        }
    }

    [Fact]
    public void Les_adresses_de_toutes_les_versions_sont_servies_a_la_tablette()
    {
        var adresses = Versions.SelectMany(v => v.Fonctions.Where(f => f.Livree).Select(f => f.Adresse).Append(v.AdresseMenu))
            .Append(AdressesAtelier.Choix).Append(AdressesAtelier.ChoixVersion).Append(AdressesAtelier.Session);
        foreach (var adresse in adresses)
            Assert.True(PosteAtelier.Autorise(adresse, AdressesAtelier.PrefixesAtelier), $"{adresse} n'est pas servie à la tablette");
    }

    [Fact]
    public void Les_codes_de_version_sont_ceux_de_la_conception()
    {
        Assert.All(Versions, v => Assert.Contains(v.Code, CodesConception));
        Assert.Equal(Versions.Length, Versions.Select(v => v.Code).Distinct().Count());
        // Famille d'une version : une des familles déclarées ici (le menu de la version est servi par ses écrans)
        Assert.All(Versions, v => Assert.StartsWith(AdressesAtelier.Atelier + "/", v.AdresseMenu));
    }

    // Les versions de toutes les familles se déclarent ensemble au démarrage : un droit partagé (même nom) doit avoir la même
    // colonne USERS_TAB partout (sinon VersionsDeclarees refuse de démarrer)
    [Fact]
    public void Les_droits_communs_aux_familles_ont_la_meme_colonne()
    {
        var declarees = new VersionsDeclarees(
        [
            new VersionDeclaree(VersionsProduitsFinis.Ppg, NetPrint.Modules.Atelier.ProduitsFinis.Donnees.ProduitsFinisDb2.ColonnesDroits),
            new VersionDeclaree(VersionsStocksArticles.StocksArticles, NetPrint.Modules.Atelier.StocksArticles.Donnees.StocksArticlesDb2.ColonnesDroits),
            new VersionDeclaree(VersionsStocksArticles.Petrel, NetPrint.Modules.Atelier.StocksArticles.Donnees.StocksArticlesDb2.ColonnesDroits),
            new VersionDeclaree(VersionsProduitsFinis.GraphiDecor, NetPrint.Modules.Atelier.ProduitsFinis.Donnees.ProduitsFinisDb2.ColonnesDroits),
            new VersionDeclaree(VersionsProduitsFinis.Cfp, NetPrint.Modules.Atelier.ProduitsFinis.Donnees.ProduitsFinisDb2.ColonnesDroits),
        ]);
        Assert.Equal(5, declarees.Toutes.Count);
    }

    // Espace de noms d'une version : …Versions.<Code> (code de la version en casse Pascal)
    [GeneratedRegex(@"^NetPrint\.Modules\.Atelier\.\w+(\.\w+)?\.Versions\.\w+")]
    private static partial Regex EspaceVersion();
}
