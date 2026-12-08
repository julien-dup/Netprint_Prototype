using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Tests.Droits;

namespace NetPrint.Modules.Facturation.Tests;

// Catalogue des droits de la Facturation, sans base
public class DroitsFacturationCatalogueTests
{
    private static IEnumerable<DescriptionModule> Modules() =>
        new ServiceCollection().AddModuleFacturation().Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>();

    // Table écrite à la main, d'après les options lues par le code d'avant la conversion (inventaire, pas ce catalogue) :
    // sans elle la comparaison serait circulaire
    [Fact]
    public void La_traduction_des_droits_de_la_facturation_est_celle_d_aujourd_hui()
    {
        var attendu = new Dictionary<string, string>
        {
            ["facturation.acceder"] = "AucunTotal(PCCONSFACT, FAC080) + portée",
            ["factures.creer"] = "OptionEtTotal(FAC150, 2)",
            ["factures.modifier"] = "OptionEtTotal(FAC150, 3)",
            ["factures.supprimer"] = "OptionEtTotal(FAC150, 4)",
            ["factures.editer-definitif"] = "Option(FAC200, 1)",
            ["factures.facturation-automatique"] = "Option(FAC400, 1)",
            ["factures.envoi-automatique"] = "Option(PCFACAUTO, 1)",
            ["comptabilisation.preparer"] = "Option(FAC210, 1)",
            ["comptabilisation.comptabiliser"] = "OptionEtTotal(FAC210, 8)",
            ["factures.creer-compteurs"] = "OptionEtTotal(FAC040, 2)",
        };

        var ecarts = EquivalenceAncienne.EcartsDeTraduction(attendu, Modules().SelectMany(m => m.DroitsDeclares));

        Assert.True(ecarts.Count == 0, "Traduction différente de celle d'aujourd'hui :\n" + string.Join("\n", ecarts));
    }

    [Fact]
    public void Le_module_a_son_droit_d_acces_et_plus_de_programme()
    {
        var module = Modules().Single(m => m.Code == "FACTURATION");

        Assert.Equal(DroitsFacturationCatalogue.Acceder, module.DroitAcces);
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
            OptionsParProgramme = new Dictionary<string, IReadOnlyList<string>?> { ["FAC200"] = null },
            RepresentantImpose = 12,
        };

        Assert.False(await droits.PeutAsync(DroitsFacturationCatalogue.Creer));   // FAC150 : Total à « ** »
        Assert.True(await droits.PeutAsync(DroitsFacturationCatalogue.EditerDefinitif));   // FAC200 : aucune ligne
        var portee = await droits.PorteeAsync(DroitsFacturationCatalogue.Acceder);

        Assert.Equal(new Portee(true, 12), portee);
        Assert.Equal(["FAC150", "FAC200"], droits.ProgrammesLus.Take(2));
        Assert.Equal(1, droits.LecturesPortee);
        await Assert.ThrowsAsync<AccesRefuseException>(() => droits.ExigerAsync(DroitsFacturationCatalogue.Modifier, "Refusé (FAC150)."));
    }

    [Fact]
    public void Les_libelles_sont_ceux_du_brief()
    {
        var libelles = DroitsFacturationCatalogue.Tous.ToDictionary(d => d.Code, d => d.Libelle);

        Assert.Equal("Facturation : accéder", libelles[DroitsFacturationCatalogue.Acceder]);
        Assert.Equal("Factures : éditer en définitif (dont annuler une édition)", libelles[DroitsFacturationCatalogue.EditerDefinitif]);
        Assert.Equal("Comptabilisation : préparer, journal et messages inter-sociétés", libelles[DroitsFacturationCatalogue.PreparerComptabilisation]);
        Assert.Equal("Factures : créer les compteurs", libelles[DroitsFacturationCatalogue.CreerCompteurs]);
    }
}
