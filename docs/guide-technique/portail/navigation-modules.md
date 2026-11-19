# Menu, accueil et modules

Comment un module apparaît dans l'application, sans que NetPrint.Web connaisse ses écrans, et comment en ajouter un.

## Un module se déclare : `DescriptionModule`

Dans son `AddModuleXxx()`, chaque module déclare une ou plusieurs **descriptions** :

```csharp title="src/Modules/NetPrint.Modules.Ventes/VentesModule.cs"
services.AddSingleton(new DescriptionModule(
    Code: "VENTES",
    Nom: "Devis",
    Url: "/ventes/devis",
    Icone: "file-text",
    Ordre: 1,
    Domaine: DomainesModule.Ventes,
    Assemblage: typeof(VentesModule).Assembly,
    Description: "Consultation, saisie et contrôle du calcul des devis"));
```

| Champ | Sert à |
| --- | --- |
| `Code` | identifiant unique (bandeau des modules ouverts) |
| `Nom` | nom affiché (accueil, barre d'application, bandeau) |
| `Url` | adresse de l'écran d'entrée du module |
| `Icone` | icône au trait (clé de `IconesTrait.cs` dans NetPrint.Web) |
| `Ordre` | ordre dans le domaine, dans l'ordre du flux : devis → commande → livraison → facture |
| `Domaine` | carte de l'accueil où le module est rangé (`Ventes`, `Logistique`, `Facturation`, `Fabrication`…) |
| `Assemblage` | la DLL du module : c'est là que le routeur cherche ses écrans |
| `Description` | texte de la carte du module à l'accueil |

Un même projet peut déclarer plusieurs entrées : le projet Ventes en déclare sept (Devis, Commandes clients,
Disponibilité articles, Clients, Articles, Produits, Proformas).

Les descriptions sont des **Singleton** : une liste commune à toute l'application. Tous ceux qui en ont besoin la
demandent par `@inject IEnumerable<DescriptionModule> Modules` :

```mermaid
flowchart LR
    D["DescriptionModule<br/>(une par entrée)"] --> P["Program.cs<br/>DLL des écrans"]
    D --> R["Routes.razor<br/>routeur"]
    D --> A["Accueil.razor<br/>cartes par domaine"]
    D --> M["MainLayout.razor<br/>nom du module courant, bandeau"]
    D --> Re["Recherche.razor<br/>recherche unique"]
```

## L'accueil

[`Accueil.razor`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web/Composants/Pages/Accueil.razor)
(`@page "/"`) affiche une carte par **domaine**, dans l'ordre du flux (`DomainesModule.Connus`). Un clic sur un domaine
déplie ses modules. Les modules sont regroupés par `DomainesModule.Regrouper(Modules)` : par domaine, puis par `Ordre`,
puis par nom.

Le commentaire en tête du fichier retrace les choix de présentation (lots Portail-c et unslop) ; les comptes rendus sont
dans la rubrique **Portail** de la documentation.

## La mise en page : `MainLayout.razor`

[`MainLayout.razor`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web/Composants/Layout/MainLayout.razor)
entoure chaque écran :

| Zone | Contenu |
| --- | --- |
| Barre d'application | logo, **nom du module courant**, société, recherche unique, aide clavier, menu utilisateur |
| Bandeau de gauche | Accueil, puis les **modules ouverts** pendant la session |
| Centre | l'écran (`@Body`), entouré de `LimiteErreurNetPrint` (une erreur reste dans l'écran) |
| Bas de page | `ZoneChoix`, `ZoneDialogues`, `ZoneNotifications` : là où s'affichent les fenêtres de choix, les dialogues et les notifications |

### Trouver le module courant

À chaque changement d'adresse, la mise en page cherche à quel module appartient l'adresse :

```csharp title="MainLayout.razor, bloc @code"
private void TrouverModule()
{
    var chemin = "/" + Navigation.ToBaseRelativePath(Navigation.Uri).Split('?', '#')[0];
    // …
    moduleCourant = Modules.Where(m => Prefixe(chemin, "/" + m.Url.Trim('/'))).MaxBy(m => m.Url.Length)
        ?? Modules.FirstOrDefault(m => Prefixe(chemin, "/" + m.Url.Trim('/').Split('/')[0]));
    if (moduleCourant is not null) ModulesOuverts.Ouvrir(moduleCourant, Navigation.ToBaseRelativePath(Navigation.Uri));
    Fil.Ecran = moduleCourant?.Nom ?? "";
}
```

