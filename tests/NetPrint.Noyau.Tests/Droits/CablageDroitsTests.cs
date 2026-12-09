using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetPrint.Noyau.Droits;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Noyau.Tests.Droits;

// Câblage de AddNoyau : le démarrage est refusé par les réglages ou le catalogue, et le graphe d'injection de IDroits se résout
public class CablageDroitsTests
{
    private static ServiceProvider Fournisseur(string? modele, params DescriptionModule[] modules)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(modele is null ? [] : new Dictionary<string, string?> { ["Droits:Modele"] = modele })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton(Substitute.For<IHostEnvironment>());   // exigé par IDroitsProgrammes (mode démo)
        services.AddLogging();
        services.AddSingleton(Substitute.For<IUtilisateurCourant>());   // service du Socle, enregistré hors du Noyau
        foreach (var m in modules) services.AddSingleton(m);
        services.AddNoyau();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static Task Demarrer(ServiceProvider fournisseur) =>
        Task.WhenAll(fournisseur.GetServices<IHostedService>().Select(s => s.StartAsync(CancellationToken.None)));

    private static DescriptionModule Module(string droitAcces, params Droit[] droits) =>
        new("a", "A", "/a", "x", 1, typeof(CablageDroitsTests).Assembly, DroitAcces: droitAcces, Droits: droits);

    private static Droit D(string code) => new(code, "Libellé", "G", new TraductionAncienne.ToujoursPermis());

    [Fact]
    public async Task Modele_Nouveau_demarre_et_lit_les_droits_dans_le_nouveau_modele()
    {
        // Sans chaîne de connexion : pas de publication au démarrage, et aucune lecture de la base ici
        await using var fournisseur = Fournisseur("Nouveau", Module("a.acces", D("a.acces")));
        await Demarrer(fournisseur);

        await using var portee = fournisseur.CreateAsyncScope();
        Assert.IsType<NetPrint.Noyau.Droits.Nouveau.SourceDroitsNouvelleDb2>(portee.ServiceProvider.GetRequiredService<ISourceDroits>());
        Assert.NotNull(portee.ServiceProvider.GetRequiredService<IDroits>());
    }

    [Fact]
    public async Task Modele_Ancien_lit_les_droits_dans_l_ancien_systeme()
    {
        await using var fournisseur = Fournisseur("Ancien", Module("a.acces", D("a.acces")));
        await Demarrer(fournisseur);

        await using var portee = fournisseur.CreateAsyncScope();
        Assert.IsType<SourceDroitsAncienne>(portee.ServiceProvider.GetRequiredService<ISourceDroits>());
    }

    [Fact]
    public async Task Modele_inconnu_refuse_le_demarrage()
    {
        await using var fournisseur = Fournisseur("Autre");
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Demarrer(fournisseur));
        Assert.Equal("Droits:Modele inconnu : « Autre » (Ancien ou Nouveau).", e.Message);
    }

    [Fact]
    public async Task Droit_declare_deux_fois_refuse_le_demarrage()
    {
        await using var fournisseur = Fournisseur(null, Module("", D("a.x"), D("a.x")));
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Demarrer(fournisseur));
        Assert.Equal("Droit déclaré deux fois : « a.x ».", e.Message);
    }

    [Fact]
    public async Task Droit_d_acces_non_declare_refuse_le_demarrage()
    {
        await using var fournisseur = Fournisseur(null, Module("a.acces", D("a.x")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Demarrer(fournisseur));
    }

    [Fact]
    public async Task Modele_absent_demarre_et_IDroits_se_resout()
    {
        await using var fournisseur = Fournisseur(null, Module("a.acces", D("a.acces")));
        await Demarrer(fournisseur);

        await using var portee = fournisseur.CreateAsyncScope();
        Assert.NotNull(portee.ServiceProvider.GetRequiredService<IDroits>());
    }

    // Le droit sur une société traverse tout le câblage : IDroitsSocietes -> source des droits -> lecteur des sociétés.
    // Sans l'enregistrement du lecteur, le conteneur passerait null (paramètre facultatif) et toute connexion échouerait.
    // Mode démo sans chaîne de connexion : la réponse est « autorisée » sans toucher à la base.
    [Fact]
    public async Task Le_droit_sur_une_societe_se_resout_jusqu_au_lecteur_des_societes()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Authentification:ModeDemo"] = "true" }).Build();
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Development");
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton(env);
        services.AddLogging();
        services.AddSingleton(Substitute.For<IUtilisateurCourant>());
        services.AddNoyau();
        await using var fournisseur = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using var portee = fournisseur.CreateAsyncScope();
        var societes = portee.ServiceProvider.GetRequiredService<NetPrint.Noyau.Societes.IDroitsSocietes>();

        Assert.True(await societes.ProfilAutoriseAsync(8, "DUPONT"));
    }

    // Base injoignable au démarrage (chaîne de connexion inutilisable) : la mise d'accord de la table des droits MCP échoue,
    // le démarrage non, dans les deux positions
    [Theory]
    [InlineData("Nouveau")]
    [InlineData("Ancien")]
    public async Task Une_base_injoignable_n_empeche_pas_de_demarrer(string modele)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Droits:Modele"] = modele, ["ConnectionStrings:Db2"] = "Driver={Pilote qui n'existe pas};System=nulle-part",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddLogging();
        services.AddSingleton(Substitute.For<IUtilisateurCourant>());
        services.AddNoyau();
        await using var fournisseur = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await Demarrer(fournisseur);

        Assert.Equal(modele == "Nouveau", fournisseur.GetRequiredService<PositionDroits>().Nouveau);
    }
}
