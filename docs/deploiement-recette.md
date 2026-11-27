# Déploiement en recette — VM AXI-SAAS (IIS)

*30/10/2026. Notre application (`NetPrint.Web`) **remplace le Portail NetPrint** à la racine du site IIS. GestionOutils reste dans sa sous-application `/gestionoutils`.*

## 1. Ce qui change par rapport au Portail

| | Portail (avant) | NetPrint.Web (maintenant) |
|---|---|---|
| Racine du site `/` | NetPrint.Portail.Api (React) | **NetPrint.Web** (Blazor) : connexion, accueil, Devis |
| `/gestionoutils` | sous-application | **inchangée** |
| Connexion unique | cookie `NetPrint.Session`, clés `C:\SAAS\ClesSession` | **identique** : même cookie, mêmes informations de session, même nom de clés `NetPrint` |
| Pool IIS de la racine | `NetPrintPortail` | on **garde ce pool** (et sa chaîne de connexion DB2) |

Fichiers ajoutés au projet pour la recette :

- `src/NetPrint.Web/web.config` :
  - `inheritInChildApplications="false"`, sinon `/gestionoutils` hériterait du module ASP.NET Core de la racine et ne démarrerait plus.
- `src/NetPrint.Web/appsettings.Production.json` :
  - dossier des clés `C:\SAAS\ClesSession`, indispensable pour partager la session avec GestionOutils ;
  - tuile « Gestion des outils plats » sur l'accueil.
- **Accueil** :
  - affiche les tuiles des applications externes ;
  - gère `?retour=…`. Quand GestionOutils n'a pas de session, il renvoie vers `/` ; une fois connecté, l'utilisateur revient dans GestionOutils.

## 2. Vérifications sur AXI-SAAS (une seule fois)

