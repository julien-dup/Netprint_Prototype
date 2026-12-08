# Essai de charge

Pilote des navigateurs sans affichage (Playwright, Chromium), un par utilisateur simulé, contre une application NetPrint
déployée. Blazor Server passe par un circuit SignalR par onglet : un outil qui n'envoie que des requêtes HTTP ne chargerait
que la page de connexion.

Ce n'est pas un projet de tests : `dotnet test` ne le lance pas.

## Ce que fait chaque utilisateur

1. Connexion (sa propre session).
2. En boucle, sur les écrans Commandes, Devis, Factures et Dossiers :
   - ouverture de l'écran, par navigation dans le circuit comme un clic dans le menu ;
   - recherche sur un mois pris au hasard dans les deux dernières années ;
   - ouverture de la première fiche par double-clic (sauf Devis).
3. Une pause au hasard entre deux gestes (5 à 15 s par défaut).

**Lecture seule** : aucun enregistrement. L'essai charge quand même l'IBM i de test, partagé : prévenir l'autre développeur
et choisir un créneau.

La durée mesurée est celle que ressent l'utilisateur : du geste jusqu'à ce que l'écran ait fini de changer (plus
d'indicateur « Chargement… », puis 300 ms sans modification, retirées de la mesure).

## Lancer

Une fois par poste, installer le navigateur :

```powershell
dotnet build tests/NetPrint.Charge
powershell -ExecutionPolicy Bypass -File tests\NetPrint.Charge\bin\Debug\net10.0\playwright.ps1 install chromium
```

Tous les utilisateurs simulés se connectent depuis la même adresse : l'application doit être démarrée avec la limite de
connexion relevée, sinon seules les 5 premières sessions de chaque minute s'ouvrent :

```powershell
# sur le serveur de l'application, avant son démarrage
$env:Authentification__EssaisParMinute = "1000"   # l'essai ouvre plus de 5 sessions par minute (limite de connexion : 5 par défaut)
```

Sous IIS, la même valeur va dans les variables d'environnement du site (`web.config`, `<environmentVariables>`) ou dans
`appsettings.json` (`"Authentification": { "EssaisParMinute": 1000 }`), à remettre ensuite.

Puis :

```powershell
$env:NETPRINT_CHARGE_MDP = Read-Host "Mot de passe"      # jamais sur la ligne de commande ni dans le dépôt
dotnet run --project tests/NetPrint.Charge -- --url http://serveur:5100 --profil PROFIL --societe 8
```

Le certificat du serveur n'est pas contrôlé : une adresse `https://` avec un certificat interne convient.

