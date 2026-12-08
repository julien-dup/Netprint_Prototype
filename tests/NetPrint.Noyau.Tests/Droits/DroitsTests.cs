using NetPrint.Noyau.Droits;
using NetPrint.Socle;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NetPrint.Socle.Modules;
using NSubstitute;

namespace NetPrint.Noyau.Tests.Droits;

public class DroitsTests
{
    private static readonly UtilisateurConnecte Dupont = new("DUPONT", 8, "Société 8", 0);

    // Classe plutôt que substitut : ExigerAsync est une méthode par défaut de l'interface
    private sealed class Courant(UtilisateurConnecte utilisateur) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(utilisateur);
    }

    private static Droit D(string code) => new(code, "Libellé " + code, "Groupe", new TraductionAncienne.ToujoursPermis());

    private readonly ISourceDroits _source = Substitute.For<ISourceDroits>();

    private ServiceDroits Service(UtilisateurConnecte? utilisateur = null)
    {
        var module = new DescriptionModule("a", "A", "/a", "x", 1, typeof(DroitsTests).Assembly, Droits: [D("a.x"), D("a.y")]);
        return new ServiceDroits(new Courant(utilisateur ?? Dupont), new CatalogueDroits([module]), _source);
    }

    private void Permis(string code, bool permis) =>
        _source.PeutAsync(Dupont, Arg.Is<Droit>(d => d.Code == code), Arg.Any<CancellationToken>()).Returns(permis);

    [Fact]
    public async Task Peut_suit_la_source()
    {
        Permis("a.x", true);
        Permis("a.y", false);
        var droits = Service();
        Assert.True(await droits.PeutAsync("a.x"));
        Assert.False(await droits.PeutAsync("a.y"));
    }

    [Fact]
    public async Task Exiger_refuse_avec_le_libelle_du_droit()
    {
        Permis("a.x", false);
        var e = await Assert.ThrowsAsync<AccesRefuseException>(() => Service().ExigerAsync("a.x"));
        Assert.Equal("Vous n'êtes pas autorisé : Libellé a.x.", e.Message);
    }

    [Fact]
    public async Task Exiger_refuse_avec_le_message_donne()
    {
        Permis("a.x", false);
        var e = await Assert.ThrowsAsync<AccesRefuseException>(() => Service().ExigerAsync("a.x", "Pas pour vous."));
        Assert.Equal("Pas pour vous.", e.Message);
    }

    [Fact]
    public async Task Exiger_laisse_passer_un_droit_permis()
    {
        Permis("a.x", true);
        await Service().ExigerAsync("a.x");
    }

    [Fact]
    public async Task Droits_ne_rend_que_les_droits_permis()
    {
        Permis("a.x", true);
        Permis("a.y", false);
        var permis = await Service().DroitsAsync(["a.x", "a.y"]);
        Assert.Equal(["a.x"], permis);
    }

    [Fact]
    public async Task Portee_vient_de_la_source()
    {
        _source.PorteeAsync(Dupont, Arg.Is<Droit>(d => d.Code == "a.x"), Arg.Any<CancellationToken>()).Returns(new Portee(true, 7));
        Assert.Equal(new Portee(true, 7), await Service().PorteeAsync("a.x"));
    }

    [Fact]
    public async Task Droit_inconnu_leve()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().PeutAsync("a.z"));
    }

    [Fact]
    public async Task DroitsAsync_avec_un_code_inconnu_leve() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().DroitsAsync(["a.x", "a.z"]));

    [Fact]
    public async Task Exiger_propage_NotSupportedException_d_un_droit_Atelier()
    {
        var module = new DescriptionModule("a", "A", "/a", "x", 1, typeof(DroitsTests).Assembly,
            Droits: [new Droit("a.auto", "Auto", "G", new TraductionAncienne.Atelier("AUTO_X"))]);
        var source = new SourceDroitsAncienne(Substitute.For<NetPrint.Noyau.Utilisateurs.IDroitsProgrammes>(), Substitute.For<IPorteeAncienne>());
        var droits = new ServiceDroits(new Courant(Dupont), new CatalogueDroits([module]), source);
        await Assert.ThrowsAsync<NotSupportedException>(() => droits.ExigerAsync("a.auto"));
    }

    [Fact]
    public async Task Personne_de_connecte_leve_UnauthorizedAccessException()
    {
        var droits = Service(UtilisateurConnecte.Anonyme);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => droits.PeutAsync("a.x"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => droits.ExigerAsync("a.x"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => droits.DroitsAsync(["a.x"]));
    }
}
