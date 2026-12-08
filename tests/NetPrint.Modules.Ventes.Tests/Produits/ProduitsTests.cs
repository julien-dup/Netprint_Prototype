using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Produits;

// Produits (FEN_GestionProduits, FEN_SaisieProduit) : contrôles, puis lecture sur NP11F de test (invariants : base partagée)
public class ProduitsTests(ITestOutputHelper sortie)
{
    [Fact]
    public void Controles_de_la_recherche()
    {
        Assert.Throws<RegleMetierException>(() => ProduitsService.Controler(new CriteresProduits { AvecClotures = true }));
        Assert.Throws<RegleMetierException>(() => ProduitsService.Controler(ProduitsService.Normaliser(new CriteresProduits { ReferenceImprimee = "*" })));
        Assert.Equal("La catégorie doit être renseignée.",
            Assert.Throws<RegleMetierException>(() => ProduitsService.Controler(new CriteresProduits { SousCategorie = "D" })).Message);
        ProduitsService.Controler(new CriteresProduits { Designation = "cachet" });
        ProduitsService.Controler(new CriteresProduits { CompteGeneral = 411100 });
        Assert.Equal("20x20", ProduitsDb2.Format(20, 20, 0));
        Assert.Equal("80x120x40", ProduitsDb2.Format(80, 120, 40));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static ProduitsService Service()
    {
        var u = new Utilisateur();
        return new(new ProduitsDb2(BaseDeTest.Configuration), new TiersService(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u)), u, new DroitsSimules(u));
    }

    [FactDb2]
    public async Task Produits_de_Dior_et_fiche()
    {
        var r = await Service().RechercherAsync(new CriteresProduits { CompteGeneral = 411100, CompteClient = 20, Designation = "cachet" });
        sortie.WriteLine($"{r.Lignes.Count} produits : {string.Join(", ", r.Lignes.Take(5).Select(p => $"{p.Numero} {p.Designation}"))}");
        Assert.Contains(r.Lignes, p => p.Numero == 17386);
        Assert.All(r.Lignes, p => Assert.Equal("411100 20", p.Client.Code));

        var f = await Service().LireAsync(17386);
        Assert.NotNull(f);
        sortie.WriteLine($"{f.Numero}/{f.Indice} {f.Designation1} · {f.Client} · {f.Categorie} / {f.SousCategorie} · {f.FormatFini} {f.Unite} · sens {f.SensEnroulement} · fab. {f.Fabricant}");
        Assert.Equal("20x20", f.FormatFini);
        Assert.Null(await Service().LireAsync(999_999));

        var a = await Service().LireAnnexesAsync(17386);
        Assert.NotNull(a);
        Assert.NotEmpty(a.Articles);
        Assert.Contains(a.Articles, x => x.Article == "349473");
    }

    [FactDb2]
    public async Task Tarifs_prix_devis_et_indices()
    {
        // Produits d'essai repérés sur NP11F de test (tarifs, prix devis, indices)
        var t = await Service().LireAnnexesAsync(32803);
        Assert.NotNull(t);
        foreach (var x in t.Tarifs) sortie.WriteLine($"{x.Client} au {x.Application} prorata {x.ProrataSurface} : {x.Tranches.Count} tranches");
        Assert.NotEmpty(t.Tarifs);
        Assert.All(t.Tarifs, x => Assert.Equal(x.Tranches.OrderBy(r => r.Minimum).Select(r => r.Minimum), x.Tranches.Select(r => r.Minimum)));
        var d = await Service().LireAnnexesAsync(9001);
        Assert.NotNull(d);
        sortie.WriteLine($"{d.PrixDevis.Count} prix devis");
        Assert.NotEmpty(d.PrixDevis);
        var i = await Service().LireAnnexesAsync(16190);
        Assert.NotNull(i);
        Assert.NotEmpty(i.Indices);
    }
}