1. **Hosting Bundle .NET 10** : déjà installé, puisque le Portail et GestionOutils sont en .NET 10.
2. **Pilote ODBC IBM i Access** : déjà installé, puisque le Portail se connecte à l'IBM i.
3. **WebSocket** (indispensable pour Blazor Server, sinon l'écran est lent ou se reconnecte sans cesse) :
   - *Gestionnaire de serveur → Ajouter des rôles et fonctionnalités → Serveur Web (IIS) → Serveur Web → Développement d'applications → **Protocole WebSocket***.
4. **Chaîne de connexion DB2** du Portail, à retrouver avant d'écraser quoi que ce soit :
   - *Gestionnaire IIS → Pools d'applications → NetPrintPortail → Paramètres avancés*, ou *Éditeur de configuration → `system.applicationHost/applicationPools` → variables d'environnement*. Cherche `ConnectionStrings__Db2`.
   - Sinon, regarde dans le dossier du Portail s'il existe un `appsettings.Production.json` qui contient `ConnectionStrings`. **Copie son contenu avant l'étape 4** : notre publication contient son propre `appsettings.Production.json`, qui l'écraserait.
5. **Chemin physique du site** : *Gestionnaire IIS → Sites → (le site) → Paramètres de base*. C'est le dossier du Portail qui sera écrasé.

## 3. Publier depuis Visual Studio (poste de développement)

*Clic droit sur **NetPrint.Web** → Publier → Dossier* :

- configuration **Release** ;
- framework **net10.0** ;
- mode **dépendant du framework** ;
- runtime **win-x64**, ou Portable ;
- dossier `C:\SAAS\Publication\NetPrint`.

Ou en ligne de commande, depuis `C:\SAAS\NetPrint_Prototype` :

```powershell
dotnet publish src\NetPrint.Web -c Release -o C:\SAAS\Publication\NetPrint
```

Contrôle : le dossier contient `NetPrint.Web.dll`, `web.config`, `appsettings.json`, `appsettings.Production.json` et `wwwroot`.

## 4. Installer sur AXI-SAAS

1. **Arrêter l'application** : *Gestionnaire IIS → Pools d'applications → NetPrintPortail → Arrêter*. Cela libère les DLL verrouillées.
2. Facultatif, pour garder une porte de sortie : zipper le dossier du Portail.
3. **Vider le dossier du Portail**, sauf `logs` si tu veux garder l'historique, puis y copier tout le contenu de `C:\SAAS\Publication\NetPrint`.
   - **Ne pas toucher** au dossier de GestionOutils ni à `C:\SAAS\ClesSession`.
4. **Chaîne DB2** :
   - si elle était dans une variable du pool, il n'y a rien à faire ;
   - si elle était dans l'ancien `appsettings.Production.json`, ajoute la section `ConnectionStrings` dans le nouveau :
     ```json
     "ConnectionStrings": { "Db2": "<chaîne reprise du Portail>" }
     ```
5. **Droits d'écriture** :
   - créer le dossier `App_Data` dans le dossier du site et donner **Modifier** à `IIS AppPool\NetPrintPortail`. Les préférences d'affichage des grilles y sont enregistrées (`App_Data\preferences`).
   - Le droit **Modifier** sur `C:\SAAS\ClesSession` existe déjà pour ce pool.
   - créer `C:\SAAS\Journal` et donner **Modifier** au même pool : journal des incidents (`Journal:Dossier` de appsettings.Production.json), fichiers gardés 90 jours.
6. **Démarrer** le pool `NetPrintPortail`.
7. **Clés de chiffrement** (sessions et adresses protégées `j/…`, règle 7 du 27/11) :
   - `appsettings.Production.json` : `"DataProtection": { "Dossier": "C:\\SAAS\\ClesSession" }` renseigné (vide = clés
     dans un dossier temporaire du pool, perdues au recyclage : déconnexions et liens invalides) ;
   - le dossier contient au moins un `key-….xml` après la première connexion ; droit **Modifier** du pool dessus ;
   - essai : se connecter, recycler le pool, F5 sur un écran `j/…` : la session et l'écran doivent rester ;
   - **sauvegarder ce dossier** avec `appsettings.Production.json` et `Logos` : s'il est perdu, tous les liens et favoris
     deviennent invalides et tout le monde est déconnecté.

## 5. Recette

1. `https://<AXI-SAAS>/` → écran de connexion NetPrint → accueil avec deux tuiles : **Devis** et **Gestion des outils plats**.
2. Tuile Devis : recherche, détail, compléments (tableau des prix, récapitulatif PDF, documents, décomposition…).
3. Tuile Gestion des outils plats : GestionOutils s'ouvre **sans nouvelle connexion**.
4. Ouvrir directement `https://<AXI-SAAS>/gestionoutils/` dans une fenêtre privée → écran de connexion NetPrint → après connexion, retour dans GestionOutils.
5. « Se déconnecter » dans l'une des applis ferme la session dans les deux.

## 6. En cas de problème

| Symptôme | Cause probable | Correction |
|---|---|---|
| Erreur 500.19 ou 500.30 au démarrage | web.config, ou chaîne DB2 absente | passer `stdoutLogEnabled="true"` dans `web.config`, créer `logs`, relancer, lire `logs\stdout_*.log` |
| `/gestionoutils` en erreur 500 depuis la mise à jour | sous-application qui hérite du module de la racine | vérifier que le `web.config` de la racine contient bien `inheritInChildApplications="false"` |
| GestionOutils redemande la connexion | clés différentes | même dossier `C:\SAAS\ClesSession` des deux côtés (appsettings.Production.json de NetPrint, appsettings.json de GestionOutils) |
| Bandeau « reconnexion » qui revient sans cesse | WebSocket absent | installer le protocole WebSocket (§ 2.3) |
| Préférences de grille non enregistrées | droits sur `App_Data` | § 4.5 |
| Un écran plante (cadre rouge « Cet écran a rencontré une erreur ») | erreur du programme | noter le n° **INC-…** affiché (ou « Copier le rapport »), puis menu utilisateur → **Journal des incidents**, ou les fichiers du jour `C:\SAAS\Journal\incidents-AAAA-MM-JJ.txt` (lisible) / `.jsonl` (détail) |
| « écriture dans C:\SAAS\Journal impossible » en tête du Journal des incidents | dossier absent ou droits du pool | créer `C:\SAAS\Journal` et donner le droit **Modifier** au pool `IIS AppPool\NetPrintPortail`, comme pour `C:\SAAS\ClesSession` ; en attendant, les erreurs restent dans l'Observateur d'événements (Application, source « .NET Runtime ») |

**Retour arrière** : arrêter le pool, remettre le contenu du zip du Portail, puis redémarrer le pool.

## Documentation (site MkDocs, mis à jour automatiquement)

Le site de documentation est servi par IIS sous **`/documentation`**, depuis `C:\SAAS\Documentation`. Il est republié
tout seul à chaque fusion dans `main` et chaque matin de semaine (workflow `.github/workflows/documentation.yml`) : GitHub
construit le site, puis un **runner GitHub Actions installé sur la VM** le copie dans `C:\SAAS\Documentation`.

### Une fois : l'application IIS

1. Créer `C:\SAAS\Documentation`.
2. *Gestionnaire IIS → Pools d'applications → Ajouter un pool* : nom `Documentation`, version CLR **Aucun code managé**.
3. *Sites → (site NetPrint) → clic droit → **Ajouter une application*** : alias `documentation`, pool `Documentation`,
   chemin `C:\SAAS\Documentation`. Bien une **application** : un répertoire virtuel hériterait du module ASP.NET Core de
   NetPrint et les pages partiraient vers Blazor.
4. Droits du dossier : **Lecture et exécution** pour `IIS_IUSRS` et `IUSR` (machine locale).

### Une fois : le runner sur la VM

Le runner est un service Windows qui interroge GitHub (connexion **sortante** HTTPS vers github.com uniquement).

1. Sur GitHub : *axilog-net/Netprint_Prototype → Settings → Actions → Runners → **New self-hosted runner***, système
   **Windows**, architecture **x64**. La page affiche les commandes à copier, avec un jeton valable une heure.
2. Sur la VM, dans PowerShell **en administrateur** :
   ```
   mkdir C:\actions-runner ; cd C:\actions-runner
   # coller ici les commandes « Download » de la page GitHub (Invoke-WebRequest… puis Expand-Archive…)
   .\config.cmd --url https://github.com/axilog-net/Netprint_Prototype --token <JETON> --labels recette --name AXI-SAAS --runasservice
   ```
   Laisser les autres réponses par défaut (groupe, dossier de travail, compte du service). Le service s'appelle
   `actions.runner.axilog-net-Netprint_Prototype.AXI-SAAS` et tourne sous le compte Service réseau.

   **Windows en français** : le service est enregistré sous « AUTORITE NT\SERVICE RÉSEAU » et ne démarre pas
   (« Cannot start the service », erreur 1068). Le réenregistrer sous le nom anglais du même compte, puis le démarrer
   (le `cmd /c` est nécessaire : PowerShell ne transmet pas le `""` vide) :
   ```
   cmd /c 'sc.exe config "actions.runner.axilog-net-Netprint_Prototype.AXI-SAAS" obj= "NT AUTHORITY\NetworkService" password= ""'
   Start-Service "actions.runner.axilog-net-Netprint_Prototype.AXI-SAAS"
   ```
3. Donner à ce compte le droit d'écrire dans le dossier du site. Le compte est désigné par son identifiant `*S-1-5-20`,
   valable dans toutes les langues (`icacls` ne reconnaît pas « NT AUTHORITY\NETWORK SERVICE » sur un Windows français) :
   ```
   icacls C:\SAAS\Documentation /grant "*S-1-5-20:(OI)(CI)M"
   ```
4. Sur GitHub, *Settings → Actions → Runners* : le runner **AXI-SAAS** apparaît **Idle** (vert).
5. Premier essai : *Actions → Documentation → **Run workflow*** sur `main`. Les deux étapes (`site`, puis `recette`) doivent
   passer au vert, et `https://<VM>/documentation/` montrer le site à jour.

### Si la publication ne se fait pas

| Symptôme | Cause probable |
| --- | --- |
| L'étape `recette` reste « Waiting for a runner » | service du runner arrêté (*services.msc*), ou VM sans accès à github.com |
| L'étape `recette` échoue sur robocopy (« Accès refusé ») | droit **Modifier** manquant sur `C:\SAAS\Documentation` (étape 3) |
| Le site ne change pas | cache du navigateur : Ctrl+F5 |

Ce qui est mis à jour automatiquement : le journal (général et par module) et toutes les pages fusionnées dans `main`.
L'avancement et le « reste à faire » restent écrits à la main : ils changent quand quelqu'un les modifie et fusionne.

## Déploiement de l'application sur bouton

Une fois le runner installé (section précédente), la mise en recette de NetPrint.Web se fait depuis GitHub, sans se
connecter à la VM : *Actions → **Déploiement recette** → **Run workflow***, branche `main`, motif facultatif
(« correctifs recette du 20/11 »). Workflow : `.github/workflows/deploiement-recette.yml`.

Ce qu'il fait :

1. sur une machine GitHub : `dotnet publish`. Les tests ne sont pas relancés pour `main`, qui les a passés à la fusion
   (`build.yml`) ; pour une autre branche, ils tournent d'abord, et si un test échoue rien n'est déployé ;
2. sur la VM : arrête le pool IIS `NetPrintPortail` (l'application s'arrête et libère ses DLL ; GestionOutils, dans son
   propre pool, continue), copie la nouvelle version, redémarre le pool ;
3. vérifie que la page de connexion répond.

**Ce qui n'est jamais touché** sur la VM : `appsettings.Production.json` (chaîne DB2, dossiers), `Logos`, `App_Data`
(préférences des grilles), `logs`. Ces fichiers ne sont pas dans le dépôt : une nouvelle clé de configuration de
production se reporte toujours à la main.

**Avant de cliquer** :

- prévenir les testeurs : la coupure dure environ 30 secondes (IIS répond « Service indisponible »), et un écran ouvert
  perd ce qui n'est pas enregistré ;
- appliquer d'abord les **scripts SQL** de `db/db2/` dont la nouvelle version a besoin : le workflow ne les passe pas.

La version en place est notée dans `version-deployee.txt`, à la racine du dossier du site (branche, commit, date, auteur,
motif). Le bouton accepte aussi une autre branche que `main`, pour faire essayer un lot en recette avant sa fusion : à
réserver aux cas voulus.

### Une fois : réglages

1. **Chemin du site** : sur GitHub, *Settings → Secrets and variables → Actions → onglet **Variables** → New repository
   variable* : nom `DOSSIER_SITE_NETPRINT`, valeur = chemin physique du site NetPrint (*Gestionnaire IIS → Sites →
   le site → Paramètres de base*). Le workflow refuse de copier si ce dossier ne contient pas `NetPrint.Web.dll`.
   Pour retrouver ce chemin (PowerShell sur la VM) :
   ```
   Import-Module WebAdministration ; [Environment]::ExpandEnvironmentVariables((Get-Website -Name "GestionOutils").PhysicalPath)
   ```
   Sur AXI-SAAS (19/11/2026) : `C:\inetpub\NetPrint\NetPrintPortail\app`.
2. **Pool IIS** : `NetPrintPortail` par défaut. S'il change, créer la variable `POOL_SITE_NETPRINT` avec son nom.
3. **Compte du runner** : pour arrêter et redémarrer un pool IIS, le service du runner doit tourner sous **LocalSystem**
   (Service réseau n'en a pas le droit, et ne pouvait pas non plus retirer le fichier `app_offline.htm` de la première
   version du workflow). PowerShell administrateur sur la VM :
   ```
   sc.exe config "actions.runner.axilog-net-Netprint_Prototype.AXI-SAAS" obj= LocalSystem
   Restart-Service "actions.runner.axilog-net-Netprint_Prototype.AXI-SAAS"
   ```
   LocalSystem a tous les droits sur la VM : tout workflow du dépôt qui vise le runner « recette » s'exécute avec ces
   droits. Acceptable pour une VM de recette et un dépôt privé ; ne jamais donner l'écriture sur le dépôt à l'extérieur.

### Si le déploiement échoue

| Symptôme | Cause probable |
| --- | --- |
| « Variable DOSSIER_SITE_NETPRINT absente » | réglage 1 pas fait |
| « ne contient pas NetPrint.Web.dll » | mauvais chemin dans la variable |
| « Le pool … ne s'est pas arrêté » ou erreur sur `Stop-WebAppPool` | runner pas sous LocalSystem (réglage 3), ou mauvais nom de pool (réglage 2) |
| Échec de robocopy, « Accès refusé » | DLL encore verrouillée : relancer le workflow |
| « L'application ne répond pas » ou HTTP 500 | voir l'Observateur d'événements (Application) et `C:\SAAS\Journal` ; souvent une clé manquante dans `appsettings.Production.json` ou un script SQL non passé |
| La recette répond « Service indisponible » (503) après un échec | pool resté arrêté : *Gestionnaire IIS → Pools d'applications → NetPrintPortail → Démarrer* |
