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
    public async Task Modele_Nouveau_refuse_le_demarrage()
    {
        await using var fournisseur = Fournisseur("Nouveau");
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Demarrer(fournisseur));
        Assert.Equal("Droits:Modele = Nouveau : le nouveau modèle n'est pas encore disponible.", e.Message);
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
}
