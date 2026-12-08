using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using NetPrint.Modules.Atelier.Client.Services;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Client;
using NetPrint.Modules.Atelier.StocksArticles.Client;

// Démarrage de la coque WebAssembly de la tablette d'atelier (toutes versions). Le composant racine (RoutesAtelier) est rendu par l'App.razor
// de NetPrint.Web pour les adresses /atelier : rien à déclarer ici que les services du navigateur.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("fr-FR");

var builder = WebAssemblyHostBuilder.CreateDefault(args);

// Appels à l'API du module, même origine : le navigateur joint le cookie de session (NetPrint.Session)
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
// Session (socle), puis les services de chaque famille
builder.Services.AddScoped<IAtelier, AtelierHttp>();
builder.Services.AjouterProduitsFinis();
builder.Services.AjouterStocksArticles();

await builder.Build().RunAsync();
