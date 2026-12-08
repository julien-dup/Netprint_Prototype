using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.StocksArticles.Donnees;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles;

// Famille « Stocks articles » de la tablette (reprise de StocksArticles, 08/12/2026 ; analyse
// docs/atelier/stocks-articles/analyse.md). Branchement dans NetPrint.Web, après le socle (AtelierModule) :
// builder.Services.AddFamilleStocksArticles(); app.MapFamilleStocksArticles();
// Versions de la famille : STOCKSARTICLES (société 8) ; PET viendra s'y ajouter.
public static class StocksArticlesModule
{
    public static IServiceCollection AddFamilleStocksArticles(this IServiceCollection services)
    {
        services.AddScoped<StocksArticlesDb2>();
        services.AddVersionAtelier(VersionsStocksArticles.StocksArticles, StocksArticlesDb2.ColonnesDroits);
        return services;
    }

    // API de la famille (/api/atelier/stocks-articles/…), réservée aux sessions dont la version appartient à la famille ;
    // les fonctions arrivent avec les lots SA1 (consultations) à SA6
    public static IEndpointRouteBuilder MapFamilleStocksArticles(this IEndpointRouteBuilder app)
    {
        var api = app.MapApiAtelier().MapGroup("/stocks-articles").ExigerFamille(VersionsStocksArticles.Famille);
        _ = api;
        return app;
    }
}
