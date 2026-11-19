# Le C# expliqué par WinDev

Cette page ne présente pas tout le C#. Elle présente **ce qu'on rencontre dans le code du prototype**, dans l'ordre où
on en a besoin pour le lire. Chaque notion est illustrée par un extrait réel.

## Tableau de correspondance

| WinDev (WLangage) | C# dans le prototype | Remarque |
| --- | --- | --- |
| Projet, bibliothèque de composants | projet `.csproj`, DLL | une solution `.slnx` regroupe les projets |
| Classe | `class`, `record` | `record` : une classe faite pour porter des données |
| Collection de procédures globales | **service** injecté | voir [L'injection de dépendances](#linjection-de-dependances) : pas d'équivalent direct |
| Variable globale du projet | état *Scoped* (`EtatConsultationDevis`) | une instance par utilisateur, pas une par application |
| Fenêtre | composant `.razor` | voir [Blazor](blazor.md) |
| `Info()`, `OuiNon()` | `Dialogues.AlerterAsync`, `Dialogues.ConfirmerAsync` | jamais `alert` ni `confirm` du navigateur |
| `HExécuteRequêteSQL` + `HLitPremier` / `HLitSuivant` | `OdbcCommand` + `ExecuteReaderAsync` + `ReadAsync` | dans `Donnees/` uniquement |
| `POUR TOUT` sur une table | `foreach`, LINQ (`Where`, `Select`…) | |
| `ThreadExécute` | `async` / `await` | voir [L'asynchrone](#lasynchrone-async-et-await) |
| `ErreurDéclenche`, `QUAND EXCEPTION` | `throw`, `try` / `catch` | |
| Chaîne avec `[%variable%]` | `$"texte {variable}"` | |
| Tableau associatif | `Dictionary<TCle, TValeur>` | |
| Tableau dynamique | `List<T>` | `T` : le type des éléments |

## Les espaces de noms et les `using`

Chaque fichier commence par des `using` et une déclaration `namespace` :

```csharp title="src/NetPrint.Noyau/Societes/Societes.cs"
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Societes;
```

- `namespace` range la classe dans une « adresse » (`NetPrint.Noyau.Societes.ISocietes`). Par convention, elle suit le
  chemin du dossier.
- `using` permet d'écrire `BaseDb2` au lieu de `NetPrint.Socle.Donnees.BaseDb2`.

!!! warning "Deux sens du mot `using`"
    En tête de fichier, `using` importe un espace de noms. Dans le code d'une méthode, `using` (ou `await using`)
    **libère** une ressource à la fin du bloc : voir [Libérer les ressources](#liberer-les-ressources-using).

## Classes, `record` et visibilité

### Le `record` : une donnée

Un `record` est une classe qui sert surtout à **porter des données**. Exemple : l'utilisateur connecté.

```csharp title="src/NetPrint.Socle/Session/SessionNetPrint.cs"
public sealed record UtilisateurConnecte(string Profil, int Societe, string NomSociete, int CompteGeneral, int CompteClient = 0)
{
    public static readonly UtilisateurConnecte Anonyme = new("", 0, "", 0);

    public bool EstConnecte => Profil != "" && Societe > 0;

    public string Initiales => Profil.Length >= 2 ? Profil[..2] : Profil;
}
```

Ce qu'il faut lire :

- la ligne `record UtilisateurConnecte(string Profil, int Societe, …)` déclare **en une fois** les propriétés et le
  constructeur ;
- `CompteClient = 0` : paramètre facultatif, avec sa valeur par défaut ;
- `EstConnecte => …` : une propriété **calculée**, recalculée à chaque lecture (la flèche `=>` veut dire « vaut ») ;
- `static readonly Anonyme` : une valeur unique, partagée, qu'on ne peut pas remplacer ;
- `Profil[..2]` : les deux premiers caractères (équivalent de `Gauche(Profil, 2)`).

Un `record` ne se modifie pas : pour changer une valeur, on en fabrique une copie avec `with`
(exemple dans `ModulesOuverts.cs` : `liste[i] with { Adresse = adresse }`).

### La classe : un objet qui fait quelque chose

Les services et les classes de données sont des `class`. Exemple, le service de consultation des devis :

```csharp title="src/Modules/NetPrint.Modules.Ventes/Services/ConsultationDevisService.cs"
internal sealed class ConsultationDevisService(ConsultationDevisDb2 donnees, IUtilisateurCourant utilisateur) : IConsultationDevis
{
    public async Task<ResultatRecherche<LigneListeDevis>> RechercherAsync(CriteresDevis criteres, CancellationToken ct = default)
    {
        // …
    }
}
```

- Les parenthèses après le nom de la classe sont le **constructeur principal** : la classe reçoit `donnees` et
  `utilisateur` à sa création et peut s'en servir dans toutes ses méthodes. Qui les fournit ? L'injection de
  dépendances, plus bas.
- `: IConsultationDevis` : la classe **respecte le contrat** `IConsultationDevis` (voir les interfaces, juste après).

### Les mots de visibilité

| Mot | Visible par… |
| --- | --- |
| `public` | tout le monde |
| `internal` | son projet seulement (et ses tests, grâce à `InternalsVisibleTo` dans le `.csproj`) |
| `private` | sa classe seulement (valeur par défaut si rien n'est écrit) |
| `sealed` | (pas une visibilité) la classe ne peut pas servir de base à une autre |

C'est ainsi que les règles de la solution sont tenues : `ConsultationDevisDb2` est `internal`, donc **aucun autre
module ne peut l'appeler**, même par erreur.

## Les interfaces : des contrats

Une **interface** liste des méthodes sans dire comment elles sont faites. C'est une promesse.

```csharp title="src/Modules/NetPrint.Modules.Ventes.Contrats/ConsultationDevis.cs"
public interface IConsultationDevis
{
    Task<ContexteConsultationDevis> LireContexteAsync(CancellationToken ct = default);

    // Bouton « Chargement » de FEN_ConsultationDevis (contrôles de la procédure Controle)
    Task<ResultatRecherche<LigneListeDevis>> RechercherAsync(CriteresDevis criteres, CancellationToken ct = default);

    // FEN_DetailDevis : null si le devis n'existe pas (ou n'est pas visible par le représentant imposé)
    Task<DetailDevis?> LireDetailAsync(CleDevis cle, CancellationToken ct = default);
}
```

Par convention, le nom d'une interface commence par `I`. L'écran ne connaît que `IConsultationDevis`, jamais
`ConsultationDevisService`. Deux avantages :

1. le module Production peut appeler `IConsultationDevis` (il est dans `.Contrats`) sans voir le reste des Ventes ;
2. dans un test d'écran, on remplace le vrai service par une **doublure** qui répond ce qu'on veut, sans base de données.

!!! tip "WinDev"
    L'équivalent le plus proche est une **interface** de classe WinDev, ou le prototype d'une procédure d'un composant
    externe. Mais en C#, on s'en sert partout, pas seulement entre composants.

## L'injection de dépendances

C'est la notion la plus déroutante quand on vient de WinDev. Elle n'a pas d'équivalent direct.

**Le problème.** Le service des devis a besoin de la classe de données et de l'utilisateur connecté. En WinDev, on
appellerait des procédures globales ou on lirait des variables globales.

**La solution C#.** Une classe **ne crée jamais elle-même** ce dont elle a besoin. Elle le **demande** dans son
constructeur, et l'application le lui fournit. Les fournitures sont déclarées une fois, au démarrage :

```csharp title="src/Modules/NetPrint.Modules.Ventes/VentesModule.cs"
services.AddScoped<IConsultationDevis, ConsultationDevisService>();
services.AddScoped<ConsultationDevisDb2>();
services.AddScoped<EtatConsultationDevis>();
```

La première ligne se lit : « quand quelqu'un demande un `IConsultationDevis`, fabrique-lui un
`ConsultationDevisService` ». Ensuite, un écran écrit simplement :

```razor title="src/Modules/NetPrint.Modules.Ventes/Ecrans/Devis/ConsultationDevis.razor"
@inject IConsultationDevis Consultation
```

et l'application fabrique toute la chaîne : le service, puis la classe de données dont il a besoin, puis la
configuration dont la classe de données a besoin.

### Durée de vie : `Singleton`, `Scoped`, `Transient`

| Déclaration | Une instance… | Exemple dans le projet |
| --- | --- | --- |
| `AddSingleton` | pour **toute l'application**, partagée par tous les utilisateurs | `FileTravaux`, `ReferentielsDevis` (cache des référentiels de calcul) |
| `AddScoped` | **par utilisateur connecté** (par circuit Blazor, voir [Blazor](blazor.md)) | les services métier, `EtatConsultationDevis`, `Dialogues` |
| `AddTransient` | à **chaque** demande | peu utilisé ici |

!!! warning "Attention au Singleton"
    Un `Singleton` est partagé par tous les utilisateurs en même temps. Il ne doit jamais garder la société ou le
    profil de quelqu'un. Les services qui ont besoin de l'utilisateur sont `Scoped`.

## L'asynchrone : `async` et `await`

Une méthode qui attend quelque chose de lent (DB2, un fichier, le réseau) est **asynchrone** :

```csharp title="src/NetPrint.Noyau/Societes/Societes.cs"
public async Task<string?> LireNomAsync(int societe, CancellationToken ct = default)
{
    var bib = BaseDb2.Bibliotheque(config);
    await using var cnx = BaseDb2.Connexion(config);
    await cnx.OuvrirAsync(ct);
    await using var cmd = cnx.CreateCommand();
    cmd.CommandText = $"SELECT SRS FROM {bib}.AA0007 WHERE RSOC = ?";
    cmd.Parameters.Valeur(societe);
    var res = await cmd.ExecuteScalarAsync(ct);
    return res is null ? null : res is DBNull ? "" : Convert.ToString(res)!.Trim();
}
```

- `async` sur la méthode, `await` devant chaque appel lent.
- Le type de retour est `Task<string?>` : « une tâche qui finira par donner une chaîne (ou null) ».
- Par convention, le nom finit par `Async`.
- `CancellationToken ct` : permet d'annuler l'attente (onglet fermé, par exemple). On le passe à chaque appel.

**Ce que fait `await`** : pendant que DB2 travaille, le fil d'exécution est libéré et peut servir à autre chose (un
autre utilisateur, ou redessiner l'écran pour afficher « Chargement… »). Quand le résultat arrive, la méthode reprend
**à la ligne suivante**, comme si de rien n'était. Le code se lit de haut en bas, comme du code ordinaire.

!!! tip "WinDev"
    Le résultat ressemble à un `ThreadExécute` avec retour automatique dans le fil principal, mais sans avoir à écrire
    de procédure séparée ni de `ExécuteThreadPrincipal`. La règle pratique : **dès qu'une méthode appelle une méthode
    `…Async`, elle devient `async` elle aussi**, jusqu'à l'écran.

Une particularité du pilote ODBC (il ne sait pas vraiment travailler en asynchrone) est traitée par le Socle :
voir [Le Socle](socle.md#ouvrir-une-connexion-ouvrirasync).

## Les valeurs nulles

Le projet active `Nullable` (`Directory.Build.props`). Le compilateur distingue alors :

| Écriture | Veut dire |
| --- | --- |
| `int` | toujours un nombre |
| `int?` | un nombre **ou rien** (`null`) : zone non saisie |
| `string` | une chaîne, jamais `null` |
| `string?` | une chaîne ou `null` |

Les critères de recherche des devis sont tous facultatifs, donc tous « `?` » :

```csharp title="src/Modules/NetPrint.Modules.Ventes.Contrats/ConsultationDevis.cs"
public sealed class CriteresDevis
{
    public int? Numero { get; set; }
    public int? CompteGeneral { get; set; }
    public string? Profil { get; set; }
    // …
}
```

Écritures qu'on rencontre souvent pour tester ces valeurs :

```csharp
c.Numero is > 0                   // saisi et positif
c.Numero is null or 0             // non saisi, ou zéro
var nom = f.Profil ?? "";         // « ?? » : la valeur, ou "" si elle est null
Etat.Preferences ??= new();       // « ??= » : crée l'objet seulement s'il n'existe pas encore
f.Retour?.Trim()                  // « ?. » : appelle Trim() seulement si Retour n'est pas null
Convert.ToString(res)!            // « ! » : le développeur affirme que ce n'est pas null
```

## Lire et filtrer des listes : LINQ

LINQ est une façon d'écrire des traitements sur des listes, un peu comme une requête SQL sur des objets en mémoire.

```csharp title="src/NetPrint.Web/Program.cs"
var assemblagesModules = app.Services.GetServices<DescriptionModule>()
    .Select(m => m.Assemblage).Distinct().ToArray();
```

Se lit : « parmi toutes les descriptions de modules, prendre l'assemblage de chacune (`Select`), sans doublon
(`Distinct`), et en faire un tableau (`ToArray`) ».

`m => m.Assemblage` est une **lambda** : une petite fonction écrite sur place. `m` est l'élément en cours.

| LINQ | SQL | WinDev |
| --- | --- | --- |
| `Where(x => …)` | `WHERE` | `POUR TOUT … SI …` |
| `Select(x => …)` | liste des colonnes du `SELECT` | |
| `OrderBy(x => …)` | `ORDER BY` | `TableauTrie` |
| `GroupBy(x => …)` | `GROUP BY` | |
| `Any(x => …)` | `EXISTS` | `TableauCherche(…) > 0` |
| `First()`, `Single()` | `FETCH FIRST 1 ROW` | |
| `Count()` | `COUNT(*)` | `TableauOccurrence` |

Un exemple plus complet dans `DomainesModule.Regrouper` (`src/NetPrint.Socle/Modules/DomainesModule.cs`) : regroupe
les modules par domaine, trie les domaines dans l'ordre du flux, puis les modules par ordre et par nom.

## Libérer les ressources : `using`

Une connexion DB2 doit être fermée, même en cas d'erreur. C'est le rôle de `using` (ou `await using`) :

```csharp
await using var cnx = BaseDb2.Connexion(config);
await cnx.OuvrirAsync(ct);
// … la connexion est fermée automatiquement à la fin du bloc, même si une exception survient
```

!!! tip "WinDev"
    C'est un `HFermeConnexion` placé automatiquement à la sortie de la procédure, y compris sur erreur.

## Les erreurs : `throw`, `try`, `catch`

Le projet distingue deux sortes d'erreurs.

**La règle métier non respectée** : un message prévu, à afficher tel quel.

```csharp title="src/Modules/NetPrint.Modules.Ventes/Services/ConsultationDevisService.cs"
if (aucunCritere) throw new RegleMetierException("Vous devez renseigner au moins un critère.");
```

**L'erreur imprévue** : base injoignable, bug… L'écran attrape les deux, différemment :

```csharp title="src/Modules/NetPrint.Modules.Ventes/Ecrans/Devis/ConsultationDevis.razor"
try
{
    var resultat = await Consultation.RechercherAsync(C);
    // …
}
catch (RegleMetierException ex)
{
    await Dialogues.AlerterAsync(ex.Message);              // message métier : fenêtre « Information »
}
catch (Exception ex)
{
    Notifications.Erreur($"Recherche impossible : {ex.Message}");   // imprévu : notification d'erreur
}
finally
{
    chargement = false;                                    // exécuté dans tous les cas
}
```

`RegleMetierException` et `AccesRefuseException` (droit refusé) sont déclarées dans `src/NetPrint.Socle/Communs.cs`.

## Les méthodes d'extension

Certaines méthodes semblent appartenir à une classe .NET alors qu'elles sont écrites dans le projet. Exemple : `Valeur`
sur les paramètres d'une commande ODBC.

```csharp title="src/NetPrint.Socle/Donnees/BaseDb2.cs"
public static OdbcParameter Valeur(this OdbcParameterCollection parametres, object? valeur) =>
    parametres.AddWithValue($"p{parametres.Count + 1}", valeur ?? DBNull.Value);
```

Le mot `this` devant le premier paramètre fait de `Valeur` une **extension** : on écrit `cmd.Parameters.Valeur(societe)`
comme si `Valeur` faisait partie de .NET. Le projet en utilise beaucoup pour rendre le code plus lisible :
`rd.Texte(3)`, `rd.Entier(0)`, `User.Societe()`…

!!! example "Point d'arrêt"
    Dans Visual Studio, F12 sur un nom de méthode ouvre sa définition. C'est le moyen le plus rapide de savoir si une
    méthode vient de .NET ou du projet.

## Les chaînes de caractères

```csharp
$"La société {societe} n'existe pas."                // interpolation : {…} remplacé par la valeur
$"{l.Delrff:0.00}x{l.Dehaff:0.00}"                   // avec un format : 2 décimales
cmd.CommandText = $"""
    SELECT SRS, SFJ, SRUE1
    FROM {bib}.AA0007 WHERE RSOC = ?
    """;                                             // chaîne sur plusieurs lignes (triple guillemet)
```

Dans le SQL, seul le **nom de bibliothèque** (`{bib}`) est inséré dans le texte : il vient de la configuration et est
contrôlé. Les valeurs passent toujours par `?`.

## Autres écritures fréquentes

```csharp
var x = 12;                                  // « var » : le type est déduit (ici int)
List<string> noms = [];                      // liste vide (« [] »)
string[] ids = ["UID", "PWD"];               // tableau initialisé
int.TryParse(f.Societe, out var societe)     // conversion qui ne plante pas : vrai/faux + la valeur
condition ? valeurSiVrai : valeurSiFaux      // équivalent de SI … ALORS … SINON sur une ligne

domaine switch                               // équivalent de SELON, qui rend une valeur
{
    Ventes => "dom-ventes",
    Logistique => "dom-logistique",
    _ => "dom-autres",                       // « _ » : AUTRES CAS
};
```

`partial class` : une même classe répartie sur plusieurs fichiers. Exemple : `ComplementsDevisDb2.cs`,
`ComplementsDevisDb2.Prix.cs`, `ComplementsDevisDb2.Ecritures.cs`… C'est une seule classe, découpée pour rester lisible.

## Pour aller plus loin

- [Blazor : un écran](blazor.md), la suite logique de cette page.
- La documentation officielle, en français : [learn.microsoft.com/fr-fr/dotnet/csharp](https://learn.microsoft.com/fr-fr/dotnet/csharp/).
