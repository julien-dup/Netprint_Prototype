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

Commencer par `--paliers 1 --minutes 1 --visible` pour vérifier le parcours. Ctrl+C arrête l'essai et affiche le bilan.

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

- Les 50 navigateurs tournent sur le poste qui lance l'essai : surveiller son processeur et sa mémoire. S'il sature, les
  durées mesurées sont celles du poste, pas du serveur.
- Tous les utilisateurs ont le même profil et la même société.
- Le parcours ne couvre que la consultation ; les enregistrements (commandes, BL, factures) demandent un essai à part, sur des
  données d'essai.
