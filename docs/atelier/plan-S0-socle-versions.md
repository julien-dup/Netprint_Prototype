# Lot S0 : socle de la tablette et versions : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans ou subagent-driven-development). Les étapes sont des cases à cocher.

**But :** séparer le module Atelier en un **socle** commun aux six versions de tablette SSCC et une **famille Produits finis** qui contient la version **PPG**. Le paramètre `ATELIER` / `VERSIONS` désigne la ou les versions de la société, et un écran de choix sert quand il y en a plusieurs. **Aucun changement visible pour la tablette PPG de la société 8.**

**Architecture :** on renomme d'abord le module actuel en famille `NetPrint.Modules.Atelier.ProduitsFinis` (déplacement pur). On recrée ensuite un socle `NetPrint.Modules.Atelier` en y remontant uniquement ce qui sert à toutes les versions : connexion, session, versions, accès DB2 de base, coque WebAssembly. Une version remplace une opération entière grâce à des services à clé .NET, résolus selon la version de la session.

**Technique :** .NET 10, Blazor (coque WebAssembly sous `/atelier`), DB2 par ODBC, xUnit, NetArchTest, Playwright.

**Conception :** `docs/atelier/conception-tablettes-sscc.md` (§ 6 et § 7, lot S0).

> **Exécuté le 08/12/2026** (commits `04c1496` à `aebf00a`, puis la documentation). Écarts au plan : `VerrousApplicatifs`
> reste dans la famille (règle « dans le doute, dans la famille ») ; l'écran de choix est une page statique de NetPrint.Web
> (`ChoixApplicationAtelier`) et non un écran WebAssembly (formulaire avec jeton anti-falsification) ; les adresses communes
> restent `AdressesAtelier` (socle) et celles de PPG deviennent `AdressesProduitsFinis` ; `EcranAtelier.Afficher` (compte rendu
> d'une opération) reste dans la famille (`EcranProduitsFinis`) ; le chargement différé est reporté au lot SA1.

## Contraintes générales

- Pas de `dotnet` dans la session : **Julien compile et lance les tests** à chaque « Vérifier ». Les résultats sont dans `TestResults\jj-mm\*.trx`, lus par un script Python (`outcome="Failed"`).
- **Aucun commit sans « go commit » de Julien.** Branche `atelier/socle-versions`, créée depuis `second/main` à jour. Avant chaque commit ou checkout : `device_request_delete_permission`.
- Fichiers en CRLF (`newline=''`), sauf `mkdocs.yml` et `app.css` (LF). Utiliser `git mv` pour garder l'historique.
- Le client WebAssembly ne référence ni le Socle, ni le Noyau, ni un projet serveur.
- Réglages dans `SAASPARDEF` / `SAASPARVAL`, domaine `ATELIER`. Le nouveau paramètre est `VERSIONS` (codes séparés par des virgules). Valeur de la société 8 : `PPG`.
- Codes de version : `PPG`, `GRAPHIDECOR`, `CFP`, `STOCKSARTICLES`, `PET`, `PALETTE`. Seul `PPG` est déclaré en S0.
- Adresses de PPG **inchangées** : écrans `/atelier/produits-finis/…`, API `/api/atelier/…`.
- Charte de la tablette : portrait, composants propres, mêmes classes CSS.

## Points d'attention pour la relecture

1. **Tablettes déjà connectées** : leur cookie dure un an et ne contient pas encore de version. Sans version dans la session, si la société a exactement une version autorisée, elle est prise automatiquement : pas de 403, pas de nouvelle connexion (test en tâche 3).
2. **Société à deux versions, opérateur avec des droits sur une seule** : il arrive directement sur son menu, sans écran de choix (test en tâche 2).
3. **`VERSIONS` mal saisi** (minuscules, espaces, code inconnu, doublon) : les casses et espaces sont tolérés, un code inconnu est ignoré et journalisé, un doublon compte une fois (test en tâche 2).
4. **Version retirée de la société après la connexion** : l'API répond 403 avec un message clair, et `/atelier` renvoie vers la connexion (test en tâche 3).
5. **Choix de version forgé** (POST d'un code que la société ou l'opérateur n'a pas) : refusé, la session reste inchangée (test en tâche 3).

---

### Tâche 1 : renommer le module actuel en famille Produits finis

Déplacement pur, sans aucune modification de logique.

**Fichiers :**
- `git mv` : `src/Modules/NetPrint.Modules.Atelier` → `src/Modules/NetPrint.Modules.Atelier.ProduitsFinis` ; idem `.Partage` → `.ProduitsFinis.Partage` ; `.Client` → `.ProduitsFinis.Client` ; `tests/NetPrint.Modules.Atelier.Tests` → `tests/NetPrint.Modules.Atelier.ProduitsFinis.Tests`. Les `.csproj` sont renommés de la même façon.
- Espaces de noms : `NetPrint.Modules.Atelier` → `NetPrint.Modules.Atelier.ProduitsFinis`, et de même pour `.Partage`, `.Client`, `.Tests`, y compris les `_Imports.razor`.
- À modifier : `NetPrint_Prototype.slnx` ; `src/NetPrint.Web/NetPrint.Web.csproj`, `Program.cs`, `Composants/App.razor`, `Composants/_Imports.razor`, `Compte/EndpointsAtelier.cs`, `Compte/RestrictionAtelier.cs` ; `tests/NetPrint.Architecture.Tests/ReglesAtelier.cs` (chemins des csproj), `ReglesArchitecture.cs` (la liste `Modules`) ; `InternalsVisibleTo` ; `tests/NetPrint.Parcours` si l'espace de noms y apparaît.

- [x] **Étape 1** : créer la branche `atelier/socle-versions` depuis `second/main` (après le `git fetch second` de Julien ; vérifier `git log -3 second/main`).
- [x] **Étape 2** : faire les `git mv`, puis remplacer les espaces de noms par un script Python sur les seuls fichiers déplacés et ceux listés plus haut. Contrôle : `git grep -n "NetPrint.Modules.Atelier\b" -- src tests` ne doit plus renvoyer que des `NetPrint.Modules.Atelier.ProduitsFinis…`.
- [x] **Étape 3, vérifier (Julien)** : `dotnet build` sans erreur ; `dotnet test` entièrement vert ; parcours Playwright `tests/NetPrint.Parcours/Atelier` vert ; la tablette de la société 8 est identique.
- [x] **Étape 4** : sur « go commit », committer avec le message `Atelier : le module de la tablette devient la famille Produits finis (déplacement, lot S0)`.

### Tâche 2 : socle, partie partagée et règles des versions

**Fichiers :**
- Créer `src/Modules/NetPrint.Modules.Atelier.Partage/` (csproj copié de l'ancien Partage : Razor, `SupportedPlatform browser`, seulement `Microsoft.AspNetCore.Components.Web`) : `AdressesAtelier.cs`, `FonctionAtelier.cs`, `VersionAtelier.cs`, `SessionAtelier.cs`, `IAtelier.cs`, `RefusApi.cs`, `_Imports.razor`.
- Créer `src/Modules/NetPrint.Modules.Atelier/` (csproj comme l'ancien serveur : Noyau, Web.Commun, son Partage) : `Services/VersionsAtelier.cs`.
- Créer `tests/NetPrint.Modules.Atelier.Tests/` : `VersionsAtelierTests.cs`.
- Modifier : `AdressesAtelier` et `FonctionsAtelier` de ProduitsFinis.Partage (voir les interfaces ci-dessous) ; la famille référence le Partage du socle ; `NetPrint_Prototype.slnx`.

**Interfaces :**
- Produit (Partage du socle) :
  - `public sealed record FonctionAtelier(int Rang, string Libelle, string Droit, string Adresse = "", bool Masquee = false)` avec `bool Livree`. Il est **déplacé** depuis ProduitsFinis.Partage.
  - `public sealed record VersionAtelier(string Code, string Libelle, string Famille, string AdresseMenu, IReadOnlyList<FonctionAtelier> Fonctions)`, avec `IEnumerable<FonctionAtelier> Visibles(IReadOnlyCollection<string> droits)`, qui reprend la règle de `FonctionsAtelier.Visibles`.
  - `public sealed record SessionAtelier(string Login, string Nom, int Societe, string NomSociete, string Detail, string Version, IReadOnlyList<VersionAtelier> Versions, IReadOnlyList<string> Droits)`. `Detail` est le texte affiché après le nom dans le bandeau (pour PPG : le nom du dépôt de réception). `Version` vaut `""` tant que rien n'est choisi.
  - `public interface IAtelier { Task<SessionAtelier> SessionAsync(CancellationToken ct = default); }`
  - `AdressesAtelier` (socle) : `Atelier = "/atelier"`, `ConnexionAtelier`, `CompteAtelier`, `Api = "/api/atelier"`, `Choix = "/atelier/choix"`, `ChoixVersion = "/compte/atelier/version"` (POST), et `PrefixesAtelier`. Ces préfixes couvrent `/atelier/`, `/api/atelier/`, `/compte/atelier/` et les ressources statiques actuelles. Les préfixes de famille sont donc inclus d'office (la liste actuelle est à reprendre).
- Produit (famille) : `VersionsProduitsFinis.Famille = "PRODUITS_FINIS"` et `VersionsProduitsFinis.Ppg`, une `VersionAtelier("PPG", "Produits finis", "PRODUITS_FINIS", "/atelier/produits-finis", <les 19 fonctions actuelles>)`. `FonctionsAtelier.Toutes` devient `VersionsProduitsFinis.Ppg.Fonctions`, et `FonctionsAtelier.Visibles` appelle `Ppg.Visibles`. **Pas encore** de changement à `IAtelier` ni à `SessionAtelier` de la famille : ils restent tels quels jusqu'aux tâches 3 et 4, pour que tout compile à la fin de cette tâche. En tâche 2, le `SessionAtelier` et le `IAtelier` du socle s'appellent donc provisoirement `SessionTablette` et `ITablette`, et prennent leur nom définitif en tâche 3, quand ceux de la famille disparaissent.
- Produit (socle serveur) : `public static class VersionsAtelier { public static IReadOnlyList<VersionAtelier> Autorisees(string? parametre, IReadOnlyList<VersionAtelier> connues, IReadOnlyCollection<string> droits, Action<string>? inconnu = null); }`. Résultat : les versions dont le code figure dans `parametre` (découpé sur `,`, sans espaces, sans tenir compte de la casse, sans doublons), dans l'ordre de `parametre`, et dont **au moins une fonction est visible** avec `droits`. Chaque code inconnu est passé à `inconnu`.

- [x] **Étape 1, tests** dans `VersionsAtelierTests` (deux versions de test `A` et `B`, avec des fonctions aux droits `da` et `db`) :
  - `Parametre_vide_ou_absent_aucune_version` : `Autorisees(null, …)` et `Autorisees("  ", …)` → vide.
  - `Une_version_avec_un_droit` : `("A", [A,B], ["da"])` → `[A]`.
  - `Casse_espaces_doublons` : `(" a , B ,A", [A,B], ["da","db"])` → `[A, B]`.
  - `Code_inconnu_ignore_et_signale` : `("A,ZZZ", …, ["da"])` → `[A]`, et `inconnu` reçoit `"ZZZ"`.
  - `Version_sans_droit_de_l_operateur_exclue` : `("A,B", [A,B], ["da"])` → `[A]` (point d'attention 2).
  - `Fonctions_masquees_ne_comptent_pas` : si le seul droit de l'opérateur correspond à une fonction `Masquee`, la version est exclue.
- [x] **Étape 2, vérifier (Julien)** : les tests échouent, car le type n'existe pas encore.
- [x] **Étape 3** : créer les projets et les types ci-dessus ; mettre à jour la famille (`FonctionAtelier` déplacé, `using`, références de projets).
- [x] **Étape 4, vérifier (Julien)** : `dotnet build` puis `dotnet test` : nouveaux tests verts, aucun ancien test cassé ; tablette inchangée.
- [x] **Étape 5** : sur « go commit », committer : `Atelier : socle partagé et versions de tablette (lot S0)`.

### Tâche 3 : socle serveur : base DB2, connexion, session, version, filtre de famille

**Fichiers :**
- Socle `src/Modules/NetPrint.Modules.Atelier/` :
  - `Donnees/AtelierDb2.cs` : partie commune **remontée** depuis la famille. Elle contient `OuvrirAsync`, `VerifierAsync`, `CompteAsync`, `DerniereConnexionAsync`, `NomDepotAsync` et `ParametreAsync`. On y met aussi `Lecteur.cs` et `VerrousApplicatifs.cs`. La classe devient `public class AtelierDb2(IConfiguration config, ILogger journal)` (non scellée) ; les colonnes de droits lues viennent des versions déclarées.
  - `Services/ComptesAtelier.cs` (remonté), `Services/ParametresAtelier.cs`, qui ne garde que `Domaine` et `Versions = "VERSIONS"` (les autres clés descendent dans la famille), `Services/SessionAtelierService.cs`, `Services/OperationsAtelier.cs` et `AtelierModule.cs`.
- Partage : `SessionTablette` / `ITablette` (tâche 2) prennent leur nom définitif `SessionAtelier` / `IAtelier`. L'ancien `SessionAtelier` de la famille disparaît, et l'ancien `IAtelier` de la famille devient `IProduitsFinis` (sans `SessionAsync`). Côté client, `AtelierHttp` de la famille implémente désormais `IProduitsFinis`, et `LayoutAtelier` lit la session du socle (`Nom` + `Detail`). Le reste du client bouge en tâche 4.
- Famille : `Donnees/ProduitsFinisDb2.cs` devient `internal sealed partial class ProduitsFinisDb2(…) : AtelierDb2(…)`. Les fichiers partiels `AtelierDb2.*.cs` sont renommés `ProduitsFinisDb2.*.cs`, sans autre modification. `AtelierService` est renommé `ProduitsFinisService : IProduitsFinis`, et son `SessionAsync` est retiré. On ajoute `Services/DetailSessionPpg.cs` et `Services/ControleConnexionPpg.cs`, qui reprennent la lecture et le contrôle du dépôt de réception, **à l'identique**. Enfin `ProduitsFinisModule.cs` (`AddFamilleProduitsFinis` / `MapFamilleProduitsFinis`, sur le groupe `/api/atelier` actuel, avec `ExigerFamille`).
- Socle (`NetPrint.Socle/Session/SessionNetPrint.cs`) : on ajoute `ClaimVersionAtelier = "versionAtelier"`, un paramètre `string? versionAtelier = null` à `OuvrirAsync`, et `public static string VersionAtelier(this ClaimsPrincipal u)` (qui renvoie `""` s'il n'y a pas de version).
- `NetPrint.Web` : `Compte/EndpointsAtelier.cs` (connexion par versions, POST du choix), `Compte/RestrictionAtelier.cs` (`/atelier` mène au menu de la version, à `/atelier/choix` ou à la connexion), `Program.cs`.
- `db/db2/20261208-1200_SAASPARDEF_atelier_versions.sql` : `SAASPARDEF ('ATELIER','VERSIONS','Versions de la tablette (codes séparés par des virgules)','C','','S',5)`, plus, en commentaire, l'exemple `SAASPARVAL` pour la société 8 = `PPG` (même forme que `20261207-1200`).
- Tests : `tests/NetPrint.Modules.Atelier.Tests/OperationsAtelierTests.cs`, `VersionCouranteTests.cs`.

**Interfaces :**
- Consomme : `VersionAtelier`, `VersionsAtelier.Autorisees`, `SessionAtelier`, `IAtelier` (tâche 2).
- Produit (socle serveur) :
  - `public static IServiceCollection AddModuleAtelier(this IServiceCollection s)` : socle seulement.
  - `public static IServiceCollection AddVersionAtelier(this IServiceCollection s, VersionAtelier version, IReadOnlyDictionary<string, string> colonnesDroits)` : déclare une version et ses colonnes `AUTO_*` (nom du droit → colonne de `USERS_TAB`).
  - `public static IServiceCollection AddOperationAtelier<TOperation, TDefaut>(this IServiceCollection s) where TOperation : class where TDefaut : class, TOperation`. Elle enregistre `TOperation` en scoped : l'implémentation à clé de la version courante si elle existe (`AddKeyedScoped<TOperation, TImpl>("CODE")`), sinon `TDefaut`. **Ma décision** : sans implémentation par défaut, utiliser `AddOperationAtelier<TOperation>()` ; une version sans implémentation lève alors `InvalidOperationException("Opération … non disponible pour la version …")`.
  - `public interface IVersionCourante { Task<VersionAtelier?> LireAsync(CancellationToken ct = default); }`. Elle lit la version de la session. Si la session n'a pas de version, elle calcule les versions autorisées (paramètre `VERSIONS` + droits) : avec une seule, elle la renvoie (point d'attention 1), sinon `null`. Elle renvoie aussi `null` si la version de la session n'est plus autorisée (point d'attention 4).
  - `public interface IDetailSessionAtelier { Task<string> DetailAsync(CancellationToken ct); }` : opération facultative, par défaut `""`.
  - `public interface IControleConnexionAtelier { Task<string?> ControlerAsync(int societe, CancellationToken ct); }` : facultative, appelée pour chaque version autorisée à la connexion ; un message bloque la connexion.
  - `IComptesAtelier.ConnecterAsync(string login, string motDePasse, int societe, CancellationToken ct)` renvoie désormais `(string? Erreur, string Nom, IReadOnlyList<VersionAtelier> Versions)`. Message si aucune version : « Aucune application de tablette n'est paramétrée pour la société {societe} (paramètre ATELIER / VERSIONS). » si le paramètre est vide, sinon le message actuel sur les droits `AUTO_*`.
  - `public static RouteGroupBuilder ExigerFamille(this RouteGroupBuilder g, string famille)`. Elle répond 403 avec le texte « Cette fonction n'appartient pas à l'application de tablette de la session. » si `IVersionCourante` renvoie `null` ou une autre famille.
  - API du socle : `GET /api/atelier/session` (déplacé ici, même adresse).
- Web : `POST /compte/atelier/version` (formulaire avec `code` et jeton anti-falsification). Il recalcule les versions autorisées : si le code n'en fait pas partie, il redirige vers `/atelier/choix?erreur=…` sans toucher à la session (point d'attention 5) ; sinon il rouvre la session avec `versionAtelier` et redirige vers `AdresseMenu`. À la connexion : une version → session avec cette version, redirection vers son menu ; plusieurs → session sans version, redirection vers `/atelier/choix`.

- [x] **Étape 1, tests** :
  - `OperationsAtelierTests` (avec un `ServiceCollection` et un faux `IVersionCourante`) : `Sans_implementation_de_version_la_famille_repond` ; `L_implementation_de_la_version_remplace_celle_de_la_famille` ; `Une_autre_version_garde_l_implementation_de_la_famille` ; `Sans_defaut_et_sans_version_erreur_explicite`.
  - `VersionCouranteTests` (faux paramètre et faux droits) : `Session_sans_version_et_une_seule_version_autorisee_la_prend` ; `Session_sans_version_et_deux_versions_aucune` ; `Version_de_session_retiree_du_parametre_aucune` ; `Version_de_session_autorisee_la_renvoie`.
- [x] **Étape 2, vérifier (Julien)** : les nouveaux tests échouent.
- [x] **Étape 3** : implémenter et déplacer le code comme décrit. Dans la famille, remplacer les appels à `FonctionsAtelier` et `SessionAsync` ; ne rien changer d'autre dans les règles.
- [x] **Étape 4, vérifier (Julien)** : `dotnet build` puis `dotnet test` entièrement verts, dont `ReglesConsultationTests` et les autres tests de la famille.
- [x] **Étape 5 (Julien)** : appliquer `20261208-1200_SAASPARDEF_atelier_versions.sql` sur NP11F, puis saisir `SAASPARVAL (8,'ATELIER','VERSIONS',' ','PPG',…)`.
- [x] **Étape 6** : sur « go commit », committer : `Atelier : connexion par versions, version courante et opérations remplaçables (lot S0)`.

### Tâche 4 : coque WebAssembly, menu générique et écran de choix

**Fichiers :**
- **Composants communs dans le Partage du socle**, sous `src/Modules/NetPrint.Modules.Atelier.Partage/Composants/` : `MessagesAtelier.razor`, `EcranAtelier.cs` et `MenuAtelier.razor` (nouveau, paramètre `VersionAtelier Version`, avec le rendu actuel de `PageMenu`), plus `ClientApiAtelier.cs` (envoi des requêtes et traduction des `RefusApi` / 401 / 403, extrait de `AtelierHttp`). **Ma décision** : ces composants vont dans le Partage, et non dans la coque, pour qu'une famille n'ait jamais à référencer la coque. Le Partage n'utilise que `Microsoft.AspNetCore.Components.Web` et `System.Net.Http`, qui tournent dans le navigateur.
- **Coque**, à créer : `src/Modules/NetPrint.Modules.Atelier.Client/` (projet `BlazorWebAssembly`, comme l'ancien client), qui référence le Partage du socle et la bibliothèque Razor de la famille. On y remonte `RoutesAtelier.razor` (`AdditionalAssemblies` = assembly de la famille), `LayoutAtelier.razor` (bandeau : `Nom` + ` – Detail` si non vide) et `Program.cs` (services du socle + `AjouterProduitsFinis`). On y crée `Services/AtelierHttp.cs` (`IAtelier`, sur `ClientApiAtelier`) et `Ecrans/PageChoix.razor` (`@page "/atelier/choix"`).
- **Famille** : `NetPrint.Modules.Atelier.ProduitsFinis.Client.csproj` devient une bibliothèque Razor (`Microsoft.NET.Sdk.Razor`, `SupportedPlatform browser`), qui référence seulement le Partage du socle et son propre Partage. `PageMenu.razor` devient `<MenuAtelier Version="VersionsProduitsFinis.Ppg" />`. `ProduitsFinisHttp` (l'ex-`AtelierHttp`) passe par `ClientApiAtelier`. On ajoute `public static IServiceCollection AjouterProduitsFinis(this IServiceCollection s)`.
- `NetPrint.Web` : références vers la coque et la famille ; `App.razor` et `Program.cs` (`AddAdditionalAssemblies` : coque + famille).
- Écran de choix : titre de l'opérateur ; un gros bouton par version de `SessionAtelier.Versions` (libellé de la version) ; chaque bouton est un `<form method="post" action="/compte/atelier/version">` avec `code` caché et le jeton anti-falsification, sur le modèle de la déconnexion existante ; `erreur` en paramètre de requête est affiché par `MessagesAtelier`. Il est accessible depuis le menu (« Changer d'application ») seulement si `Versions.Count > 1`.
- Chargement différé des familles : **reporté au lot SA1**, où la deuxième famille arrive (avec une seule famille, il n'apporte rien). Le noter dans la conception (§ 6.6).

- [x] **Étape 1** : déplacer et créer les fichiers comme décrit.
- [x] **Étape 2, vérifier (Julien)** : `dotnet build`, `dotnet test` (dont `ReglesAdresses` côté WebAssembly), parcours Playwright de l'atelier vert, et un essai manuel sur la société 8 en fenêtre privée : bandeau identique (nom – dépôt), menu identique, pas d'écran de choix. L'écran de choix sera vraiment essayé en SA1 (`PPG,STOCKSARTICLES` pour la société 8). Ici, Julien vérifie seulement que `/atelier/choix`, ouvert à la main, affiche le bouton « Produits finis » et que ce bouton mène au menu.
- [x] **Étape 3** : sur « go commit », committer : `Atelier : coque WebAssembly commune, menu par version et choix de l'application (lot S0)`.

### Tâche 5 : tests d'architecture de l'atelier

**Fichiers :** `tests/NetPrint.Architecture.Tests/ReglesAtelier.cs`, `ReglesArchitecture.cs`.

- [x] **Étape 1, tests** :
  - `ReglesArchitecture.Un_module_ne_reference_que_les_contrats_des_autres_modules` : un module `NetPrint.Modules.Atelier.<Famille>` peut aussi référencer `NetPrint.Modules.Atelier` (le socle). Le socle et la famille sont ajoutés à `Modules`.
  - `Le_socle_de_l_atelier_ne_reference_aucune_famille` : aucune assembly `NetPrint.Modules.Atelier.*` (hors `.Partage`) n'est référencée par `NetPrint.Modules.Atelier`.
  - `Une_famille_ne_reference_pas_une_autre_famille`.
  - `Une_version_ne_depend_pas_d_une_autre_version` : NetArchTest ; les types de `…Versions.<A>` n'ont aucune dépendance vers `…Versions.<B>`. En S0, il n'y a qu'une version : le test doit passer et rester utile dès SA1. Le placement de PPG dans `Versions/Ppg/` concerne `DetailSessionPpg` et `ControleConnexionPpg`.
  - `Le_client_de_l_atelier_ne_depend_que_des_partages_et_des_familles` (remplace l'ancien test) : la coque ne référence que des `*.Partage` et des `*.Client` de familles ; un client de famille ne référence que des `*.Partage`, jamais la coque ; aucun ne référence `FrameworkReference` ; les `PackageReference` sont limitées comme aujourd'hui.
  - `Une_session_d_atelier_ne_voit_que_les_fonctions_de_la_tablette` : les données sont générées à partir des `Fonctions` de toutes les versions déclarées (adresses livrées) et de leur `AdresseMenu`, en plus de la liste actuelle des cas refusés ; `/atelier/choix` et `/compte/atelier/version` sont autorisés.
- [x] **Étape 2, vérifier (Julien)** : `dotnet test` vert. Contre-épreuve : ajouter temporairement une `ProjectReference` interdite dans la famille, constater l'échec du test, puis la retirer.
- [x] **Étape 3** : sur « go commit », committer : `Atelier : règles d'architecture du socle, des familles et des versions (lot S0)`.

### Tâche 6 : documentation et vérification finale

**Fichiers :** `docs/guide-technique/fondations/atelier.md` (structure socle / famille / version, ajout d'une version, résolution des opérations, paramètre `VERSIONS`, écran de choix) ; `docs/atelier/conception-tablettes-sscc.md` (§ 6.6 : chargement différé reporté à SA1 ; § 7 : S0 fait) ; `docs/avancement.md` ; `docs/suivi-prod/a-faire/production.md` ; `mkdocs.yml` (LF) : nav « Tablettes SSCC » avec la conception et ce plan ; commentaires d'en-tête des csproj (rôle de chaque projet).

- [x] **Étape 1** : rédiger la documentation.
- [x] **Étape 2, vérifier (Julien)** : `mkdocs build --strict` sans avertissement ; tous les tests verts ; parcours Playwright vert ; essai manuel de la tablette sur la société 8 (connexion, menu, une consultation, une déclaration de fabrication sur le jeu d'essai), identique à avant S0. Vérifier aussi qu'une tablette déjà connectée avant le déploiement continue sans se reconnecter (point d'attention 1).
- [x] **Étape 3** : sur « go commit », committer : `Atelier : documentation du socle et des versions (lot S0)`. Mettre à jour `claude/etat-courant.md`.
