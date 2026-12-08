using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests;

// Ouverture de session par Microsoft Entra ID (spec 2026-12-04, § 5.1 et § 5.3) : organisation, correspondances,
// choix de la société et contrôles communs (AI00F, société, PRT000P1 « STEssss »).
public class ConnexionEntraServiceTests
{
    private const string Tenant = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Objet = "7c9e6679-7425-40de-944b-e07fc1f90ae7";
    private static readonly IdentiteEntra Identite = new(Tenant, Objet, "Jean Essai");

    private readonly ICorrespondancesEntra correspondances = Substitute.For<ICorrespondancesEntra>();
    private readonly IUtilisateurs utilisateurs = Substitute.For<IUtilisateurs>();
    private readonly ISocietes societes = Substitute.For<ISocietes>();
    private readonly IDroitsSocietes droits = Substitute.For<IDroitsSocietes>();

    public ConnexionEntraServiceTests()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns(new OrganisationEntra(Tenant, "Essai", true));
        utilisateurs.ExisteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        societes.LireNomAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => $"SOCIÉTÉ {c.Arg<int>()}");
        societes.ListerAsync(Arg.Any<CancellationToken>()).Returns([(8, "SOCIÉTÉ 8"), (9, "SOCIÉTÉ 9"), (25, "SOCIÉTÉ 25"), (31, "SOCIÉTÉ 31")]);
    }

    private ConnexionEntraService Service() =>
        new(correspondances, new ControleAcces(utilisateurs, societes, droits, NullLogger<ControleAcces>.Instance), societes, droits,
            new ReglagesEntra(ModeConnexion.Mixte, "client", ReglagesEntra.RevalidationParDefaut));

    private void Lignes(params (int Societe, string Profil)[] lignes) =>
        correspondances.LignesAsync(Tenant, Objet, Arg.Any<CancellationToken>()).Returns(
            lignes.Select(l => new CorrespondanceEntra(Tenant, Objet, l.Societe, l.Profil, "Jean Essai", DateTime.Now, "ADMIN", null)).ToList());

    private void Autorise(string profil, params int[] societesAutorisees)
    {
        foreach (var s in societesAutorisees)
            droits.ProfilAutoriseAsync(s, profil, Arg.Any<CancellationToken>()).Returns(true);
    }

    [Fact]
    public async Task Organisation_absente_refusee()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns((OrganisationEntra?)null);
        var r = Assert.IsType<PreparationConnexionEntra.Refus>(await Service().PreparerAsync(Identite, null));
        Assert.Contains("organisation", r.Message);
    }

    [Fact]
    public async Task Organisation_inactive_refusee()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns(new OrganisationEntra(Tenant, "Essai", false));
        Lignes((8, "A"));
        Autorise("A", 8);
        Assert.IsType<PreparationConnexionEntra.Refus>(await Service().PreparerAsync(Identite, null));
        Assert.NotNull((await Service().OuvrirAsync(Identite, 8)).Erreur);
    }

    [Fact]
    public async Task Sans_correspondance_message_avec_objectId()
    {
        Lignes();
        var r = Assert.IsType<PreparationConnexionEntra.Refus>(await Service().PreparerAsync(Identite, null));
        Assert.Contains(Objet, r.Message);
        Assert.Contains("administrateur", r.Message);
    }

    [Fact]
    public async Task Choix_des_societes()
    {
        Lignes((8, "A"), (0, "B"));
        Autorise("A", 8);
        Autorise("B", 8, 9, 31);   // pas 25
        var r = Assert.IsType<PreparationConnexionEntra.ChoixSociete>(await Service().PreparerAsync(Identite, 31));
        Assert.Equal([8, 9, 31], r.Societes.Select(s => s.Societe));
        Assert.Equal("SOCIÉTÉ 9", r.Societes[1].Nom);
        Assert.Equal(31, r.Proposee);
        // La société 8 passe par la ligne A (la ligne « toutes » ne s'applique qu'aux autres sociétés)
        await droits.Received().ProfilAutoriseAsync(8, "A", Arg.Any<CancellationToken>());
        await droits.DidNotReceive().ProfilAutoriseAsync(8, "B", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Choix_des_societes_derniere_hors_liste_non_proposee()
    {
        Lignes((8, "A"), (9, "A"));
        Autorise("A", 8, 9);
        var r = Assert.IsType<PreparationConnexionEntra.ChoixSociete>(await Service().PreparerAsync(Identite, 31));
        Assert.Null(r.Proposee);
    }

    [Fact]
    public async Task Choix_sans_societe_autorisee_refuse()
    {
        Lignes((8, "A"));
        var r = Assert.IsType<PreparationConnexionEntra.Refus>(await Service().PreparerAsync(Identite, null));
        Assert.Contains("pas autorisé sur la société 8", r.Message);
    }

    [Fact]
    public async Task Ouvrir_profil_resolu_et_controle()
    {
        Lignes((8, "A"), (0, "B"));
        Autorise("A", 8);
        var (erreur, u) = await Service().OuvrirAsync(Identite, 8);
        Assert.Null(erreur);
        Assert.Equal(new UtilisateurConnecte("A", 8, "SOCIÉTÉ 8", 0), u);
        await utilisateurs.Received().ExisteAsync("A", Arg.Any<CancellationToken>());
        await droits.Received().ProfilAutoriseAsync(8, "A", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ouvrir_profil_retire_d_AI00F_refuse()
    {
        Lignes((8, "A"));
        Autorise("A", 8);
        utilisateurs.ExisteAsync("A", Arg.Any<CancellationToken>()).Returns(false);
        var (erreur, u) = await Service().OuvrirAsync(Identite, 8);
        Assert.Contains("pas déclaré dans NetPrint", erreur);
        Assert.Null(u);
    }

    [Fact]
    public async Task Ouvrir_societe_sans_ligne_refusee()
    {
        Lignes((8, "A"));
        Autorise("A", 8, 31);
        var (erreur, u) = await Service().OuvrirAsync(Identite, 31);
        Assert.NotNull(erreur);
        Assert.Null(u);
        await droits.DidNotReceive().ProfilAutoriseAsync(31, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Changer_de_societe_change_de_profil()
    {
        Lignes((8, "A"), (31, "B"));
        Autorise("A", 8);
        Autorise("B", 31);
        var (erreur, u) = await Service().OuvrirAsync(Identite, 31);
        Assert.Null(erreur);
        Assert.Equal("B", u!.Profil);
        Assert.Equal(31, u.Societe);
    }

    // Aller-retour vers Microsoft avec une session déjà ouverte (consentement de l'annuaire) : pas de nouveau choix de société
    // si la session est celle de la même identité, sur une société toujours accessible avec le même profil
    private static readonly PreparationConnexionEntra.ChoixSociete Choix8et31 = new([(8, "SOCIÉTÉ 8"), (31, "SOCIÉTÉ 31")], null);

    [Fact]
    public async Task Session_en_cours_meme_identite_meme_profil_valable()
    {
        Lignes((8, "A"), (31, "B"));
        Autorise("A", 8);
        Assert.True(await Service().SessionEnCoursValableAsync(Identite, Identite with { Nom = "" },
            new UtilisateurConnecte("A", 8, "SOCIÉTÉ 8", 411000), Choix8et31));
    }

    [Fact]
    public async Task Session_en_cours_autre_utilisateur_ou_sans_identite_non_valable()
    {
        Lignes((8, "A"));
        Autorise("A", 8);
        var session = new UtilisateurConnecte("A", 8, "SOCIÉTÉ 8", 411000);
        Assert.False(await Service().SessionEnCoursValableAsync(Identite, null, session, Choix8et31));   // session IBM i
        Assert.False(await Service().SessionEnCoursValableAsync(Identite,
            new IdentiteEntra(Tenant, "11111111-2222-4333-8444-555555555555", ""), session, Choix8et31));
        Assert.False(await Service().SessionEnCoursValableAsync(Identite, Identite, UtilisateurConnecte.Anonyme, Choix8et31));
        await correspondances.DidNotReceive().LignesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Session_en_cours_societe_plus_accessible_non_valable()
    {
        Lignes((8, "A"), (9, "A"));
        Autorise("A", 8, 9);
        Assert.False(await Service().SessionEnCoursValableAsync(Identite, Identite,
            new UtilisateurConnecte("A", 9, "SOCIÉTÉ 9", 411000), Choix8et31));
    }

    [Fact]
    public async Task Session_en_cours_profil_change_non_valable()
    {
        Lignes((8, "C"));   // la correspondance mène maintenant au profil C
        Autorise("C", 8);
        Assert.False(await Service().SessionEnCoursValableAsync(Identite, Identite,
            new UtilisateurConnecte("A", 8, "SOCIÉTÉ 8", 411000), Choix8et31));
    }

    [Fact]
    public async Task Utilisation_marquee_sur_la_ligne_employee()
    {
        Lignes((8, "A"), (0, "B"));
        await Service().MarquerUtilisationAsync(Identite, 8);
        await Service().MarquerUtilisationAsync(Identite, 31);   // via la ligne « toutes les autres sociétés »
        await correspondances.Received().MarquerUtilisationAsync(Tenant, Objet, 8, Arg.Any<CancellationToken>());
        await correspondances.Received().MarquerUtilisationAsync(Tenant, Objet, ResolutionProfil.ToutesSocietes, Arg.Any<CancellationToken>());
        await correspondances.DidNotReceive().MarquerUtilisationAsync(Tenant, Objet, 31, Arg.Any<CancellationToken>());
    }
}
