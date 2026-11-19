# Vue d'ensemble

## Ce qu'on construit

NetPrint existe aujourd'hui sous trois formes : des programmes RPG et des écrans DDS sur l'IBM i, des projets WinDev
(un exécutable par application : ConsultationDevis, GestionArticles, EnvoideFactures…) et le menu MenuNetprint.

Le prototype remplace progressivement les projets WinDev par **une seule application web** :

- écrite en **C#** sur **.NET 10** ;
- avec des écrans **Blazor** (rendu « Interactive Server », expliqué dans [Blazor](blazor.md)) ;
- qui lit et écrit **les mêmes tables DB2** que le WinDev et le RPG, dans la bibliothèque NP11F de l'AS400 de test.
  PostgreSQL viendra plus tard, module par module.

Tout le monde ouvre la même adresse dans son navigateur. Il n'y a rien à installer sur les postes.

!!! tip "WinDev"
    Chaque projet WinDev devient un **module** de l'application. Au lieu de plusieurs exécutables qui partagent des
    collections de procédures, il y a une seule application, découpée en projets C# qui ont chacun un rôle précis.

## La solution, projet par projet

On ouvre `NetPrint_Prototype.slnx` dans Visual Studio. Une **solution** (`.slnx`) regroupe des **projets** (`.csproj`).
Chaque projet produit une DLL.

```mermaid
flowchart TB
    Web["NetPrint.Web<br/>l'application : Program.cs, connexion, accueil, menu"]
    subgraph Modules
        Ventes["Modules.Ventes"]
        Production["Modules.Production"]
        Logistique["Modules.Logistique"]
        Facturation["Modules.Facturation"]
    end
    Contrats["Modules.*.Contrats<br/>ce qu'un module expose aux autres"]
    Commun["NetPrint.Web.Commun<br/>composants d'écran partagés"]
    Noyau["NetPrint.Noyau<br/>métier partagé : sociétés, tiers, articles…"]
    Socle["NetPrint.Socle<br/>technique : session, DB2, incidents"]

    Web --> Modules
    Web --> Commun
    Modules --> Contrats
    Modules --> Commun
    Modules --> Noyau
    Commun --> Noyau
    Noyau --> Socle
```

Une flèche « A → B » veut dire : **A utilise B**. Le sens est toujours le même, de haut en bas.

| Projet | Rôle | Exemples |
| --- | --- | --- |
| `src/NetPrint.Web` | L'application qu'on lance. Démarrage, page de connexion, accueil, barre d'application. | `Program.cs`, `Connexion.razor`, `MainLayout.razor` |
| `src/NetPrint.Web.Commun` | Composants d'écran réutilisés par tous les modules. | dialogues, notifications, titres de colonnes triables, bouton « … » (F4) |
| `src/NetPrint.Socle` | Technique pure, **aucune règle métier**. | session, utilisateur connecté, accès DB2, journal des incidents |
| `src/NetPrint.Noyau` | Métier partagé par plusieurs modules. | sociétés (AA0007), tiers, articles, listes de choix, messagerie |
| `src/Modules/NetPrint.Modules.Xxx` | Un module métier : ses écrans, ses règles, son SQL. | Ventes, Production, Logistique, Facturation |
| `src/Modules/NetPrint.Modules.Xxx.Contrats` | La « vitrine » d'un module : ce que les autres modules ont le droit d'appeler. | `IConsultationDevis` |
| `src/NetPrint.AppHost` | Lanceur de développement (tableau de bord Aspire). | — |
| `tests/…` | Un projet de tests par module, plus les tests d'architecture et du Socle. | voir [Les tests](tests.md) |

D'autres projets servent ponctuellement : `NetPrint.Reprise` (copie DB2 vers PostgreSQL), `NetPrint.ConversionOffres`
(conversion des offres RTF en DOCX).

## À l'intérieur d'un module : trois dossiers

Chaque module est rangé de la même façon :

```
NetPrint.Modules.Ventes/
  Ecrans/     les écrans (.razor) : ce que l'utilisateur voit
  Services/   les règles métier : contrôles, calculs
  Donnees/    le SQL : lecture et écriture dans DB2
  VentesModule.cs   le branchement du module dans l'application
```

