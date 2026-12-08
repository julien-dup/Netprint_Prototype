using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Kimmel (lot T4) : docs/atelier/analyse-T4.md
public class ReglesKimmelTests
{
    private static readonly ContexteControle Depots = new(DepotReceptionPaye: 3, DepotReceptionNonPaye: 1);

    private static UniteLue Unite(string sscc = "000000001", string statut = "2", decimal quantite = 100, string palette = "",
        int depot = 21, string emplacement = "TRANSIT", bool transit = true) =>
        new(sscc, statut, quantite, palette, new UniteControlee(sscc, "ART", "", "Désignation", "REF", depot, emplacement, quantite, 12345,
            "A", "Client"), transit);

    [Theory]
    [InlineData("2", "A01", "", null)]
    [InlineData("0", "A01", "", "L'unité 000000001 n'est pas fabriquée.")]
    [InlineData("2", "TRANSIT", "", "L'unité 000000001 est déjà dans l'emplacement TRANSIT.")]
    [InlineData("2", "A01", "G00000001", "L'unité 000000001 est groupée sur la palette G00000001.")]
    [InlineData("5", "A01", "", "L'unité 000000001 est épuisée ou expédiée.")]
    public void Controle_de_l_envoi(string statut, string emplacement, string palette, string? attendu) =>
        Assert.Equal(attendu, ControlesUnites.Refus(new ControleUnites(["000000001"], TypesControle.EnvoiKimmel, "TRANSIT"),
            Unite(statut: statut, emplacement: emplacement, palette: palette, transit: false)));

    [Fact]
    public void Reception_d_une_unite_en_transit() =>
        Assert.Null(ControlesUnites.Refus(new ControleUnites(["000000001"], TypesControle.ReceptionKimmel), Unite(), Depots));

    [Fact]
    public void Reception_hors_transit_refusee() =>
        Assert.Equal("L'unité 000000001 n'est pas dans un emplacement de transit.",
            ControlesUnites.Refus(new ControleUnites(["000000001"], TypesControle.ReceptionKimmel), Unite(transit: false), Depots));

    [Fact]
    public void Reception_d_une_unite_groupee_sur_une_palette_scannee() =>
        Assert.Null(ControlesUnites.Refus(new ControleUnites(["G00000001"], TypesControle.ReceptionKimmel),
            Unite(palette: "G00000001"), Depots));

    [Fact]
    public void Reception_d_une_unite_groupee_sur_une_autre_palette_refusee() =>
        Assert.Equal("L'unité 000000001 est groupée sur la palette G00000009.",
            ControlesUnites.Refus(new ControleUnites(["000000001"], TypesControle.ReceptionKimmel), Unite(palette: "G00000009"), Depots));

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Reception_d_une_unite_deja_dans_un_depot_de_reception_refusee(int depot) =>
        Assert.Equal("L'unité 000000001 n'est pas dans le bon dépôt.",
            ControlesUnites.Refus(new ControleUnites(["000000001"], TypesControle.ReceptionKimmel), Unite(depot: depot), Depots));

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    public void Depot_de_reception(bool facture, int attendu) => Assert.Equal(attendu, ReglesMouvements.DepotReception(facture, 3, 1));

    [Theory]
    [InlineData(TypesControle.EnvoiKimmel, DroitsAtelier.EnvoiLog)]
    [InlineData(TypesControle.ReceptionKimmel, DroitsAtelier.ReceptionLog)]
    public void Droit_des_controles(string type, string droit) => Assert.Equal(droit, ControlesUnites.Droit(type));

    [Fact]
    public void Fonctions_du_lot_T4_livrees()
    {
        var livrees = FonctionsAtelier.Toutes.Where(f => f.Livree).Select(f => f.Rang).ToList();
        Assert.Contains(2, livrees);
        Assert.Contains(4, livrees);
        Assert.DoesNotContain(3, livrees);   // Réception déstockage : écran inachevé dans le WinDev (analyse T4 § 3)
    }
}
