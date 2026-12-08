using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using NetPrint.Modules.Atelier.ProduitsFinis.Client.Services;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Démarrage du client WebAssembly de la tablette d'atelier. Le composant racine (RoutesAtelier) est rendu par l'App.razor
// de NetPrint.Web pour les adresses /atelier : rien à déclarer ici que les services du navigateur.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("fr-FR");

var builder = WebAssemblyHostBuilder.CreateDefault(args);

// Appels à l'API du module, même origine : le navigateur joint le cookie de session (NetPrint.Session)
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<AtelierHttp>();
builder.Services.AddScoped<IAtelier>(sp => sp.GetRequiredService<AtelierHttp>());
builder.Services.AddScoped<IProduitsFinis>(sp => sp.GetRequiredService<AtelierHttp>());

await builder.Build().RunAsync();
