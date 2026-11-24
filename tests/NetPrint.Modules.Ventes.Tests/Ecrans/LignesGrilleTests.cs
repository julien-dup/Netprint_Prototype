using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Export Excel des grilles (24/11/2026) : une liste longue (LignesGrille, à la place de <Virtualize>) ne rend que les lignes
// visibles ; pour l'export, elle affiche toutes ses lignes le temps de la lecture, puis revient à l'affichage virtualisé.
public sealed class LignesGrilleTests : ContexteEcran
{
    // Liste posée dans un vrai <table><tbody> : hors d'un tableau, l'analyseur HTML de bUnit supprime les <tr>
    public sealed class HoteGrille : ComponentBase
    {
        [Parameter] public ICollection<int> Lignes { get; set; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            b.OpenElement(0, "table");
            b.OpenElement(1, "tbody");
            b.OpenComponent<LignesGrille<int>>(2);
            b.AddComponentParameter(3, nameof(LignesGrille<int>.Items), Lignes);
            b.AddComponentParameter(4, nameof(LignesGrille<int>.ChildContent), (RenderFragment<int>)(i => l =>
            {
                l.OpenElement(0, "tr");
                l.AddAttribute(1, "class", "ligne");
                l.OpenElement(2, "td");
                l.AddContent(3, i);
                l.CloseElement();
                l.CloseElement();
            }));
            b.CloseComponent();
            b.CloseElement();
            b.CloseElement();
        }
    }

    internal static IRenderedComponent<HoteGrille> Grille(BunitContext contexte, ICollection<int> lignes) =>
        contexte.Render<HoteGrille>(p => p.Add(x => x.Lignes, lignes));

    internal static string Id(IRenderedComponent<HoteGrille> grille) =>
        grille.Find("tr[data-export-grille]").GetAttribute("data-export-grille")!;

    // Virtualisée : les espaces de <Virtualize> (lignes vides avant et après) sont dans le tableau
    internal static bool Virtualisee(IRenderedComponent<HoteGrille> grille) =>
        grille.FindAll("tbody > tr:not(.ligne):not([data-export-grille])").Count > 0;

    private IRenderedComponent<HoteGrille> Liste() => Grille(this, [.. Enumerable.Range(1, 500)]);

    private ExportGrilles Export => Services.GetRequiredService<ExportGrilles>();

    [Fact]
    public void Affiche_virtualise_par_defaut()
    {
        var liste = Liste();
        Assert.True(Virtualisee(liste));
        Assert.True(liste.Find("tr[data-export-grille]").HasAttribute("hidden"));
    }

    [Fact]
    public async Task PreparerAsync_affiche_toutes_les_lignes()
    {
        var liste = Liste();
        await liste.InvokeAsync(() => Export.PreparerAsync(Id(liste)));
        liste.WaitForAssertion(() => Assert.Equal(500, liste.FindAll("tr.ligne").Count));
        Assert.False(Virtualisee(liste));
        Assert.Equal("500", liste.FindAll("tr.ligne")[^1].TextContent);
    }

    [Fact]
    public async Task TerminerAsync_revient_a_la_virtualisation()
    {
        var liste = Liste();
        await liste.InvokeAsync(() => Export.PreparerAsync(Id(liste)));
        await liste.InvokeAsync(() => Export.TerminerAsync(Id(liste)));
        liste.WaitForAssertion(() => Assert.True(Virtualisee(liste)));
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
