using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests;

// Revérification d'une session Entra ID (spec 2026-12-04, § 5.3) : organisation active, même profil pour la société,
// profil toujours déclaré et autorisé ; une panne de lecture lève une exception (la session est alors conservée).
public class ControleSessionEntraTests
{
    private const string Tenant = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Objet = "7c9e6679-7425-40de-944b-e07fc1f90ae7";
    private static readonly IdentiteEntra Identite = new(Tenant, Objet, "");

    private readonly ICorrespondancesEntra correspondances = Substitute.For<ICorrespondancesEntra>();
    private readonly IUtilisateurs utilisateurs = Substitute.For<IUtilisateurs>();
    private readonly ISocietes societes = Substitute.For<ISocietes>();
    private readonly IDroitsSocietes droits = Substitute.For<IDroitsSocietes>();

    public ControleSessionEntraTests()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns(new OrganisationEntra(Tenant, "Essai", true));
        correspondances.LignesAsync(Tenant, Objet, Arg.Any<CancellationToken>()).Returns(Lignes((8, "JEAN")));
        utilisateurs.ExisteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        societes.LireNomAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => $"SOCIÉTÉ {c.Arg<int>()}");
        droits.ProfilAutoriseAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private static IReadOnlyList<CorrespondanceEntra> Lignes(params (int Societe, string Profil)[] lignes) =>
        lignes.Select(l => new CorrespondanceEntra(Tenant, Objet, l.Societe, l.Profil, "Jean", DateTime.Now, "ADMIN", null)).ToList();

    private ControleSessionEntra Controle() =>
        new(correspondances, new ControleAcces(utilisateurs, societes, droits, NullLogger<ControleAcces>.Instance));

    [Fact]
    public async Task Revalidation_refuse_si_organisation_inactive()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns(new OrganisationEntra(Tenant, "Essai", false));
        Assert.False(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_refuse_si_organisation_retiree()
    {
        correspondances.OrganisationAsync(Tenant, Arg.Any<CancellationToken>()).Returns((OrganisationEntra?)null);
        Assert.False(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_refuse_si_correspondance_supprimee()
    {
        correspondances.LignesAsync(Tenant, Objet, Arg.Any<CancellationToken>()).Returns(Lignes());
        Assert.False(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_refuse_si_profil_change()
    {
        correspondances.LignesAsync(Tenant, Objet, Arg.Any<CancellationToken>()).Returns(Lignes((8, "AUTRE")));
        Assert.False(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_refuse_si_societe_interdite()
    {
        droits.ProfilAutoriseAsync(8, "JEAN", Arg.Any<CancellationToken>()).Returns(false);
        Assert.False(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_refuse_si_profil_non_declare()
    {
        utilisateurs.ExisteAsync("JEAN", Arg.Any<CancellationToken>()).Returns(false);
        Assert.False(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_accepte_sinon()
    {
        Assert.True(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Revalidation_accepte_via_la_ligne_toutes_les_societes()
    {
        correspondances.LignesAsync(Tenant, Objet, Arg.Any<CancellationToken>()).Returns(Lignes((0, "JEAN")));
        Assert.True(await Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }

    [Fact]
    public async Task Panne_de_lecture_leve_une_exception_et_ne_refuse_pas()
    {
        societes.LireNomAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns<string?>(_ => throw new InvalidOperationException("DB2 injoignable"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Controle().ToujoursAutoriseeAsync(Identite, "JEAN", 8));
    }
}
