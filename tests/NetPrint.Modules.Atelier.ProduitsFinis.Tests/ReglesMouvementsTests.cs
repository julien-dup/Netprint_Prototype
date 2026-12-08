using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Rangement et transferts (lot T3) : docs/atelier/analyse-T3.md
public class ReglesMouvementsTests
{
    private static UniteLue Unite(string sscc = "000000001", string statut = "2", decimal quantite = 100, string palette = "",
        int depot = 1, string emplacement = "A01") =>
        new(sscc, statut, quantite, palette, new UniteControlee(sscc, "ART", "", "Désignation", "REF", depot, emplacement, quantite, 12345,
            "A", "Client"));

    [Theory]
    [InlineData("A0102", 1, 2, 2, "A.01.02")]
    [InlineData("A0102", 1, 2, 0, "A.01")]
    [InlineData("KIM01", 3, 2, 0, "KIM.01")]
    [InlineData("888", 3, 0, 0, "888")]
    public void Emplacement_mis_en_forme(string code, int l1, int l2, int l3, string attendu) =>
        Assert.Equal(attendu, ReglesMouvements.FormaterEmplacement(code, l1, l2, l3));

    [Fact]
    public void Pseudo_unite_d_un_depot_global() =>
        Assert.Equal("002" + "ART".PadRight(15) + " A" + "12345A", ReglesMouvements.SsccGlobal(2, "ART", "A", "12345A"));

    [Fact]
    public void Palette_creee() => Assert.Equal("P00000042", ReglesMouvements.SsccPalette(42));

    [Theory]
    [InlineData("12345A", 12345, "A")]
    [InlineData("12345/A", 12345, "A")]
    [InlineData("1234A", 1234, "A")]
    public void OF_saisi(string saisie, int numero, string cle)
    {
        var of = ReglesMouvements.Of(saisie);
        Assert.Equal((numero, cle), of);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("ABCDEF")]
    [InlineData("1234567")]
    public void OF_invalide(string saisie) => Assert.Null(ReglesMouvements.Of(saisie));

    [Fact]
    public void Palettes_saisies_completes()
    {
        PalettesSaisies[] p = [new(2, 500), new(1, 250), new(0, 0)];
        Assert.Null(ReglesMouvements.RefusPalettes(p));
        Assert.Equal(3, ReglesMouvements.NombrePalettes(p));
        Assert.Equal(1250m, ReglesMouvements.QuantitePalettes(p));
    }

    [Theory]
    [InlineData(0, 500, "Le nombre de palettes doit être renseigné.")]
    [InlineData(2, 0, "La quantité doit être renseignée.")]
    public void Ligne_de_palettes_incomplete(int nombre, int quantite, string attendu) =>
        Assert.Equal(attendu, ReglesMouvements.RefusPalettes([new(nombre, quantite)]));

    [Fact]
    public void Palettes_vides_refusees() => Assert.NotNull(ReglesMouvements.RefusPalettes([new(0, 0)]));

    [Fact]
    public void Au_plus_dix_lignes_de_palettes() =>
        Assert.NotNull(ReglesMouvements.RefusPalettes([.. Enumerable.Range(1, 11).Select(i => new PalettesSaisies(1, i))]));

    [Theory]
    [InlineData("2", "B02", "", null)]
    [InlineData("0", "B02", "", "L'unité 000000001 n'a pas été fabriquée.")]
    [InlineData("2", "A01", "", "L'unité 000000001 est déjà dans l'emplacement A01.")]
    [InlineData("2", "B02", "G00000001", "L'unité 000000001 est groupée sur la palette G00000001.")]
    [InlineData("4", "B02", "", "L'unité 000000001 est épuisée ou expédiée.")]
    public void Controle_du_stockage(string statut, string destination, string palette, string? attendu) =>
        Assert.Equal(attendu, ControlesUnites.Refus(new ControleUnites(["000000001"], TypesControle.Stockage, destination),
            Unite(statut: statut, palette: palette)));

    [Fact]
    public void Stockage_d_une_palette_groupee_conditionnee_accepte() =>
        Assert.Null(ControlesUnites.Refus(new ControleUnites(["G00000001"], TypesControle.Stockage, "B02"),
            Unite("G00000001", statut: "4", quantite: 0)));

    [Theory]
    [InlineData("2", 1, null)]
    [InlineData("5", 1, "L'unité 000000001 est expédiée ou détruite.")]
    [InlineData("2", 2, "L'unité 000000001 est déjà dans le dépôt de destination.")]
    [InlineData("2", 3, "L'unité 000000001 n'est pas dans le dépôt d'origine.")]
    public void Controle_du_transfert_de_depot(string statut, int depot, string? attendu) =>
        Assert.Equal(attendu, ControlesUnites.Refus(
            new ControleUnites(["000000001"], TypesControle.TransfertDepot, DepotOrigine: 1, DepotDestination: 2),
            Unite(statut: statut, depot: depot)));

    [Theory]
    [InlineData("1", null)]
    [InlineData("4", null)]
    [InlineData("0", "Unité X déclarée : opération impossible.")]
    [InlineData("6", "Unité X sortie ou détruite : opération impossible.")]
    public void Statut_d_une_unite_deplacee(string statut, string? attendu) =>
        Assert.Equal(attendu, ControlesUnites.RefusStatut("X", statut));

    [Theory]
    [InlineData(TypesControle.Stockage, DroitsAtelier.RangementLog)]
    [InlineData(TypesControle.TransfertDepot, DroitsAtelier.TransfertSurplus)]
    public void Droit_des_controles(string type, string droit) => Assert.Equal(droit, ControlesUnites.Droit(type));

    [Fact]
    public void Fonctions_du_lot_T3_livrees()
    {
        var livrees = FonctionsAtelier.Toutes.Where(f => f.Livree).Select(f => f.Rang).ToList();
        Assert.All(new[] { 5, 6, 17, 18 }, rang => Assert.Contains(rang, livrees));
    }
}
