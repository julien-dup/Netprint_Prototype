using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Expédition (lot T6) : docs/atelier/analyse-T6.md
public class ReglesExpeditionTests
{
    private static readonly LignePrevue Prevue = new("1", 100, false, 1, 1);

    [Theory]
    [InlineData(500, 500, null)]
    [InlineData(0, 500, "La quantité totale doit être renseignée.")]
    [InlineData(400, 500, "La quantité totale est différente de la quantité prévue.")]
    public void Quantite_de_picking(int quantite, int prevue, string? attendu) =>
        Assert.Equal(attendu, ReglesExpedition.RefusPicking(quantite, prevue));

    [Fact]
    public void Chargement_d_une_palette_pointee() =>
        Assert.Null(ReglesExpedition.RefusChargement("1", "3", "DESTOCK", "DESTOCK", [Prevue], 123));

    [Theory]
    [InlineData("2", "DESTOCK", "L'unité 1 n'a pas été pointée ou est déjà expédiée.")]
    [InlineData("4", "DESTOCK", "L'unité 1 n'a pas été pointée ou est déjà expédiée.")]
    [InlineData("3", "A01", "L'unité 1 n'est pas dans l'emplacement DESTOCK.")]
    public void Chargement_refuse(string statut, string emplacement, string attendu) =>
        Assert.Equal(attendu, ReglesExpedition.RefusChargement("1", statut, emplacement, "DESTOCK", [Prevue], 123));

    [Fact]
    public void Chargement_d_une_palette_non_prevue_refuse() =>
        Assert.Equal("L'unité 1 n'est pas prévue dans le pré-BL 123.", ReglesExpedition.RefusChargement("1", "3", "DESTOCK", "DESTOCK", [], 123));

    [Fact]
    public void Chargement_d_une_palette_a_picker_refuse() =>
        Assert.Equal("L'unité 1 n'a pas été pickée.",
            ReglesExpedition.RefusChargement("1", "3", "DESTOCK", "DESTOCK", [Prevue with { Picking = true }], 123));

    [Fact]
    public void Parametre_de_la_fiche_d_expedition() =>
        Assert.Equal("0008000123001ATELIER1  ", ReglesExpedition.ParametreFiche(8, 123, 1, "atelier1"));

    [Fact]
    public void Palettes_pointees_d_un_pre_bl()
    {
        PalettePreBl Ligne(string sscc, string statut) => new(sscc, "", "ART", "", "", 1, "A01", 10, false, statut, 1, 1, 1, "A", "", 0);
        var preBl = new PreBl(123, "", "", 3, [Ligne("1", "3"), Ligne("2", "2"), Ligne("3", "3")]);
        Assert.Equal(2, preBl.Pointees);
        Assert.Equal("OK", preBl.Palettes[0].LibelleStatut);
        Assert.Equal("Chargé", Ligne("4", "4").LibelleStatut);
    }

    [Fact]
    public void Fonctions_du_lot_T6_livrees()
    {
        var livrees = FonctionsAtelier.Toutes.Where(f => f.Livree).Select(f => f.Rang).ToList();
        Assert.All(new[] { 9, 10, 11 }, rang => Assert.Contains(rang, livrees));
    }
}
