using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Export Excel des grilles (24/11/2026) : une liste longue (LignesGrille, à la place de <Virtualize>) ne rend que les lignes
// visibles ; pour l'export, elle affiche toutes ses lignes le temps de la lecture, puis revient à l'affichage virtualisé.
public sealed class LignesGrilleTests : ContexteEcran
{
    private static readonly List<int> Cinq_cents = [.. Enumerable.Range(1, 500)];

    private IRenderedComponent<LignesGrille<int>> Liste() =>
        Render<LignesGrille<int>>(p => p
            .Add(x => x.Items, Cinq_cents)
            .Add(x => x.ChildContent, i => $"<tr class=\"ligne\"><td>{i}</td></tr>"));

    private static string Id(IRenderedComponent<LignesGrille<int>> liste) =>
        liste.Find("tr[data-export-grille]").GetAttribute("data-export-grille")!;

    private ExportGrilles Export => Services.GetRequiredService<ExportGrilles>();

    [Fact]
    public void Affiche_virtualise_par_defaut()
    {
        var liste = Liste();
        Assert.True(liste.FindAll("tr.ligne").Count < 500);
        Assert.True(liste.Find("tr[data-export-grille]").HasAttribute("hidden"));
    }

    [Fact]
    public async Task PreparerAsync_affiche_toutes_les_lignes()
    {
        var liste = Liste();
        await liste.InvokeAsync(() => Export.PreparerAsync(Id(liste)));
        liste.WaitForAssertion(() => Assert.Equal(500, liste.FindAll("tr.ligne").Count));
        Assert.Equal("500", liste.FindAll("tr.ligne")[^1].TextContent);
    }

    [Fact]
    public async Task TerminerAsync_revient_a_la_virtualisation()
    {
        var liste = Liste();
        await liste.InvokeAsync(() => Export.PreparerAsync(Id(liste)));
        await liste.InvokeAsync(() => Export.TerminerAsync(Id(liste)));
        liste.WaitForAssertion(() => Assert.True(liste.FindAll("tr.ligne").Count < 500));
    }

    [Fact]
    public async Task Preparer_puis_terminer_sur_id_inconnu_ne_fait_rien()
    {
        Liste();
        await Export.PreparerAsync("inconnu");
        await Export.TerminerAsync(null);
    }

    [Fact]
    public async Task Desinscrit_a_la_liberation()
    {
        var liste = Liste();
        var id = Id(liste);
        await DisposeComponentsAsync();
        await Export.PreparerAsync(id);
    }
}
