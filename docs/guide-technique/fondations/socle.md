# Le Socle

`src/NetPrint.Socle` contient la **technique commune**, sans aucune règle métier. Les modules et le Noyau s'en servent ;
le Socle, lui, ne connaît ni le Noyau ni les modules (test d'architecture `Le_socle_ne_depend_ni_du_noyau_ni_des_modules`).

| Dossier | Contenu |
| --- | --- |
| `Session/` | ouverture de session, utilisateur connecté, vérification du mot de passe |
| `Donnees/` | accès DB2 (et PostgreSQL plus tard) |
| `Modules/` | description d'un module, domaines, recherche unique, bandeau des modules ouverts |
| `Incidents/` | journal des incidents |
| `Travaux/` | file des travaux de fond |
| `Documents/` | outils PDF, codes-barres, conversion DOCX → PDF |
| `Communs.cs` | `ResultatRecherche`, `LimitesRecherche`, `RegleMetierException`, `AccesRefuseException` |

Tout le Socle est branché par **une seule ligne** de `Program.cs` : `builder.AjouterSocle();`
(dans [`Session/AuthentificationNetPrint.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Session/AuthentificationNetPrint.cs)).

## L'utilisateur connecté : `IUtilisateurCourant`

C'est la seule porte d'accès des modules à la session.

```csharp title="src/NetPrint.Socle/Session/UtilisateurCourant.cs"
public interface IUtilisateurCourant
{
    Task<UtilisateurConnecte> LireAsync();

    // Comme LireAsync, mais lève une exception si personne n'est connecté
    async Task<UtilisateurConnecte> ExigerAsync() { … }
}
```

Un service écrit `var u = await utilisateur.ExigerAsync();` et obtient un `UtilisateurConnecte` : `Profil`, `Societe`,
`NomSociete`, `CompteGeneral`, `CompteClient`.

**Pourquoi cette règle est importante.** Si un service acceptait la société en paramètre venu de l'écran ou d'une API,
il suffirait de modifier la requête envoyée par le navigateur pour lire une autre société. En lisant la société dans la
session (le cookie chiffré, illisible et non modifiable côté navigateur), on ferme cette porte.

L'implémentation sait lire l'utilisateur dans les deux situations : depuis un écran Blazor (l'état d'authentification du
circuit) et depuis un appel d'API (la requête HTTP). Le jour où la connexion passera par Entra ID (le compte Microsoft
de l'entreprise), **seule cette classe changera**.

Le fonctionnement complet de la connexion est décrit dans [Connexion et session](../portail/connexion-session.md).

## L'accès à DB2

### La connexion et la bibliothèque

```csharp title="src/NetPrint.Socle/Donnees/BaseDb2.cs"
public static OdbcConnection Connexion(IConfiguration config) =>
    new(config.GetConnectionString(NomChaine) ?? throw new InvalidOperationException(…));

public static string Bibliotheque(IConfiguration config) => Bibliotheque(config["Db2:Bibliotheque"]);
```

- La **chaîne de connexion** (`ConnectionStrings:Db2`) n'est jamais dans le dépôt : *user secrets* sur le poste de
  développement, variable d'environnement du pool IIS en recette.
- La **bibliothèque** (`Db2:Bibliotheque`, NP11F par défaut) est lue dans `appsettings.json` et **contrôlée** par une
  expression régulière (lettres, chiffres, 10 caractères au plus). C'est la seule valeur insérée telle quelle dans le
  texte SQL ; le contrôle empêche d'y glisser autre chose qu'un nom de bibliothèque.

### Les paramètres `?`

```csharp
cmd.CommandText = $"SELECT SRS FROM {bib}.AA0007 WHERE RSOC = ?";
cmd.Parameters.Valeur(societe);
```

ODBC ne connaît pas les paramètres nommés : chaque `?` reçoit la valeur suivante, **dans l'ordre d'ajout**. `Valeur`
remplace aussi `null` par `DBNull.Value` (ce qu'attend ODBC). Pour un BLOB, `Parameters.Binaire(octets)`.

### Lire les zones DB2

Des extensions du lecteur (`DbDataReader`) gèrent les particularités de l'AS400 :

| Méthode | Fait | Pourquoi |
| --- | --- | --- |
| `rd.Texte(i)` | chaîne, `""` si nulle, **blancs de fin enlevés** | les zones alpha AS400 sont complétées par des blancs |
| `rd.Entier(i)` | entier, 0 si nul | les zones numériques étendues ou packées arrivent en `decimal` |
| `rd.Nombre(i)` | `decimal`, 0 si nul | montants, quantités, formats |
| `BaseDb2.Date(a, m, j)` | `DateOnly?` à partir de trois zones | dates AS400 éclatées (`DEDATA`, `DEDATM`, `DEDATJ`) ; `null` si invalide |
| `BaseDb2.DateAAAAMMJJ(n)` | `DateOnly?` à partir d'un nombre `AAAAMMJJ` | `F6DATEE`, `DEDDEM`… |

### Filtrer sur une date éclatée

Comparer `ANNEE * 10000 + MOIS * 100 + JOUR` à une date empêche DB2 d'utiliser un index : il lit toute la table.
`DateDepuis`, `DateJusqua` et `DateEntre` ajoutent la même borne sur l'**année seule**, que les index servent :

```csharp
Et(BaseDb2.DateDepuis("a.DEDATA", "a.DEDATM", "a.DEDATJ"), BaseDb2.BorneDate(du));
// → (a.DEDATA >= ? AND a.DEDATA * 10000 + a.DEDATM * 100 + a.DEDATJ >= ?)
```

### Ouvrir une connexion : `OuvrirAsync`

Toutes les classes de `Donnees/` ouvrent leur connexion par `await cnx.OuvrirAsync(ct)`, **jamais** par `OpenAsync`.
Un test d'architecture le vérifie (`Les_connexions_Db2_s_ouvrent_par_le_Socle`).

La raison est expliquée en tête de
[`ConnexionsDb2.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Donnees/ConnexionsDb2.cs).
En résumé :

1. **Le pilote ODBC n'est pas vraiment asynchrone.** `OpenAsync`, `ExecuteReaderAsync`… s'exécutent en réalité d'un
   bloc, sur le fil de l'écran. Pendant une requête longue, l'écran est figé : pas de « Chargement… », bouton jamais
   grisé, double clic rejoué ensuite.
   `OuvrirAsync` déplace la suite de la méthode de `Donnees/` sur un autre fil : l'écran reste vivant pendant la requête.
2. **Un plafond de connexions simultanées** (`Db2:ConnexionsSimultanees`, 100 par défaut). Au-delà, les demandes
   attendent une place (`Db2:AttenteConnexionSecondes`), puis échouent avec un message clair, au lieu d'ouvrir sans
   limite des travaux QZDASOINIT sur l'IBM i.

!!! warning "Le message « Le serveur est très sollicité »"
    Il vient de ce plafond. C'est une `RegleMetierException` : l'écran l'affiche tel quel.

Pour un développeur de module, la seule chose à retenir est la forme :

```csharp
await using var cnx = BaseDb2.Connexion(config);
await cnx.OuvrirAsync(ct);
await using var cmd = cnx.CreateCommand();
```

### PostgreSQL, plus tard

`BaseNetPrint.cs` prépare l'accès PostgreSQL avec la **même écriture** (requêtes avec `?`, converties en `$1, $2…`).
Quand un module basculera, seules ses classes de `Donnees/` changeront.

## Les deux exceptions du projet

Déclarées dans [`Communs.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Communs.cs) :

| Exception | Usage | Ce que fait l'écran |
| --- | --- | --- |
| `RegleMetierException` | une règle métier n'est pas respectée ; le message est **destiné à l'utilisateur** | fenêtre `Dialogues.AlerterAsync(ex.Message)` |
| `AccesRefuseException` | droit refusé (PRT000P1) | message ; l'API répond 403 |

Toute autre exception est **imprévue** : l'écran affiche une notification d'erreur, ou, si personne ne l'attrape, le
cadre d'erreur de la mise en page prend le relais (voir plus bas).

## La limite des recherches

```csharp
public sealed record ResultatRecherche<T>(IReadOnlyList<T> Lignes, bool Tronque);
public static class LimitesRecherche { public const int Maximum = 10_000; }
```

Pas de pagination (charte), mais jamais plus de 10 000 lignes. Les classes de `Donnees/` demandent `Maximum + 1` lignes
et mettent `Tronque` à vrai si la dernière arrive. L'écran affiche alors « affinez la recherche ».

## Le journal des incidents

Toute erreur écrite dans le journal .NET (`ILogger`) et toute erreur non gérée d'un écran arrivent dans le **journal des
incidents** : des fichiers du jour dans le dossier `Journal:Dossier`, avec un **numéro d'incident**.

Dans la mise en page, `LimiteErreurNetPrint` entoure chaque écran : si un écran plante, seul cet écran affiche un cadre
« Cet écran a rencontré une erreur » avec le numéro, et la barre d'application, le menu et le bandeau continuent de
fonctionner. Le journal se consulte par le menu utilisateur, pour les profils listés dans `Journal:Profils`
(liste vide : tous les profils).

`FilActions` (Scoped) garde les derniers écrans ouverts ; les derniers clics sont gardés par le navigateur
(`saisie.js`). Les deux sont joints au rapport d'incident, pour comprendre ce qui s'est passé avant l'erreur. Le contenu
des zones saisies n'est jamais noté.

## La file des travaux de fond

Certaines actions n'ont pas à faire attendre l'utilisateur : e-mails internes, recalculs après une validation.
Elles sont confiées à `IFileTravaux` :

```csharp
file.Soumettre("E-mails des événements du dossier 24728/V", async (services, ct) =>
{
    // travail exécuté plus tard, hors de l'écran, avec ses propres services
});
```

Les règles (en tête de [`Travaux/FileTravaux.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Travaux/FileTravaux.cs)) :

- le travail reçoit **ses propres services**, jamais ceux de l'écran (l'écran peut être fermé entre-temps) ;
- il **n'a pas de session** : la société et le profil lui sont passés en valeurs ;
- un échec est écrit dans le journal et n'arrête pas les travaux suivants.

!!! tip "WinDev"
    C'est l'usage qu'on ferait d'un `ThreadExécute` « détaché ». Ici, on ne lance jamais un `Task.Run` dans un service
    pour cela : la file garantit que le travail se termine proprement, même à l'arrêt de l'application.
