using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.ProduitsFinis.Client.Services;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Client;

// Services de la famille Produits finis sur la tablette, ajoutés par la coque (Program.cs de NetPrint.Modules.Atelier.Client)
public static class ServicesProduitsFinis
{
    public static IServiceCollection AjouterProduitsFinis(this IServiceCollection services)
    {
        services.AddScoped<IProduitsFinis, ProduitsFinisHttp>();
        services.AddScoped<IExpeditionCfp, ExpeditionCfpHttp>();
        return services;
    }
}
