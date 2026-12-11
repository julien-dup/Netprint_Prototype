using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Version GRAPHIDECOR (lot GD1, analyse docs/atelier/analyse-graphidecor.md) : menu de PPG, particularités résolues d'après la
// version de la session, telles que la famille les enregistre (AddFamilleProduitsFinis) ; règles de dépôts de la tablette
public class ParticularitesProduitsFinisTests
{
    private sealed class Courante(VersionAtelier? version) : IVersionCourante
    {
        public Task<VersionAtelier?> LireAsync(CancellationToken ct = default) => Task.FromResult(version);
        public Task<IReadOnlyList<VersionAtelier>> AutoriseesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<VersionAtelier>>(version is null ? [] : [version]);
        public VersionAtelier? Chargee => version;
    }

    private static IParticularitesProduitsFinis Resoudre(VersionAtelier? version)
    {
        var services = new ServiceCollection();
        services.AddFamilleProduitsFinis();
        services.AddScoped<IVersionCourante>(_ => new Courante(version));
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IParticularitesProduitsFinis>();
    }

    [Fact]
    public void Ppg_garde_les_regles_de_la_famille()
    {
        var p = Resoudre(VersionsProduitsFinis.Ppg);
        Assert.Equal((false, false, false, "DOS156NAV"),
            (p.DeclarationAuDepotTablette, p.StockageDansDepotsTablette, p.PreBlDansDepotsTablette, p.ProgrammeFicheExpedition));
    }

    [Fact]
    public void GraphiDecor_a_ses_propres_regles()
    {
        var p = Resoudre(VersionsProduitsFinis.GraphiDecor);
        Assert.Equal((true, true, true, "DOS157NAV"),
            (p.DeclarationAuDepotTablette, p.StockageDansDepotsTablette, p.PreBlDansDepotsTablette, p.ProgrammeFicheExpedition));
    }

    [Fact]
    public void Cfp_a_les_regles_de_GraphiDecor_hors_expedition()
    {
        var p = Resoudre(VersionsProduitsFinis.Cfp);
        Assert.Equal((true, true, true, "DOS157NAV"),
            (p.DeclarationAuDepotTablette, p.StockageDansDepotsTablette, p.PreBlDansDepotsTablette, p.ProgrammeFicheExpedition));
    }

    // CFP : menu de PPG ; Prépa (9, lot CF2) et Picking prépa (10, lot CF3) sur les écrans propres à CFP, chargement (11) pas
    // encore livré (CF4)
    [Fact]
    public void Cfp_a_le_menu_de_Ppg_avec_sa_prepa()
    {
        var c = VersionsProduitsFinis.Cfp;
        Assert.Equal(("CFP", "Produits finis CFP"), (c.Code, c.Libelle));
        Assert.Equal(VersionsProduitsFinis.Ppg.Fonctions.Select(f => (f.Rang, f.Libelle, f.Droit, f.Masquee)),
            c.Fonctions.Select(f => (f.Rang, f.Libelle, f.Droit, f.Masquee)));
        Assert.Equal(AdressesProduitsFinis.PrepaCfp, c.Fonctions.Single(f => f.Rang == 9).Adresse);
        Assert.Equal(AdressesProduitsFinis.PickingCfp, c.Fonctions.Single(f => f.Rang == 10).Adresse);
        Assert.False(c.Fonctions.Single(f => f.Rang == 11).Livree);
        Assert.All(VersionsProduitsFinis.Ppg.Fonctions.Where(f => f.Livree && f.Rang is not (9 or 10 or 11)),
            f => Assert.True(c.Fonctions.Single(g => g.Rang == f.Rang).Livree));
    }

    [Fact]
    public void GraphiDecor_a_le_menu_de_Ppg()
    {
        var g = VersionsProduitsFinis.GraphiDecor;
        Assert.Equal(("GRAPHIDECOR", "Produits finis GRAPHIDECOR"), (g.Code, g.Libelle));
        Assert.Equal(VersionsProduitsFinis.Ppg.AdresseMenu, g.AdresseMenu);
        Assert.Same(VersionsProduitsFinis.Ppg.Fonctions, g.Fonctions);
    }

    [Theory]
    [InlineData("GRAPHIDECOR", "GRAPHIDECOR")]
    [InlineData("graphidecor", "GRAPHIDECOR")]
    [InlineData("PPG", "PPG")]
    [InlineData("CFP", "CFP")]
    [InlineData(null, "PPG")]
    public void Menu_de_la_version_de_la_session(string? code, string attendu) => Assert.Equal(attendu, VersionsProduitsFinis.De(code).Code);

    // preBL de GRAPHIDECOR : stock payé (O) → dépôt payé ; non payé (N) → dépôt non payé ; sinon l'un ou l'autre
    [Theory]
    [InlineData("O", 3, true)]
    [InlineData("O", 1, false)]
    [InlineData("N", 1, true)]
    [InlineData("N", 3, false)]
    [InlineData(" ", 3, true)]
    [InlineData(" ", 1, true)]
    [InlineData(" ", 5, false)]
    public void Palette_du_pre_bl_dans_les_depots_de_la_tablette(string stockPaye, int depot, bool attendu) =>
        Assert.Equal(attendu, ReglesExpedition.DansDepotsTablette(stockPaye, depot, nonPaye: 1, paye: 3));

    private static UniteControlee Unite(string sscc, int depot) => new(sscc, "ART", "", "Étui", "REF", depot, "PROD", 100, 12345, "A", "CLIENT");

    // Stockage de GRAPHIDECOR : unité hors des dépôts de la tablette refusée, palette groupée « G » acceptée
    [Fact]
    public void Stockage_hors_des_depots_de_la_tablette() =>
        Assert.Equal("S2", ReglesMouvements.HorsDepotsTablette([Unite("S1", 1), Unite("G0000001", 21), Unite("S2", 21), Unite("S3", 3)], 1, 3));

    [Fact]
    public void Stockage_dans_les_depots_de_la_tablette() =>
        Assert.Null(ReglesMouvements.HorsDepotsTablette([Unite("S1", 1), Unite("S3", 3)], 1, 3));
}
