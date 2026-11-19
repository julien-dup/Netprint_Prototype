# Blazor : un écran

## Ce qu'est Blazor « Interactive Server »

Un écran de l'application est un fichier `.razor`. Il mélange du **HTML** (ce qu'on voit) et du **C#** (ce qui se
passe). Il est exécuté **sur le serveur**, pas dans le navigateur.

```mermaid
sequenceDiagram
    participant N as Navigateur
    participant S as Serveur (NetPrint.Web)
    N->>S: ouvre /ventes/devis
    S-->>N: page HTML + blazor.web.js
    N->>S: connexion permanente (le « circuit »)
    N->>S: clic sur « Chargement »
    Note over S: le C# de l'écran s'exécute :<br/>service, DB2…
    S-->>N: seulement les morceaux du HTML qui ont changé
```

- À l'ouverture, le navigateur établit une **connexion permanente** avec le serveur (WebSocket). Blazor l'appelle le
  **circuit**. Il y en a un par onglet ouvert.
- Chaque clic, chaque saisie est envoyé au serveur par ce circuit. Le serveur exécute le C# de l'écran, recalcule le
  HTML, et renvoie **seulement les différences** au navigateur.
- Les données restent sur le serveur. Le navigateur ne voit que le HTML affiché.

!!! tip "WinDev"
    C'est assez proche d'une application WinDev classique : la fenêtre « vit » à un endroit (ici le serveur), et le
    code d'un bouton s'exécute quand on clique. La différence : l'affichage est dans le navigateur, à distance.
    Si la connexion est coupée, l'écran est perdu (comme un exécutable qui s'arrête).

