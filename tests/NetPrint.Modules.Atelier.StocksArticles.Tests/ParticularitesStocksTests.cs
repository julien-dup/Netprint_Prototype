using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Particularités des versions de la famille (lot PET1, analyse PETREL § 5) : résolues d'après la version de la session, telles
// que la famille les enregistre (AddFamilleStocksArticles)
public class ParticularitesStocksTests
{
    private sealed class Courante(VersionAtelier? version) : IVersionCourante
    {
        public Task<VersionAtelier?> LireAsync(CancellationToken ct = default) => Task.FromResult(version);
        public Task<IReadOnlyList<VersionAtelier>> AutoriseesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<VersionAtelier>>(version is null ? [] : [version]);
        public VersionAtelier? Chargee => version;
    }

    private static IParticularitesStocks Resoudre(VersionAtelier? version)
    {
        var services = new ServiceCollection();
        services.AddFamilleStocksArticles();
        services.AddScoped<IVersionCourante>(_ => new Courante(version));
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IParticularitesStocks>();
    }

    [Fact]
    public void StocksArticles_garde_les_regles_de_la_famille()
    {
        var p = Resoudre(VersionsStocksArticles.StocksArticles);
        Assert.Equal((100, "DOS159NAV", false, true, false),
            (p.MaximumUnites, p.ProgrammeEtiquetteSscc, p.OprParCommande, p.CommentairesOprEnPrepa, p.CommentairesOprSurLignes));
        Assert.Equal((false, false, false), (p.TypesCarton, p.EtiquetteRefClient, p.ClotureOpr));
    }

    [Fact]
    public void Petrel_a_ses_propres_regles()
    {
        var p = Resoudre(VersionsStocksArticles.Petrel);
        Assert.Equal((160, "DOS155NAV", true, false, true),
            (p.MaximumUnites, p.ProgrammeEtiquetteSscc, p.OprParCommande, p.CommentairesOprEnPrepa, p.CommentairesOprSurLignes));
        Assert.Equal((true, true, true), (p.TypesCarton, p.EtiquetteRefClient, p.ClotureOpr));
    }

    [Fact]
    public void Sans_version_les_regles_de_la_famille() => Assert.Equal(100, Resoudre(null).MaximumUnites);
}
