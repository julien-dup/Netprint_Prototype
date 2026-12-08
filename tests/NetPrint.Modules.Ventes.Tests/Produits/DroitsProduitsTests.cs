using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Produits;

// Droits des produits par le service unique IDroits (DroitsVentesCatalogue ; traduction : programme MOD500), sur des options
// PRT000P1 simulées (DroitsSimules : les mêmes options pour tous les programmes). Sans base : le contrôle des droits précède
// toute lecture, les sources de données ne sont pas utilisées.
public sealed class DroitsProduitsTests
{
    //                                       Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
    private static readonly string[] TotalInterdit = ["**", "", "", "", "", "", "", ""];
    private static readonly string[] ModificationInterdite = ["", "", "**", "", "", "", "", ""];
    private static readonly string[] ClotureInterdite = ["", "", "", "**", "", "", "", ""];
    private static readonly string[] CreationInterdite = ["", "**", "", "", "", "", "", ""];

    private static ProduitsService Service(IDroits droits) =>
        new(null!, Substitute.For<ITiers>(), new ConsultationCommandesServiceTests.UtilisateurFactice(), droits);

    [Fact]
    public async Task Les_droits_des_produits_suivent_les_options_MOD500()
    {
        Assert.Equal(new DroitsProduit(Modification: false, Cloture: true),
            await Service(new DroitsSimules { Options = ModificationInterdite }).DroitsAsync());
        Assert.Equal(new DroitsProduit(Modification: true, Cloture: false),
            await Service(new DroitsSimules { Options = ClotureInterdite }).DroitsAsync());
        Assert.Equal(new DroitsProduit(Modification: false, Cloture: false),
            await Service(new DroitsSimules { Options = TotalInterdit }).DroitsAsync());
        // L'option Création est lue par l'ancien système et n'a jamais servi : elle ne retire rien
        Assert.Equal(new DroitsProduit(Modification: true, Cloture: true),
            await Service(new DroitsSimules { Options = CreationInterdite }).DroitsAsync());
        // Sans ligne : tout est permis
        Assert.Equal(new DroitsProduit(Modification: true, Cloture: true), await Service(new DroitsSimules()).DroitsAsync());
    }

    [Fact]
    public async Task Les_droits_d_un_ecran_se_lisent_en_une_seule_fois()
    {
        var droits = new DroitsSimules();

        await Service(droits).DroitsAsync();

        Assert.Equal(["MOD500"], droits.ProgrammesLus.Distinct());
    }

    [Theory]
    [InlineData(nameof(ModificationInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Modifier_un_produit_sans_le_droit_leve_AccesRefuse_avec_le_message(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.ModifierAsync(new ModificationProduit { Numero = 17386 }));

        Assert.Equal("Vous ne pouvez pas modifier les produits.", ex.Message);
    }

    [Theory]
    [InlineData(nameof(ModificationInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Reactiver_un_produit_exige_le_droit_de_modifier(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.ReactiverAsync(17386));

        Assert.Equal("Vous ne pouvez pas modifier les produits.", ex.Message);
    }

    [Theory]
    [InlineData(nameof(ClotureInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Cloturer_un_produit_exige_le_droit_de_cloturer(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.CloturerAsync(17386));

        Assert.Equal("Vous ne pouvez pas clôturer les produits.", ex.Message);
    }

    // Les deux droits sont distincts : le droit de modifier ne suffit pas à clôturer, ni l'inverse
    [Fact]
    public async Task Cloturer_ne_demande_pas_le_droit_de_modifier_ni_l_inverse()
    {
        // Seul l'autre droit est refusé : le contrôle passe. La suite (lecture du produit, sans source de données ici) peut
        // échouer autrement, jamais par un refus d'accès.
        var cloture = await Record.ExceptionAsync(() => Service(new DroitsRefuses(DroitsVentesCatalogue.ModifierProduits)).CloturerAsync(17386));
        var reactivation = await Record.ExceptionAsync(() => Service(new DroitsRefuses(DroitsVentesCatalogue.CloturerProduits)).ReactiverAsync(17386));

        Assert.IsNotType<AccesRefuseException>(cloture);
        Assert.IsNotType<AccesRefuseException>(reactivation);
    }

    [Theory]
    [InlineData(nameof(ModificationInterdite))]
    [InlineData(nameof(TotalInterdit))]
    public async Task Supprimer_un_tarif_exige_le_droit_de_modifier(string refus)
    {
        var service = Service(new DroitsSimules { Options = Options(refus) });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.SupprimerTarifAsync(17386, new CleTarifProduit(0, 0, 20991231)));

        Assert.Equal("Vous ne pouvez pas modifier les produits.", ex.Message);
    }

    [Fact]
    public async Task Enregistrer_un_tarif_exige_le_droit_de_modifier()
    {
        var service = Service(new DroitsSimules { Options = ModificationInterdite });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.EnregistrerTarifAsync(new SaisieTarifProduit { Produit = 17386 }));

        Assert.Equal("Vous ne pouvez pas modifier les produits.", ex.Message);
    }

    private static string[] Options(string nom) => nom switch
    {
        nameof(ModificationInterdite) => ModificationInterdite,
        nameof(ClotureInterdite) => ClotureInterdite,
        _ => TotalInterdit,
    };
}