Un écran appelle un service, le service appelle les données. **Jamais l'inverse, et jamais en sautant une étape.**

```mermaid
flowchart LR
    E["Écran<br/>ConsultationDevis.razor"] --> S["Service<br/>ConsultationDevisService"] --> D["Données<br/>ConsultationDevisDb2"] --> DB[("DB2<br/>NP11F")]
```

!!! tip "WinDev"
    Dans un projet WinDev, on trouve souvent dans le code d'un bouton à la fois le contrôle des saisies, la requête SQL
    et le remplissage de la table. Ici, ces trois choses sont dans **trois fichiers différents**. C'est plus de fichiers,
    mais chacun est court, se teste seul, et le même service sert à l'écran, à l'API et aux tests.

Le [fil rouge](fil-rouge-recherche-devis.md) suit ce chemin sur un vrai exemple.

## Les règles de la solution

Elles sont dans le [README](https://github.com/axilog-net/Netprint_Prototype#readme). Les voici avec leur raison d'être.

| Règle | Pourquoi |
| --- | --- |
| **Module → Noyau → Socle**, dans ce sens seulement. | Le Socle et le Noyau ne savent rien des modules : on peut ajouter ou retirer un module sans les toucher. |
| **Deux modules ne se référencent jamais.** Un module n'utilise que les `.Contrats` d'un autre. | Production appelle `IConsultationDevis` (le contrat) sans connaître le SQL des Ventes. Les Ventes peuvent changer leur SQL sans casser la Production. |
| **Écrans minces** : règles dans `Services/`, SQL dans `Donnees/`. | Les règles se testent sans écran, et le passage à PostgreSQL ne touchera que `Donnees/`. |
| **La société vient toujours de la session** (`IUtilisateurCourant`). | Un utilisateur ne peut pas voir une autre société en modifiant une adresse ou un appel d'API. |
| **SQL paramétré** (`?`), jamais de valeur saisie collée dans la requête. | Protège contre l'injection SQL, et DB2 réutilise le plan d'exécution. |
| **Charte d'interface** : rien n'est chargé à l'ouverture, pas de pagination (au plus 10 000 lignes), pas d'`alert` ni de `confirm`. | Même comportement dans tous les écrans, pas de requête lourde inutile. |

Les quatre premières règles sont **vérifiées automatiquement** par les tests d'architecture : une infraction fait échouer
la compilation sur GitHub. Voir [Les tests](tests.md).

## Démarrer

1. Ouvrir `NetPrint_Prototype.slnx` dans Visual Studio.
2. Choisir le projet de démarrage **NetPrint.Web** (clic droit → *Définir comme projet de démarrage*).
3. F5. L'application s'ouvre sur http://localhost:5100.

La chaîne de connexion DB2 est dans les *user secrets* (des réglages gardés sur le poste, hors du dépôt).
Sans IBM i, le **mode démo** accepte n'importe quelle connexion : voir le README, § Démarrer.

## Réglages communs à tous les projets

Trois fichiers à la racine s'appliquent à toute la solution :

- `Directory.Build.props` : .NET 10, `Nullable` activé (voir [Le C#](csharp-pour-windev.md#les-valeurs-nulles)), `using` implicites ;
- `Directory.Packages.props` : **les versions** de toutes les bibliothèques externes (paquets NuGet), au même endroit.
  Les `.csproj` citent un paquet sans sa version ;
- `.editorconfig` : le style du code, appliqué par Visual Studio au formatage (Ctrl+K, Ctrl+D).

Les principales bibliothèques externes :

| Paquet | Sert à |
| --- | --- |
| `System.Data.Odbc` | parler à DB2 par le pilote ODBC IBM i Access |
| `Npgsql` | parler à PostgreSQL (plus tard) |
| `QuestPDF` | produire les PDF (devis, ARC, BL, factures) |
| `DocumentFormat.OpenXml` | lire et écrire des `.docx` (offres) |
| `ExcelDataReader`, `ClosedXML` | lire et écrire des fichiers Excel |
| `xunit`, `bunit`, `NSubstitute`, `NetArchTest.Rules` | les tests |
