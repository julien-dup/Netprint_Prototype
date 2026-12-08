using Microsoft.Extensions.DependencyInjection;

namespace NetPrint.Modules.Atelier.StocksArticles.Client;

// Services de la famille Stocks articles sur la tablette, ajoutés par la coque (Program.cs de NetPrint.Modules.Atelier.Client)
public static class ServicesStocksArticles
{
    public static IServiceCollection AjouterStocksArticles(this IServiceCollection services) => services;
}
