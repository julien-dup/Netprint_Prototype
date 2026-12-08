using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests;

// Écran d'administration des connexions Microsoft (spec 2026-12-04, § 5.5) : accès par PRTENTRA avec refus par défaut,
// contrôles de saisie avant toute écriture, droits résultants (sociétés, familles MCP à refus par défaut).
public class AdministrationEntraServiceTests
{
    private const string Tenant = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Objet = "7c9e6679-7425-40de-944b-e07fc1f90ae7";
    private const string Admin = "ADMIN";

    private readonly ICorrespondancesEntra correspondances = Substitute.For<ICorrespondancesEntra>();
    private readonly IDroitsProgrammes droitsProgrammes = Substitute.For<IDroitsProgrammes>();
    private readonly IUtilisateurs utilisateurs = Substitute.For<IUtilisateurs>();
    private readonly IUtilisateurCourant courant = Substitute.For<IUtilisateurCourant>();
    private readonly ISocietes societes = Substitute.For<ISocietes>();
    private readonly IDroitsSocietes droitsSocietes = Substitute.For<IDroitsSocietes>();

    public AdministrationEntraServiceTests()
    {
        courant.LireAsync().Returns(new UtilisateurConnecte(Admin, 8, "SOCIÉTÉ 8", 411000));
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns(new OrganisationEntra(Tenant, "Essai", true));
        utilisateurs.ExisteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        societes.LireNomAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => $"SOCIÉTÉ {c.Arg<int>()}");
        societes.ListerAsync(Arg.Any<CancellationToken>()).Returns([(8, "SOCIÉTÉ 8"), (9, "SOCIÉTÉ 9"), (25, "SOCIÉTÉ 25")]);
        droitsSocietes.ProfilAutoriseAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        correspondances.AjouterAsync(default!, default!, default).ReturnsForAnyArgs((string?)null);   // NSubstitute rendrait ""
        correspondances.ModifierAsync(default!, default, default!, default!, default).ReturnsForAnyArgs((string?)null);
        Administration(new OptionsProgramme(["", "", "", "", "", "", "", ""]));
    }

    private void Administration(OptionsProgramme? options) =>
        droitsProgrammes.LireExplicitesAsync(FamillesMcp.ProgrammeAdministration, Admin, Arg.Any<CancellationToken>()).Returns(options);

    // Le vrai service de droits sur la source ancienne : PRTENTRA lu par IDroitsProgrammes, comme en production
    private IDroits Droits() => new ServiceDroits(new CourantReel(courant), new CatalogueDroits([]),
        new SourceDroitsAncienne(droitsProgrammes, Substitute.For<IPorteeAncienne>()));

    // Le substitut NSubstitute n'exécute pas ExigerAsync (méthode d'interface par défaut) : on la rétablit
    private sealed class CourantReel(IUtilisateurCourant courant) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => courant.LireAsync();
    }

    private AdministrationEntraService Service() =>
        new(correspondances, droitsProgrammes, Droits(), utilisateurs, courant, societes,
            new ControleAcces(utilisateurs, societes, droitsSocietes, NullLogger<ControleAcces>.Instance));

    [Fact]
    public async Task Sans_ligne_PRTENTRA_refuse()
    {
        Administration(null);
        var service = Service();
        Assert.False(await service.AutoriseAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AjouterAsync(Tenant, Objet, "Jean", 8, "A"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SupprimerAsync(
            new CorrespondanceEntra(Tenant, Objet, 8, "A", "Jean", DateTime.Now, Admin, null)));
        await correspondances.DidNotReceiveWithAnyArgs().AjouterAsync(default!, default!, default);
        await correspondances.DidNotReceiveWithAnyArgs().SupprimerAsync(default!, default!, default);
    }

    [Fact]
    public async Task Ligne_PRTENTRA_a_etoiles_refuse()
    {
        Administration(new OptionsProgramme(["**", "", "", "", "", "", "", ""]));
        var service = Service();
        Assert.False(await service.AutoriseAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EnregistrerOrganisationAsync(new OrganisationEntra(Tenant, "X", true)));
    }

    [Fact]
    public async Task Ligne_PRTENTRA_sans_etoiles_autorise()
    {
        Assert.True(await Service().AutoriseAsync());
    }

    [Fact]
    public async Task Personne_de_connecte_refuse_sans_lever()
    {
        courant.LireAsync().Returns(UtilisateurConnecte.Anonyme);
        var service = Service();
        Assert.False(await service.AutoriseAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.OrganisationsAsync());
    }

    [Fact]
    public async Task Ajouter_profil_absent_d_AI00F_refuse()
    {
        utilisateurs.ExisteAsync("ZZINCONNU", Arg.Any<CancellationToken>()).Returns(false);
        var erreur = await Service().AjouterAsync(Tenant, Objet, "Jean", 8, "zzinconnu");
        Assert.Contains("Profil inconnu", erreur);
        await correspondances.DidNotReceiveWithAnyArgs().AjouterAsync(default!, default!, default);
    }

    [Fact]
    public async Task Ajouter_normalise_les_guid()
    {
        Assert.Null(await Service().AjouterAsync(" " + Tenant.ToUpperInvariant(), Objet.ToUpperInvariant() + " ", " Jean Essai ", 8, " a "));
        await correspondances.Received().AjouterAsync(
            Arg.Is<CorrespondanceEntra>(c => c.Tenant == Tenant && c.Objet == Objet && c.Societe == 8 && c.Profil == "A" && c.NomUtilisateur == "Jean Essai"),
            Admin, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ajouter_saisie_invalide_message_sans_ecriture()
    {
        var erreur = await Service().AjouterAsync("pas-un-guid", Objet, "Jean", 8, "A");
        Assert.Contains("GUID", erreur);
        await correspondances.DidNotReceiveWithAnyArgs().AjouterAsync(default!, default!, default);
    }

    [Fact]
    public async Task Ajouter_organisation_inconnue_refuse()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns((OrganisationEntra?)null);
        Assert.Equal("Organisation inconnue : ajoutez-la d'abord dans l'onglet Organisations.",
            await Service().AjouterAsync(Tenant, Objet, "Jean", 8, "A"));
        await correspondances.DidNotReceiveWithAnyArgs().AjouterAsync(default!, default!, default);
    }

    [Fact]
    public async Task Modifier_profil_absent_d_AI00F_refuse()
    {
        utilisateurs.ExisteAsync("ZZ", Arg.Any<CancellationToken>()).Returns(false);
        var avant = new CorrespondanceEntra(Tenant, Objet, 8, "A", "Jean", DateTime.Now, Admin, null);
        Assert.Contains("Profil inconnu", await Service().ModifierAsync(avant, 9, "zz"));
        await correspondances.DidNotReceiveWithAnyArgs().ModifierAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Organisation_nom_obligatoire()
    {
        Assert.NotNull(await Service().EnregistrerOrganisationAsync(new OrganisationEntra(Tenant, " ", true)));
        await correspondances.DidNotReceiveWithAnyArgs().EnregistrerOrganisationAsync(default!, default!, default);
        Assert.Null(await Service().EnregistrerOrganisationAsync(new OrganisationEntra(Tenant.ToUpperInvariant(), " Essai ", false)));
        await correspondances.Received().EnregistrerOrganisationAsync(new OrganisationEntra(Tenant, "Essai", false), Admin, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Droits_familles_sans_ligne_affichees_refusees()
    {
        var ligne = new CorrespondanceEntra(Tenant, Objet, 0, "B", "Jean", DateTime.Now, Admin, null);
        correspondances.LignesAsync(Tenant, Objet, Arg.Any<CancellationToken>()).Returns(
            [new CorrespondanceEntra(Tenant, Objet, 9, "A", "Jean", DateTime.Now, Admin, null), ligne]);
        droitsSocietes.ProfilAutoriseAsync(25, "B", Arg.Any<CancellationToken>()).Returns(false);
        droitsProgrammes.LireExplicitesAsync("MCPCA", "B", Arg.Any<CancellationToken>()).Returns(new OptionsProgramme(["", "", "", "", "", "", "", ""]));

        var droits = await Service().DroitsAsync(ligne);

        // La ligne « toutes » vaut pour les sociétés sans ligne propre (pas 9), là où le profil est autorisé (pas 25)
        Assert.Equal([8], droits.Societes.Select(s => s.Societe));
        Assert.Equal(FamillesMcp.Toutes.Select(f => f.Programme), droits.FamillesMcp.Select(f => f.Programme));
        Assert.NotNull(droits.FamillesMcp.Single(f => f.Programme == "MCPCA").Options);
        Assert.Null(droits.FamillesMcp.Single(f => f.Programme == "MCPDEVIS").Options);
    }

    [Fact]
    public async Task Droits_organisation_desactivee_aucune_societe()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns(new OrganisationEntra(Tenant, "Essai", false));
        var droits = await Service().DroitsAsync(new CorrespondanceEntra(Tenant, Objet, 8, "A", "Jean", DateTime.Now, Admin, null));
        Assert.Empty(droits.Societes);
        Assert.Contains("désactivée", droits.Refus);
        Assert.Equal(FamillesMcp.Toutes.Count, droits.FamillesMcp.Count);
    }

    [Fact]
    public void Familles_mcp_du_plan()
    {
        Assert.Equal(["MCPCA", "MCPDEVIS", "MCPCDE", "MCPFACADE", "MCPPROD", "MCPACHAT", "MCPCLIENT"], FamillesMcp.Toutes.Select(f => f.Programme));
    }

    [Theory]
    [InlineData("DLP", "%DLP%")]
    [InlineData("10%", "%10\\%%")]
    [InlineData("A_B", "%A\\_B%")]
    [InlineData("C:\\X", "%C:\\\\X%")]
    public void Recherche_like_echappe_les_jokers(string saisie, string motif)
    {
        Assert.Equal(motif, CorrespondancesEntraDb2.Contient(saisie));
    }
}
