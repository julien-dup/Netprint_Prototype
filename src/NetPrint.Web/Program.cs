using System.Globalization;
using NetPrint.Modules.Atelier;
using NetPrint.Modules.Atelier.ProduitsFinis;
using NetPrint.Modules.Atelier.StocksArticles;
using NetPrint.Modules.Facturation;
using NetPrint.Modules.Logistique;
using NetPrint.Modules.Production;
using NetPrint.Modules.SortiesFabrication;
using NetPrint.Modules.Ventes;
using NetPrint.Noyau;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Web.Composants;
using NetPrint.Web.Commun;
using NetPrint.Web.Compte;

// Dates, nombres et montants au format français partout (écrans, PDF, API)
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("fr-FR");

var builder = WebApplication.CreateBuilder(args);

// ---------- Interface : Blazor (Interactive Server), style de la charte NetPrint ----------
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();   // tablette d'atelier « Produits finis » : client WebAssembly (03/12, 07/12/2026)
builder.Services.AddInterfaceNetPrint();   // dialogues, notifications
builder.Services.AddScoped<NetPrint.Socle.Modules.ModulesOuverts>();   // bandeau « Modules ouverts » (session)
builder.Services.AddScoped<ModulesAutorises>();   // modules du menu selon les droits PRT000P1 (27/11)

// ---------- Socle (session, utilisateur courant) et Noyau ----------
builder.AjouterSocle();
builder.Services.AddNoyau();
// Droits:Modele lu avant Build(), comme ReglagesEntra : une valeur refusée arrête le démarrage avant tout service de fond
// (FileTravaux, JournalIncidents). Le catalogue des droits est validé ensuite par le service hébergé ValidationReglagesDroits.
NetPrint.Noyau.Droits.ReglagesDroits.Lire(builder.Configuration);
builder.Services.AddLimiteConnexion(builder.Configuration);   // essais de mot de passe par minute et par adresse IP : 5 par défaut, configurable (audit M7)

// ---------- Modules : une ligne par module ----------
builder.Services.AddModuleVentes();
builder.Services.AddModuleProduction();
builder.Services.AddModuleLogistique();
builder.Services.AddModuleFacturation();
builder.Services.AddModuleSortiesFabrication();
builder.Services.AddModuleAtelier();         // socle de la tablette d'atelier (08/12/2026)
builder.Services.AddFamilleProduitsFinis();
builder.Services.AddFamilleStocksArticles(); // tablette « Stocks articles » (08/12/2026) : version STOCKSARTICLES  // tablette « Produits finis » (07/12/2026) : version PPG

// Écrans à identifiant (adresses protégées par jeton, 27/11) : ceux de NetPrint.Web et des modules
builder.Services.AddSingleton(sp => new TableRoutes(
    [typeof(Program).Assembly, .. sp.GetServices<DescriptionModule>().Select(m => m.Assemblage)]));

var app = builder.Build();

if (app.Environment.IsDevelopment()) app.UseWebAssemblyDebugging();

// Limite de connexion : valeur effective visible au démarrage (avertissement si la configuration est invalide)
app.Logger.LogInformation("Limite de connexion : {Essais} essais par minute et par adresse",
    LimiteConnexion.LireEssais(app.Configuration, app.Logger));

// Mode Mixte en production : toléré pendant le déploiement, mais le mot de passe reste une porte ouverte
if (!app.Environment.IsDevelopment() && app.Services.GetRequiredService<ReglagesEntra>().Mode == NetPrint.Socle.Session.ModeConnexion.Mixte)
    app.Logger.LogWarning("Mode Mixte en production : la connexion par mot de passe reste ouverte");

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/erreur", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseAuthentication();
// Adresses protégées (27/11) : « api/j/<jeton> » déchiffré, adresses claires à identifiant redirigées ou refusées.
// Contient l'UseRouting (la réécriture de l'API doit le précéder).
app.UseAdressesProtegees();
// Tablette d'atelier (03/12/2026) : une session d'atelier ne voit que les fonctions de la tablette (jetons déjà déchiffrés)
app.UseRestrictionAtelier();
// Version de tablette de la session lue en tête des appels à l'API de l'atelier (opérations propres à une version)
app.UseVersionAtelier();
app.UseAuthorization();
app.UseRateLimiter();   // après le routage : la stratégie « connexion » est portée par les points d'entrée
app.UseAntiforgery();

app.MapStaticAssets();

// Connexion / déconnexion (formulaires postés)
app.MapEndpointsCompte();
app.MapEndpointsEntra();     // connexion par Microsoft Entra ID (modes Mixte et Entra seulement)
app.MapEndpointsAtelier();   // connexion de l'opérateur sur la tablette d'atelier

// API des modules : une ligne par module
app.MapModuleVentes();
app.MapModuleLogistique();
app.MapModuleFacturation();
app.MapModuleProduction();
app.MapModuleAtelier();
app.MapFamilleProduitsFinis();
app.MapFamilleStocksArticles();

// Écrans : ceux de NetPrint.Web + ceux de chaque module (trouvés via leur DescriptionModule)
var assemblagesModules = app.Services.GetServices<DescriptionModule>()
    .Select(m => m.Assemblage).Distinct().ToArray();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies([.. assemblagesModules,
        // Tablette d'atelier : coque WebAssembly et écrans de chaque famille
        typeof(NetPrint.Modules.Atelier.Client.RoutesAtelier).Assembly,
        typeof(NetPrint.Modules.Atelier.ProduitsFinis.Client.ServicesProduitsFinis).Assembly,
        typeof(NetPrint.Modules.Atelier.StocksArticles.Client.ServicesStocksArticles).Assembly]);

app.Run();
