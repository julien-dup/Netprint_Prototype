using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using NSubstitute;

namespace NetPrint.Modules.Production.Tests;

// Catalogue des droits de la Production et refus des services, sans base
public class DroitsProductionCatalogueTests
{
    private static IEnumerable<DescriptionModule> Modules() =>
        new ServiceCollection().AddModuleProduction().Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>();

    // Table écrite à la main, d'après les lectures du code d'avant la conversion (DescriptionModule.Programme,
    // SaisieEnteteDossierDb2.PermisAsync et ses appels : option 1 = création, 2 = modification, 6 = édition, soit les rangs
    // 2, 3 et 7 ; STO100 options 1, 2, 3), pas d'après ce catalogue : sans elle la comparaison serait circulaire
    [Fact]
    public void La_traduction_des_droits_de_la_production_est_celle_d_aujourd_hui()
    {
        var attendu = new Dictionary<string, string>
        {
            ["dossiers.acceder"] = "AucunTotal(DOSMEN)",
            ["dossiers.creer"] = "OptionEtTotal(DOS500C, 2)",
            ["dossiers.modifier"] = "OptionEtTotal(DOS500C, 3)",
            ["dossiers.editer"] = "OptionEtTotal(DOS500C, 7)",
            ["reservations.creer"] = "OptionEtTotal(STO100, 2)",
            ["reservations.modifier"] = "OptionEtTotal(STO100, 3)",
            ["reservations.supprimer"] = "OptionEtTotal(STO100, 4)",
        };

        var ecarts = EquivalenceAncienne.EcartsDeTraduction(attendu, Modules().SelectMany(m => m.DroitsDeclares));

        Assert.True(ecarts.Count == 0, "Traduction différente de celle d'aujourd'hui :\n" + string.Join("\n", ecarts));
    }

    [Fact]
    public void Le_module_a_son_droit_d_acces_et_plus_de_programme()
    {
        var module = Modules().Single(m => m.Code == "PRODUCTION-DOSSIERS");

        Assert.Equal(DroitsProductionCatalogue.Acceder, module.DroitAcces);
        Assert.Empty(module.Programmes);
        Assert.Contains(module.DroitsDeclares, d => d.Code == module.DroitAcces);
    }

    // L'option et le Total refusent chacun ; pas de ligne = permis ; un programme n'est lu que pour ses droits
    [Fact]
    public async Task Les_options_de_DOS500C_et_de_STO100_se_lisent_avec_le_Total()
    {
        static DroitsSimules Avec(string programme, params string[] options) =>
            new() { OptionsParProgramme = new Dictionary<string, IReadOnlyList<string>?> { [programme] = options } };

        var sansLigne = new DroitsSimules();
        Assert.All(DroitsProductionCatalogue.Tous, d => Assert.True(sansLigne.PeutAsync(d.Code).Result));

        var total = Avec("DOS500C", "**", "", "", "", "", "", "", "");
        Assert.False(await total.PeutAsync(DroitsProductionCatalogue.Creer));
        Assert.False(await total.PeutAsync(DroitsProductionCatalogue.Modifier));
        Assert.False(await total.PeutAsync(DroitsProductionCatalogue.Editer));
        Assert.True(await total.PeutAsync(DroitsProductionCatalogue.CreerReservation));   // STO100 : aucune ligne
        Assert.True(await total.PeutAsync(DroitsProductionCatalogue.Acceder));            // DOSMEN : aucune ligne

        var options = Avec("DOS500C", "", "**", "", "", "", "", "**", "");
        Assert.False(await options.PeutAsync(DroitsProductionCatalogue.Creer));     // AOPT02
        Assert.True(await options.PeutAsync(DroitsProductionCatalogue.Modifier));   // AOPT03
        Assert.False(await options.PeutAsync(DroitsProductionCatalogue.Editer));    // AOPT07

        var reservations = Avec("STO100", "", "", "**", "**", "", "", "", "");
        Assert.True(await reservations.PeutAsync(DroitsProductionCatalogue.CreerReservation));
        Assert.False(await reservations.PeutAsync(DroitsProductionCatalogue.ModifierReservation));
        Assert.False(await reservations.PeutAsync(DroitsProductionCatalogue.SupprimerReservation));
        Assert.True(await reservations.PeutAsync(DroitsProductionCatalogue.Modifier));   // DOS500C : aucune ligne
    }

    // ---- Refus des services : AccesRefuseException (403 dans les API), message d'avant, avant toute lecture des données ----
    private static readonly IConfiguration SansBase = new ConfigurationBuilder().Build();

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("DLP", 8, "TEST", 411000));
    }

    private static async Task RefusAsync(string message, Func<Task> action) =>
        Assert.Equal(message, (await Assert.ThrowsAsync<AccesRefuseException>(action)).Message);

    [Fact]
    public async Task Les_reservations_refusent_avec_le_message_d_avant()
    {
        ReservationsDossierService Service(params string[] refuses) =>
            new(new ReservationsDossierDb2(SansBase), new DroitsRefuses(refuses), Substitute.For<ITiers>(), new Utilisateur());

        await RefusAsync("Vous n'êtes pas autorisé à la création de réservation.",
            () => Service(DroitsProductionCatalogue.CreerReservation).PreparerAsync(1, "A", "P"));
        await RefusAsync("Vous n'êtes pas autorisé à la création de réservation.",
            () => Service(DroitsProductionCatalogue.CreerReservation).EnregistrerAsync(1, "A", new ReservationSaisie { Numero = 0 }));
        await RefusAsync("Vous n'êtes pas autorisé à la modification de réservation.",
            () => Service(DroitsProductionCatalogue.ModifierReservation).EnregistrerAsync(1, "A", new ReservationSaisie { Numero = 5 }));
        await RefusAsync("Vous n'êtes pas autorisé à la suppression de réservation.",
            () => Service(DroitsProductionCatalogue.SupprimerReservation).SupprimerAsync(1, "A", 5, ""));
        // Chaque action ne demande que son droit : les deux autres refusés ne gênent pas (l'action irait alors lire la base)
        await Assert.ThrowsAsync<AccesRefuseException>(
            () => Service(DroitsProductionCatalogue.CreerReservation, DroitsProductionCatalogue.ModifierReservation, DroitsProductionCatalogue.SupprimerReservation)
                .SupprimerAsync(1, "A", 5, ""));
    }

    [Fact]
    public async Task L_entete_et_la_creation_d_un_dossier_refusent_avec_le_message_d_avant()
    {
        var entete = new SaisieEnteteDossierService(new SaisieEnteteDossierDb2(SansBase), Substitute.For<ITiers>(), new Utilisateur(),
            new DroitsRefuses(DroitsProductionCatalogue.Modifier));
        await RefusAsync("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.", () => entete.ModifierAsync(new EnteteDossierSaisie()));

        var creation = new CreationDossierViergeService(new CreationDossierViergeDb2(SansBase), new CreationDepuisDevisDb2(SansBase),
            new DroitsRefuses(DroitsProductionCatalogue.Creer), Substitute.For<ITiers>(), new Utilisateur());
        await RefusAsync("Vous n'êtes pas autorisé à créer des dossiers de fabrication.", () => creation.CreerAsync(null!));
    }
}
