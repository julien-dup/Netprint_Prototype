using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Tests;

// Opérations remplaçables par une version (conception § 6.3) : la version remplace l'implémentation de la famille, une
// autre version garde celle de la famille
public class OperationsAtelierTests
{
    public interface IOperation { string Nom { get; } }
    public sealed class Famille : IOperation { public string Nom => "famille"; }
    public sealed class VersionB : IOperation { public string Nom => "B"; }

    private sealed class Courante(VersionAtelier? version) : IVersionCourante
    {
        public Task<VersionAtelier?> LireAsync(CancellationToken ct = default) => Task.FromResult(version);
        public Task<IReadOnlyList<VersionAtelier>> AutoriseesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<VersionAtelier>>(version is null ? [] : [version]);
        public VersionAtelier? Chargee => version;
    }

    private static VersionAtelier Version(string code) => new(code, code, "F", "/atelier/" + code, []);

    private static IOperation Resoudre(string? code, bool avecDefaut = true)
    {
        var services = new ServiceCollection();
        services.AddScoped<IVersionCourante>(_ => new Courante(code is null ? null : Version(code)));
        if (avecDefaut) services.AddOperationAtelier<IOperation, Famille>();
        else services.AddOperationAtelier<IOperation>();
        services.AddKeyedScoped<IOperation, VersionB>("B");
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IOperation>();
    }

    [Fact]
    public void Sans_version_la_famille_repond() => Assert.Equal("famille", Resoudre(null).Nom);

    [Fact]
    public void L_implementation_de_la_version_remplace_celle_de_la_famille() => Assert.Equal("B", Resoudre("B").Nom);

    [Fact]
    public void Une_autre_version_garde_l_implementation_de_la_famille() => Assert.Equal("famille", Resoudre("A").Nom);

    [Fact]
    public void Sans_defaut_et_sans_implementation_de_la_version_erreur_explicite()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Resoudre("A", avecDefaut: false));
        Assert.Contains("version A", ex.Message);
    }

    [Fact]
    public void Une_version_declaree_deux_fois_est_refusee() =>
        Assert.Throws<InvalidOperationException>(() => new VersionsDeclarees(
            [new VersionDeclaree(Version("A"), new Dictionary<string, string>()), new VersionDeclaree(Version("a"), new Dictionary<string, string>())]));

    [Fact]
    public void Un_droit_lie_a_deux_colonnes_est_refuse() =>
        Assert.Throws<InvalidOperationException>(() => new VersionsDeclarees(
            [new VersionDeclaree(Version("A"), new Dictionary<string, string> { ["d"] = "AUTO_X" }),
             new VersionDeclaree(Version("B"), new Dictionary<string, string> { ["d"] = "AUTO_Y" })]));
}
