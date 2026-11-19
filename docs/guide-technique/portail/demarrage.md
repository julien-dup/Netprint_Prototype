# Le démarrage de l'application

Quand on appuie sur F5, Visual Studio lance `NetPrint.Web.exe`. Tout commence dans un seul fichier :
[`src/NetPrint.Web/Program.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web/Program.cs),
environ 70 lignes.

!!! tip "WinDev"
    C'est le **code d'initialisation du projet**. Il n'y a pas de fenêtre de démarrage : l'application démarre un serveur
    web, puis attend que des navigateurs se connectent.

`Program.cs` se lit en deux temps, séparés par `builder.Build()` :

```mermaid
flowchart LR
    A["1. Déclarer les services<br/>builder.Services.Add…"] --> B["builder.Build()"] --> C["2. Régler le traitement<br/>des requêtes<br/>app.Use… / app.Map…"] --> D["app.Run()<br/>attend les requêtes"]
```

## Avant tout : la culture française

```csharp
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("fr-FR");
```

Les dates, nombres et montants sont formatés en français partout (écrans, PDF, API), quel que soit le réglage du serveur.
`12345.5` s'affiche `12 345,50` avec le format `N2`.

## Temps 1 : déclarer les services

```csharp
var builder = WebApplication.CreateBuilder(args);
```

`builder` prépare l'application. Il lit aussi la **configuration**, dans cet ordre (le dernier l'emporte) :
`appsettings.json`, `appsettings.Development.json` (ou `.Production.json`), les *user secrets* en développement,
les variables d'environnement (sur IIS), la ligne de commande.

### L'interface

```csharp
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddInterfaceNetPrint();   // dialogues, notifications
builder.Services.AddScoped<NetPrint.Socle.Modules.ModulesOuverts>();   // bandeau « Modules ouverts » (session)
```

- `AddRazorComponents().AddInteractiveServerComponents()` : active Blazor en mode « Interactive Server »
  (voir [Blazor](../fondations/blazor.md)).
- `AddInterfaceNetPrint()` : `Dialogues`, `Notifications`, `FenetresChoix`, préférences des grilles, glossaire
  (voir [Web.Commun](../fondations/noyau-web-commun.md#webcommun-les-morceaux-decran-communs)).
- `ModulesOuverts` : la liste du bandeau de gauche, une par utilisateur (`Scoped`).

### Le Socle et le Noyau

```csharp
builder.AjouterSocle();
builder.Services.AddNoyau();
```

`AjouterSocle()` s'applique au `builder` entier (et non à `builder.Services`) parce qu'il a besoin de la configuration et
de l'environnement. Il branche, entre autres ([détail](../fondations/socle.md)) :

- l'**authentification par cookie** (`NetPrint.Session`, valable 10 heures, renouvelé tant qu'on travaille) ;
- `IUtilisateurCourant` et `IAuthentificateur` ;
- le plafond de connexions DB2 ;
- le journal des incidents et la file des travaux de fond.

`AddNoyau()` déclare les services métier partagés (sociétés, tiers, listes de choix…).

### Les modules : une ligne chacun

```csharp
builder.Services.AddModuleVentes();
builder.Services.AddModuleProduction();
builder.Services.AddModuleLogistique();
builder.Services.AddModuleFacturation();
```

Chaque `AddModuleXxx()` est écrit dans le module lui-même (`VentesModule.cs`, `ProductionModule.cs`…). Il déclare :

1. une ou plusieurs **`DescriptionModule`** (nom, adresse, icône, domaine) : c'est ce qui fait apparaître le module à
   l'accueil ;
2. ses **services** (`AddScoped<IConsultationDevis, ConsultationDevisService>()`…).

`Program.cs` ne connaît donc aucun écran ni aucun service d'un module : il sait seulement qu'il existe.

## `builder.Build()`

```csharp
var app = builder.Build();
```

À partir d'ici, la liste des services est figée. `app` est l'application prête à recevoir des requêtes.

## Temps 2 : le traitement des requêtes

Chaque requête du navigateur traverse une **chaîne de traitements**, dans l'ordre où ils sont écrits. L'ordre compte.

```csharp
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/erreur", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
```

| Ligne | Fait |
| --- | --- |
| `UseExceptionHandler("/erreur")` | hors développement : une erreur non gérée affiche la page `/erreur` (en développement, la page détaillée de .NET) |
| `UseHsts`, `UseHttpsRedirection` | force le HTTPS |
| `UseAuthentication` | lit le cookie `NetPrint.Session` et reconnaît l'utilisateur |
| `UseAuthorization` | applique les exigences de session des points d'entrée (`RequireAuthorization()` : une API sans session répond 401) ; pour les écrans, c'est `Routes.razor` qui renvoie vers `/connexion` |
| `UseAntiforgery` | contrôle le jeton anti-falsification des formulaires postés (connexion, déconnexion) |
| `MapStaticAssets` | sert les fichiers fixes : `app.css`, images, `.js` |

Ensuite, les **points d'entrée** :

```csharp
// Connexion / déconnexion (formulaires postés)
app.MapEndpointsCompte();

// API des modules : une ligne par module
app.MapModuleVentes();
app.MapModuleLogistique();
app.MapModuleFacturation();
app.MapModuleProduction();
```

- `MapEndpointsCompte()` : `/compte/connexion`, `/compte/deconnexion`, `/compte/parametres`
  (voir [Connexion et session](connexion-session.md)).
- `MapModuleXxx()` : les API du module, sous `/api/ventes/...` etc. Les écrans n'en ont pas besoin : ils appellent
  les services directement. Les API servent aux outils extérieurs (EDI, assistants), aux téléchargements de PDF…

Enfin, les **écrans** :

```csharp
var assemblagesModules = app.Services.GetServices<DescriptionModule>()
    .Select(m => m.Assemblage).Distinct().ToArray();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(assemblagesModules);

app.Run();
```

Les écrans des modules sont dans d'autres DLL (`NetPrint.Modules.Ventes.dll`…). Pour que leurs `@page` soient trouvés,
on donne à Blazor la liste des DLL des modules, lue dans les `DescriptionModule`. C'est pour cela qu'un nouveau module
n'a **rien à ajouter** ici pour ses écrans.

`app.Run()` démarre le serveur web et ne rend plus la main tant que l'application tourne.

!!! example "Point d'arrêt"
    Poser un point d'arrêt sur `var app = builder.Build();`, F5. Dans la fenêtre *Espion*, taper
    `builder.Services.Count` : on voit combien de services sont déclarés (plusieurs centaines, en comptant ceux de .NET). Puis F5 pour continuer : le navigateur
    s'ouvre.

## `App.razor` : le squelette HTML

[`App.razor`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web/Composants/App.razor) est la
page HTML commune à tous les écrans : `<head>`, la feuille de style `app.css`, le script `blazor.web.js`, et `<Routes>`
au milieu.

```csharp title="App.razor, bloc @code"
// Pages marquées [ExcludeFromInteractiveRouting] (connexion, erreur) : rendu statique ;
// tout le reste : interactif côté serveur (l'écran vit sur le serveur, rien n'est stocké dans le navigateur).
private static readonly IComponentRenderMode Interactif = new InteractiveServerRenderMode(prerender: false);

private IComponentRenderMode? ModeRendu =>
    HttpContext.AcceptsInteractiveRouting() ? Interactif : null;
```

Deux choix sont faits ici :

- **Connexion et erreur sont statiques.** Ce sont de simples pages HTML avec un formulaire : pas de circuit. C'est
  nécessaire pour la connexion, parce que seul un vrai envoi de formulaire peut poser le cookie de session.
- **Pas de prérendu** (`prerender: false`). Avec le prérendu, Blazor afficherait d'abord une version statique de l'écran
  puis la recalculerait en interactif : chaque écran s'initialiserait **deux fois** (deux lectures DB2, et la saisie de
  devis poserait puis rendrait son verrou PRTLCK).

## `Routes.razor` : qui affiche quel écran

```razor title="Routes.razor"
<Router AppAssembly="typeof(Program).Assembly" AdditionalAssemblies="assemblagesModules">
    <Found Context="routeData">
        <AuthorizeRouteView RouteData="routeData" DefaultLayout="typeof(MainLayout)">
            <NotAuthorized>
                <RedirectionConnexion />
            </NotAuthorized>
        </AuthorizeRouteView>
    </Found>
</Router>
```

- Le `Router` cherche l'écran dont le `@page` correspond à l'adresse, dans NetPrint.Web et dans les DLL des modules.
- `AuthorizeRouteView` vérifie qu'il y a une session. Sinon, `RedirectionConnexion` renvoie vers
  `/connexion?retour=<adresse demandée>` : après connexion, l'utilisateur revient où il voulait aller.
- `DefaultLayout="typeof(MainLayout)"` : chaque écran est affiché dans la mise en page commune.

La suite logique : [Connexion et session](connexion-session.md).