`/ventes/devis/14119/0/1/C` commence par `/ventes/devis` : c'est le module « Devis ». S'il y a plusieurs candidats,
l'`Url` la plus longue gagne. Sinon, le premier module du même premier segment (`/ventes`).

D'où une **convention d'adresses** à respecter : écrans sous `/ventes/...`, `/production/...` ; API sous `/api/ventes/...`.

### Le bandeau des modules ouverts

`ModulesOuverts` (Socle, `Scoped`) garde, pour la session, la liste des modules ouverts et **la dernière adresse vue
dans chacun** (10 au plus). Un clic dans le bandeau y revient. Comme les états d'écran (`EtatConsultationDevis`…) sont
aussi `Scoped`, on retrouve ses critères et sa liste. Rien n'est écrit en base : tout disparaît à la déconnexion ou à la
fermeture de l'onglet.

## La recherche unique

La zone de recherche de la barre d'application interroge **tous les modules** sans les connaître :

- un module qui sait retrouver ses fiches par numéro déclare un `IRechercheModule` dans son `AddModuleXxx()`
  (`services.AddScoped<IRechercheModule, RechercheVentes>();`) ;
- la page `/recherche` reçoit `IEnumerable<IRechercheModule>` : tous ceux déclarés ;
- un **nombre** est cherché partout (devis, dossier / commande, BL, facture) ; si une seule fiche correspond, elle
  s'ouvre directement ;
- un **texte** est cherché dans les noms de clients, avec pour chacun des liens vers les listes des modules filtrées sur
  ce client.

Pendant la frappe, la zone propose aussi les **modules** dont le nom correspond (ouverture par ↑ ↓ et Entrée).

Le contrat est dans [`NetPrint.Socle/Modules/RechercheGlobale.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Modules/RechercheGlobale.cs).

!!! tip "Le même mécanisme, trois fois"
    `DescriptionModule`, `IRechercheModule`, `ISourceGlossaire` : chaque fois, un module **s'inscrit** dans une liste
    au démarrage, et NetPrint.Web (ou Web.Commun) lit la liste sans connaître les modules. C'est ce qui permet d'ajouter
    un module sans toucher au portail, à une ligne près.

## Ajouter un module

Exemple : le module Achats. Les étapes reprennent le README.

1. **Créer les deux projets** `src/Modules/NetPrint.Modules.Achats` et `src/Modules/NetPrint.Modules.Achats.Contrats`.
   Le plus simple : copier les `.csproj` d'un module existant et adapter les noms. Le projet du module référence ses
   Contrats, le Noyau et Web.Commun ; jamais un autre module (seulement ses Contrats).
2. **Écrire `AchatsModule.cs`** avec deux méthodes :

    ```csharp
    public static class AchatsModule
    {
        public static IServiceCollection AddModuleAchats(this IServiceCollection services)
        {
            services.AddSingleton(new DescriptionModule(
                Code: "ACHATS", Nom: "Commandes fournisseurs", Url: "/achats/commandes", Icone: "truck",
                Ordre: 1, Domaine: "Achats", Assemblage: typeof(AchatsModule).Assembly,
                Description: "…"));
            // services.AddScoped<IXxx, XxxService>(); …
            return services;
        }

        public static IEndpointRouteBuilder MapModuleAchats(this IEndpointRouteBuilder app)
        {
            var api = app.MapGroup("/api/achats").RequireAuthorization();
            return app;
        }
    }
    ```

    *(squelette indicatif : l'icône doit exister dans `IconesTrait.cs`, et le domaine dans `DomainesModule` pour avoir
    sa place et ses couleurs à l'accueil.)*

3. **Dans NetPrint.Web** : ajouter la référence au projet dans `NetPrint.Web.csproj`, puis dans `Program.cs`
   `builder.Services.AddModuleAchats();` et `app.MapModuleAchats();`. Le menu, l'accueil et le routage des écrans se
   mettent à jour tout seuls.
4. **Tests d'architecture** : ajouter `typeof(NetPrint.Modules.Achats.AchatsModule).Assembly` à la liste `Modules` de
   `tests/NetPrint.Architecture.Tests/ReglesArchitecture.cs`, et créer le projet de tests du module.
5. **Solution** : ajouter les projets à `NetPrint_Prototype.slnx`.

Puis `dotnet build` et `dotnet test` : si les tests d'architecture passent, le module est bien rangé.
