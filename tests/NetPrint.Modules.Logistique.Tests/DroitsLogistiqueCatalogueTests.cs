using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Modules.Logistique.Services;
using NetPrint.Socle;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Tests.Droits;

namespace NetPrint.Modules.Logistique.Tests;

// Catalogue des droits de la Logistique, sans base
public class DroitsLogistiqueCatalogueTests
{
    private static IEnumerable<DescriptionModule> Modules() =>
        new ServiceCollection().AddModuleLogistique().Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>();

    // Table écrite à la main, d'après les lectures du code d'avant la conversion (DescriptionModule.Programme des quatre modules,
    // ReglesOpr.Droits, ConsultationBlDb2.RepresentantImposeAsync), pas d'après ce catalogue : sans elle la comparaison serait
    // circulaire
    [Fact]
    public void La_traduction_des_droits_de_la_logistique_est_celle_d_aujourd_hui()
    {
        var attendu = new Dictionary<string, string>
        {
            ["bl.acceder"] = "AucunTotal(PCCONSBL, EXP010) + portée",
            ["livraisons.acceder"] = "AucunTotal(PCLIVREFF) + portée",
            ["opr.acceder"] = "AucunTotal(OPR100) + portée",
            ["opr.creer"] = "OptionEtTotal(OPR100, 2)",
            ["opr.modifier"] = "OptionEtTotal(OPR100, 3)",
            ["opr.supprimer"] = "OptionEtTotal(OPR100, 4)",
            ["opr.editer"] = "OptionEtTotal(OPR100, 7)",
            ["prebl.acceder"] = "ToujoursPermis",
        };

        var ecarts = EquivalenceAncienne.EcartsDeTraduction(attendu, Modules().SelectMany(m => m.DroitsDeclares));

        Assert.True(ecarts.Count == 0, "Traduction différente de celle d'aujourd'hui :\n" + string.Join("\n", ecarts));
    }

    [Theory]
    [InlineData("LOGISTIQUE-BL", DroitsLogistiqueCatalogue.AccederBl)]
    [InlineData("LOGISTIQUE-LIVRAISONS", DroitsLogistiqueCatalogue.AccederLivraisons)]
    [InlineData("LOGISTIQUE-OPR", DroitsLogistiqueCatalogue.AccederOpr)]
    [InlineData("LOGISTIQUE-PREBL", DroitsLogistiqueCatalogue.AccederPreBl)]
    public void Chaque_module_a_son_droit_d_acces_et_plus_de_programme(string code, string acces)
    {
        var module = Modules().Single(m => m.Code == code);

        Assert.Equal(acces, module.DroitAcces);
        Assert.Empty(module.Programmes);
        Assert.Contains(module.DroitsDeclares, d => d.Code == module.DroitAcces);
    }

    // Vérifie l'outillage lui-même : lectures comptées, total refusé, portée lue une fois
    [Fact]
    public async Task DroitsSimules_compte_les_lectures_et_applique_le_total_et_la_portee()
    {
        var droits = new DroitsSimules
        {
            Options = ["**", "", "", "", "", "", "", ""],
            OptionsParProgramme = new Dictionary<string, IReadOnlyList<string>?> { ["PCLIVREFF"] = null },
            RepresentantImpose = 12,
        };

        Assert.False(await droits.PeutAsync(DroitsLogistiqueCatalogue.CreerOpr));          // OPR100 : Total à « ** »
        Assert.True(await droits.PeutAsync(DroitsLogistiqueCatalogue.AccederLivraisons));   // PCLIVREFF : aucune ligne
        Assert.False(await droits.PeutAsync(DroitsLogistiqueCatalogue.AccederBl));          // PCCONSBL : Total à « ** »
        Assert.True(await droits.PeutAsync(DroitsLogistiqueCatalogue.AccederPreBl));        // aucun programme : toujours permis
        var portee = await droits.PorteeAsync(DroitsLogistiqueCatalogue.AccederBl);

        Assert.Equal(new Portee(true, 12), portee);
        Assert.Equal(["OPR100", "PCLIVREFF"], droits.ProgrammesLus.Take(2));
        Assert.Equal(1, droits.LecturesPortee);
        await Assert.ThrowsAsync<AccesRefuseException>(() => droits.ExigerAsync(DroitsLogistiqueCatalogue.ModifierOpr, "Refusé (OPR100)."));
    }

    // Représentant imposé : le même pour les BL, les livraisons et les OPR (une seule lecture de B000F avant la conversion) ;
    // 0 pour un profil limité sans représentant (seulement ce qui n'a pas de représentant, jamais tout)
    [Theory]
    [InlineData(null, null)]
    [InlineData(12, 12)]
    [InlineData(0, 0)]
    public async Task Le_representant_impose_se_lit_par_la_portee_du_droit_d_acces(int? limiteA, int? attendu)
    {
        var droits = new DroitsSimules { RepresentantImpose = limiteA };

        Assert.Equal(attendu, await droits.RepresentantBlAsync());
        Assert.Equal(attendu, await droits.RepresentantLivraisonsAsync());
        Assert.Equal(attendu, await droits.RepresentantOprAsync());
        Assert.Equal(3, droits.LecturesPortee);   // une lecture par appel : le service la demande une fois par action
    }
}