Les services déclarés `Scoped` (voir [L'injection](csharp-pour-windev.md#linjection-de-dependances)) vivent
**le temps d'un circuit**. C'est pour cela que `EtatConsultationDevis` retrouve les critères et la liste quand on
revient du détail d'un devis : l'objet est toujours là, dans le même circuit.

## Les morceaux d'un fichier `.razor`

Exemple très simplifié, inspiré de `ConsultationDevis.razor` :

```razor
@page "/ventes/devis"                                   @* 1. l'adresse de l'écran *@
@inject IConsultationDevis Consultation                 @* 2. les services utilisés *@
@inject Dialogues Dialogues

<PageTitle>Devis · NetPrint</PageTitle>

<form @onsubmit="RechercherAsync">                       @* 3. le HTML, avec des liaisons *@
    <input type="number" @bind="C.Numero" />
    <button type="submit" disabled="@chargement">Chargement</button>
</form>

@if (Lignes is not null)
{
    <table>
        @foreach (var l in Lignes)
        {
            <tr><td>@l.Numero</td><td>@l.NomClientProspect</td></tr>
        }
    </table>
}

@code {                                                  @* 4. le C# de l'écran *@
    private CriteresDevis C = new();
    private List<LigneListeDevis>? Lignes;
    private bool chargement;

    private async Task RechercherAsync()
    {
        chargement = true;
        try
        {
            Lignes = (await Consultation.RechercherAsync(C)).Lignes.ToList();
        }
        catch (RegleMetierException ex)
        {
            await Dialogues.AlerterAsync(ex.Message);
        }
        finally
        {
            chargement = false;
        }
    }
}
```

| Morceau | Rôle | WinDev |
| --- | --- | --- |
| `@page "/ventes/devis"` | l'adresse qui ouvre l'écran | `Ouvrir(FEN_ConsultationDevis)` |
| `@inject` | demande un service (injection) | accès à une collection de procédures |
| le HTML | la disposition de l'écran | les champs posés dans l'éditeur de fenêtres |
| `@variable` dans le HTML | affiche une valeur | `SAI_Numero = …` |
| `@if`, `@foreach` dans le HTML | affiche une partie selon une condition, répète une ligne | `SI`, remplissage d'une table par `POUR TOUT` |
| `@code { … }` | les variables et les méthodes de l'écran | code de la fenêtre et de ses champs |

Les fichiers du projet ajoutent en tête un commentaire `@* … *@` qui dit **quelle fenêtre WinDev l'écran reprend**
(`FEN_ConsultationDevis`, `FEN_Connexion`…).

## Les liaisons : `@bind`

```razor
<input type="number" class="num6" @bind="C.Numero" />
```

`@bind` relie la zone de saisie à la variable, **dans les deux sens** : ce que l'utilisateur tape arrive dans
`C.Numero`, et si le code change `C.Numero`, la zone se met à jour.

!!! tip "WinDev"
    C'est la liaison fichier d'un champ de saisie, mais vers une variable C# au lieu d'une rubrique HFSQL.

Variantes rencontrées dans le code :

```razor
@bind="saisieRecherche" @bind:event="oninput"      @* mise à jour à chaque frappe (par défaut : à la sortie du champ) *@
@bind:after="SaisieChangee"                        @* méthode appelée après la mise à jour *@
```

## Les événements

```razor
<button @onclick="NouveauDevis">＋ Nouveau devis</button>
<button @onclick="() => Ouvrir(Selection)">🔎 Détail du devis</button>
<form @onsubmit="RechercherAsync">…</form>
<input @onkeydown="ToucheRecherche" />
```

- `@onclick="NouveauDevis"` : appelle la méthode `NouveauDevis` au clic.
- `@onclick="() => Ouvrir(Selection)"` : une lambda, pour passer un paramètre.
- Après chaque événement, **Blazor redessine l'écran tout seul**. Il n'y a pas d'équivalent de `FenRepeint` à appeler.
  (Exception : quand un changement vient d'ailleurs qu'un événement de l'écran, il faut `StateHasChanged()`.)

## Le cycle de vie d'un écran

Blazor appelle des méthodes à des moments précis. Les deux qu'on rencontre partout :

| Méthode | Quand | Usage dans le projet | WinDev |
| --- | --- | --- | --- |
| `OnInitializedAsync` | une fois, à l'ouverture de l'écran, **avant** le premier affichage | lire le contexte (représentant imposé, préférences de grille) | code d'initialisation de la fenêtre |
| `OnAfterRenderAsync(bool premierAffichage)` | **après** chaque affichage | appels JavaScript (largeur des colonnes, menu contextuel) | fin d'initialisation |
| `OnParametersSetAsync` | à l'ouverture et quand les paramètres changent | écran ouvert avec un autre n° dans l'adresse | |
| `Dispose` / `DisposeAsync` | à la fermeture de l'écran | libérer ce qui a été branché | code de fermeture |

!!! warning "Rien n'est chargé à l'ouverture"
    La charte interdit de lancer la recherche dans `OnInitializedAsync`. L'écran lit seulement ce qui sert à préparer
    les critères. La liste n'est chargée qu'au clic sur « Chargement » (ou si l'écran est rouvert avec une liste déjà
    présente dans son état de session).

Le code JavaScript (focus, colonnes redimensionnables) ne peut être appelé que **après** l'affichage, d'où
`OnAfterRenderAsync`. Il passe par `IJSRuntime` ; les petits fichiers `.js` sont dans `src/NetPrint.Web.Commun/wwwroot`.

## Composants et paramètres

Un fichier `.razor` peut aussi être un **morceau d'écran** réutilisable, posé dans un autre comme une balise HTML.
Exemple, le bouton « … » des recherches F4 :

```razor
<BoutonRecherche Liste="ListeChoix.Client" Titre="Rechercher un client" OnChoix='l => ChoisirClient(l)' />
```

Dans `BoutonRecherche.razor`, `Liste`, `Titre` et `OnChoix` sont déclarés comme **paramètres** :

```razor
@code {
    [Parameter] public ListeChoix Liste { get; set; }
    [Parameter] public EventCallback<LigneChoix> OnChoix { get; set; }   // « événement » renvoyé au parent
}
```

!!! tip "WinDev"
    C'est l'équivalent d'un **modèle de champs** ou d'une **fenêtre interne**, avec des paramètres d'entrée
    (`[Parameter]`) et des événements vers la fenêtre qui l'accueille (`EventCallback`).

Les fenêtres de la consultation des devis (`FenetreDocuments.razor`, `FenetreEchec.razor`…) sont construites ainsi :
elles reçoivent la clé du devis en paramètre et préviennent l'écran parent à leur fermeture (`OnFermer`).

Autres attributs qu'on rencontre au-dessus des paramètres :

| Attribut | Sens |
| --- | --- |
| `[Parameter]` | valeur donnée par le composant parent |
| `[SupplyParameterFromQuery]` | valeur lue dans l'adresse (`/connexion?erreur=…`) |
| `[CascadingParameter]` | valeur fournie par un composant englobant (le `HttpContext`, l'état d'authentification) |

## La mise en page

Tous les écrans s'affichent à l'intérieur de `MainLayout.razor` (`src/NetPrint.Web/Composants/Layout`) : barre
d'application, recherche unique, menu utilisateur, bandeau des modules ouverts. L'écran du module prend la place de
`@Body`. Voir [Menu, accueil et modules](../portail/navigation-modules.md).

## Le rendu, en une phrase

`App.razor` choisit le mode de rendu : **interactif côté serveur, sans prérendu** pour tous les écrans, sauf la page de
connexion et la page d'erreur qui sont **statiques** (simple page HTML). L'explication est dans
[Le démarrage](../portail/demarrage.md#apprazor-le-squelette-html).

## Pour aller plus loin

- [Fil rouge : une recherche de devis](fil-rouge-recherche-devis.md) met tout cela en mouvement sur un vrai écran.
- Documentation officielle : [learn.microsoft.com/fr-fr/aspnet/core/blazor](https://learn.microsoft.com/fr-fr/aspnet/core/blazor/).
