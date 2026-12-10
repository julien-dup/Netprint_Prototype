using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Palettes (lot T5) : docs/atelier/analyse-T5.md
public class ReglesPalettesTests
{
    private static UniteLue Unite(string sscc = "000000001", string statut = "2", decimal quantite = 100, string palette = "") =>
        new(sscc, statut, quantite, palette, new UniteControlee(sscc, "ART", "", "Désignation", "REF", 1, "A01", quantite, 12345,
            "A", "Client"));

    private static UniteMouvement Mouvement(string sscc, string article = "ART", int of = 12345, int depot = 1) =>
        new(sscc, "2", depot, "A01", article, "", of, "A", 100, 0, 0);

    [Theory]
    [InlineData(TypesControle.Fusion, "2", "", null)]
    [InlineData(TypesControle.Fusion, "0", "", "L'unité 000000001 n'a pas été fabriquée.")]
    [InlineData(TypesControle.Fusion, "2", "G00000001", "L'unité 000000001 est groupée sur la palette G00000001.")]
    [InlineData(TypesControle.Fusion, "4", "", "L'unité 000000001 est épuisée.")]
    [InlineData(TypesControle.AjoutGroupage, "2", "G00000001", "L'unité 000000001 est déjà groupée sur la palette G00000001.")]
    [InlineData(TypesControle.PickingGroupage, "2", "G00000001", null)]
    [InlineData(TypesControle.Reconditionnement, "3", "", null)]
    public void Controle_des_palettes(string type, string statut, string palette, string? attendu) =>
        Assert.Equal(attendu, ControlesUnites.Refus(new ControleUnites(["000000001"], type), Unite(statut: statut, palette: palette)));

    [Theory]
    [InlineData(TypesControle.AjoutGroupage)]
    [InlineData(TypesControle.Reconditionnement)]
    public void Palette_groupee_refusee(string type) =>
        Assert.Equal("L'unité G00000001 n'est pas une palette unitaire.",
            ControlesUnites.Refus(new ControleUnites(["G00000001"], type), Unite("G00000001", quantite: 0)));

    [Fact]
    public void Fusion_d_unites_du_meme_article_et_lot() =>
        Assert.Null(ReglesMouvements.RefusFusion([Mouvement("1"), Mouvement("2")]));

    [Fact]
    public void Fusion_d_une_seule_unite_refusee() => Assert.NotNull(ReglesMouvements.RefusFusion([Mouvement("1")]));

    [Theory]
    [InlineData("AUTRE", 12345, 1)]
    [InlineData("ART", 99999, 1)]
    [InlineData("ART", 12345, 2)]
    public void Fusion_d_articles_lots_ou_depots_differents_refusee(string article, int of, int depot) =>
        Assert.Equal("2", ReglesMouvements.RefusFusion([Mouvement("1"), Mouvement("2", article, of, depot)])?.Sscc);

    [Theory]
    [InlineData(50, 100, null)]
    [InlineData(100, 100, null)]
    [InlineData(0, 100, "La quantité totale doit être renseignée.")]
    [InlineData(101, 100, "La quantité saisie doit être inférieure ou égale à la quantité en stock.")]
    public void Quantite_prelevee(int quantite, int stock, string? attendu) =>
        Assert.Equal(attendu, ReglesMouvements.RefusPrelevement(quantite, stock));

    [Fact]
    public void Palette_groupee_numerotee() => Assert.Equal("G00000007", ReglesMouvements.SsccGroupage(7));

    [Fact]
    public void Fonctions_du_lot_T5_livrees()
    {
        var livrees = FonctionsAtelier.Toutes.Where(f => f.Livree).Select(f => f.Rang).ToList();
        Assert.Contains(7, livrees);
        Assert.Contains(8, livrees);
    }
}