| Option | Défaut | Rôle |
|---|---|---|
| `--url` | obligatoire | adresse de l'application |
| `--profil`, `--societe` | obligatoires | profil IBM i et société de connexion ; tous les utilisateurs simulés ouvrent une session avec ce profil |
| `--compte` | vide | compte général de la page de connexion |
| `--paliers` | `10,25,50` | nombres d'utilisateurs successifs |
| `--ecrans` | `Commandes,Devis,Factures,Dossiers` | écrans du parcours ; à réduire si la version déployée n'en a pas un |
| `--minutes` | `15` | durée de chaque palier |
| `--pause` | `5-15` | pause entre deux gestes, en secondes ; `0-0` pour chercher le point de rupture |
| `--delai` | `60` | au-delà, le geste compte comme une erreur |
| `--sortie` | `charge-<date>.csv` | mesures détaillées |
| `--visible` | non | affiche les navigateurs (mise au point, peu d'utilisateurs) |
| `--renouveler` | `0` (jamais) | recharge l'application (comme un F5, nouveau circuit) toutes les N boucles du parcours ; mesuré comme « Rechargement de l'application » |
| `--postes`, `--poste`, `--depart` | `1`, `1`, aucun | essai réparti sur plusieurs postes (voir plus bas) |
| `--fusionner` | | bilan de plusieurs fichiers de mesures réunis (voir plus bas) |

Commencer par `--paliers 1 --minutes 1 --visible` pour vérifier le parcours. Ctrl+C arrête l'essai et affiche le bilan.

Chromium est lancé sans carte graphique ni images : l'essai ne regarde pas l'écran.

## Mémoire du poste qui lance l'essai

L'essai du 15/11 s'est arrêté faute de mémoire sur le poste (16 Go). Toutes les 30 s, l'outil relève dans
`<sortie>-memoire.csv` : mémoire des navigateurs Chromium (et nombre de processus), de l'outil et de son pilote, mémoire libre
du poste, taille moyenne et maximale des pages (tas JavaScript, nombre d'éléments). Le relevé est aussi affiché dans la ligne
des 30 s ; sous 1 Go libre, un avertissement signale que les durées mesurées sont faussées.

Lecture :
- la mémoire des navigateurs monte à chaque nouvel utilisateur puis reste stable : coût fixe par utilisateur (environ 200 Mo
  mesurés le 26/11). Fermer les autres applications, ou répartir l'essai sur deux postes ;
- elle grossit avec le temps à nombre d'utilisateurs constant, et la taille des pages aussi : les pages enflent. `--renouveler 10`
  recharge l'application régulièrement (et c'est à signaler : un utilisateur réel garde son onglet ouvert toute la journée) ;
- elle reste stable mais la mémoire libre fond : un autre programme du poste (application locale, Visual Studio).

## Essai réparti sur plusieurs postes

Quand un poste ne suffit pas : chaque poste lance l'outil avec les mêmes options, la même heure de départ, et son numéro.
Les paliers restent comptés sur l'ensemble : `--paliers 10,25,50 --postes 2` fait 5, 13 puis 25 navigateurs
sur le poste 1 et 5, 12 puis 25 sur le poste 2.

```powershell
# poste 1                                                    # poste 2
... --paliers 10,25,50 --postes 2 --poste 1 --depart 14:30   ... --paliers 10,25,50 --postes 2 --poste 2 --depart 14:30
```

Les horloges des postes du domaine sont synchronisées : la montée (un utilisateur par seconde, en alternance) et les paliers
restent alignés ; un poste parti en retard le signale. Les fichiers portent l'heure de départ et le numéro du poste
(`charge-<date>-<heure de départ>-poste1.csv`). Bilan d'ensemble :

```powershell
dotnet run --project tests/NetPrint.Charge -- --fusionner charge-20261127-1430-poste1.csv charge-20261127-1430-poste2.csv
```

## Ce qu'il faut relever pendant l'essai

Le bilan donne, par palier et par geste : nombre, erreurs, médiane, 95e centile, maximum.

Sur le serveur de l'application (outil `dotnet-counters`, `dotnet tool install -g dotnet-counters`) :

```powershell
dotnet-counters collect --name NetPrint.Web --refresh-interval 5 --format csv -o compteurs.csv `
    --counters System.Runtime,Microsoft.AspNetCore.Hosting,Microsoft.AspNetCore.Components.Server.Circuits
```

Sous IIS (VM de recette), l'application tourne dans le processus `w3wp` de son pool : remplacer `--name NetPrint.Web` par
`--process-id <numéro>` (colonne PID des processus de travail dans le Gestionnaire IIS).

À regarder : longueur de la file du pool de fils (doit rester proche de 0), nombre de fils, mémoire, circuits ouverts.

Sur l'IBM i, le nombre de connexions ouvertes par le compte de service (à comparer à `Db2:ConnexionsSimultanees`) :

```sql
SELECT COUNT(*) FROM TABLE(QSYS2.ACTIVE_JOB_INFO(JOB_NAME_FILTER => 'QZDASOINIT')) WHERE AUTHORIZATION_NAME = 'COMPTE';
```

Dans les journaux de l'application : les avertissements d'attente d'une connexion DB2 (plafond atteint).

## Limites

- Les navigateurs tournent sur le ou les postes qui lancent l'essai : surveiller leur processeur et leur mémoire (relevé
  ci-dessus). S'ils saturent, les durées mesurées sont celles des postes, pas du serveur.
- Tous les utilisateurs ont le même profil et la même société.
- Le parcours ne couvre que la consultation ; les enregistrements (commandes, BL, factures) demandent un essai à part, sur des
  données d'essai.
