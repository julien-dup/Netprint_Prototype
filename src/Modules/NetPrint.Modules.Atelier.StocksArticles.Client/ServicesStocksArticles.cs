using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.StocksArticles.Client.Services;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Client;

// Services de la famille Stocks articles sur la tablette, ajoutés par la coque (Program.cs de NetPrint.Modules.Atelier.Client)
public static class ServicesStocksArticles
{
    public static IServiceCollection AjouterStocksArticles(this IServiceCollection services)
    {
        services.AddScoped<IStocksArticles, StocksArticlesHttp>();
        return services;
    }
}
