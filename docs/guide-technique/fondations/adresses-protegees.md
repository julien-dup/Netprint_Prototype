# Adresses protégées et droits d'accès

Décision de Julien du 27/11/2026 : **un utilisateur ne doit pas pouvoir ouvrir un document en tapant son adresse**,
et un représentant limité ne voit que ses devis, même par la barre d'adresse. Deux protections se cumulent :

1. **le contrôle des droits côté serveur**, dans chaque service (la vraie barrière) ;
2. **les adresses protégées** : une adresse qui porte un identifiant ne circule qu'en jeton, lisible seulement par
   l'utilisateur qui l'a reçue.

## 1. Droits côté serveur

| Contrôle | Où | Règle |
| --- | --- | --- |
| Société | `EndpointsCompte` (connexion, changement de société) | Ligne `PRT000P1` au programme `STE` + n° de société sur 4 chiffres (`STE0008`), celle du profil (`AGROUP` à blanc), sinon celle de son groupe (`AI00F.AGROUP`, `AUSR` à blanc) : société **interdite si l'option Total (`AOPT01`) vaut `**`**, comme pour tout programme. Sans ligne ou sans `**` : autorisée. Recette du 27/11 : la réactivation garde la ligne et vide ses options (PRT810, lui, refuse dès que la ligne existe). `IDroitsSocietes` du Noyau, qui interroge la source des droits (`ISourceDroits.SocieteAutoriseeAsync` ; ancien système : `SocietesAnciennesDb2`, voir droits.md, « Connexion et sociétés »). |
| Société des données | chaque `Donnees/` | Toujours la société de la session (`IUtilisateurCourant`), jamais celle de l'adresse (règle 4). |
| Représentant limité | services des modules | `B000F.ILIMIT = 'O'` pour le profil : il ne voit que les documents de son représentant (`RREPR`). |
| Programme du module | `ModulesAutorises` : menu, accueil, recherche ; écrans (`MainLayout`) ; API (`AdressesProtegeesWeb`) | Chaque module déclare son ou ses programmes `PRT000P1` dans `DescriptionModule.Programme` (programme 5250 et/ou code `PCxxx` de l'application WinDev remplacée) : option Total `**` sur l'un d'eux = module masqué, écrans et API refusés. Lecture : `IDroits` pour un module converti, `IDroitsProgrammes` du Noyau pour les autres (profil, sinon groupe ; dans le 5250, contrôlé par le menu, PRTAUTO). Options fines dans les services, par `IDroits` (devis : `DroitsDevis`, DEV100 : Création, Modification, Visualisation, Édition), OPR (`ReglesOpr`, OPR100), facturation (FAC150, FAC200, FAC210, PCFACAUTO…). |

Représentant limité dans les devis :

- **liste** : le filtre Représentant est prérempli avec le sien et reste saisissable ; un autre représentant est refusé
  au chargement (« Votre profil ne peut consulter que les devis du représentant … ») ;
- **fiche, saisie, récapitulatif, offre, décomposition, contrôle du calcul, compléments** : un devis d'un autre
  représentant est « inexistant ou non accessible », même par son adresse ;
- **création et copie** : son représentant (et son taux de commission) remplace celui de la fiche client ;
  l'enregistrement refuse un autre représentant.

## 2. Adresses protégées (jetons)

Une adresse **à identifiant** est celle d'un écran dont le `@page` a un paramètre (`/ventes/devis/{Numero:int}/…`),
ou d'une API qui en a un (`/api/ventes/devis/{numero:int}/…/recapitulatif`). Elle devient :

- `j/<jeton>` pour un écran ;
- `api/j/<jeton>` pour une API (PDF, fichier) ;
- ce qui suit le `?` reste en clair (`j/<jeton>?mode=hypothese`).

Le jeton chiffre **la société, le profil et le chemin clair** avec la protection des données d'ASP.NET
(`JetonsAdresses`, Socle). **Rien n'est stocké** : le jeton est recalculé à chaque fois avec la clé du trousseau,
le même que celui du cookie de session (`DataProtection:Dossier`).

| Situation | Résultat |
| --- | --- |
| Lien ou `NavigateTo` interne vers une adresse claire à identifiant | converti en jeton par `MainLayout` (rien à faire dans les écrans) |
| Lien ouvert dans un nouvel onglet, clic du milieu, retour de connexion (requête venue de NetPrint : `Sec-Fetch-Site: same-origin`) | redirigé vers le jeton |
| Adresse claire tapée, favori, lien collé ou venu d'un mail | **refusé** (« Adresse non autorisée ») |
| Jeton modifié ou inventé | « Ce lien n'est pas valide… » |
| Jeton ouvert par un autre profil ou dans une autre société | refusé de la même façon : pas d'échange de liens |
| Favori d'un jeton, F5 | fonctionne pour le même profil, tant que le trousseau de clés existe |

À savoir pour l'exploitation :

- **le dossier des clés (`DataProtection:Dossier`) doit être fixé et sauvegardé** : s'il est perdu, tous les liens
  et favoris deviennent invalides et tout le monde est déconnecté ;
- ASP.NET renouvelle la clé tous les 90 jours et garde les anciennes : les vieux favoris restent valables ;
- plusieurs serveurs : ils partagent le même dossier de clés.

### Pièces

| Pièce | Rôle |
| --- | --- |
| `Socle/Session/JetonsAdresses.cs` | chiffre (`Proteger`), contrôle et déchiffre (`Clair`), lit sans contrôle (`Lisible`) |
| `Web.Commun/TableRoutes.cs` | écrans à identifiant : savoir si une adresse est à protéger, retrouver l'écran d'un jeton |
| `NetPrint.Web/Composants/Pages/PageJeton.razor` | `/j/{jeton}` : contrôle puis affiche l'écran demandé avec ses paramètres |
| `NetPrint.Web/Composants/Layout/MainLayout.razor` | convertit la navigation interne en jeton |
| `NetPrint.Web/Compte/AdressesProtegeesWeb.cs` | requêtes HTTP : `api/j/` déchiffré, adresse claire redirigée ou refusée |

### Programmes des modules (27/11, liste PRT000P1 relue avec Julien)

Depuis le 08/12/2026, les Commandes clients, le Tableau de bord EDI et tous les modules de Ventes (Devis, Disponibilité,
Articles, Produits, Proformas, Clients), la Facturation, puis le 09/12 la Logistique et les dossiers de fabrication, sont convertis au service unique de droits : ils déclarent un `DroitAcces`
(`commandes.acceder`, `edi.acceder`, `devis.acceder`, `facturation.acceder`…) qui se lit sur les programmes ci-dessous, et non plus
`DescriptionModule.Programme` (voir [droits.md](droits.md)).

| Module | Programmes PRT000P1 |
| --- | --- |
| Devis | `DEV100`, `PCCONSDEVI` |
| Commandes clients | `DOS500`, `DOSMEN` |
| Disponibilité articles | `PCNAVIG` |
| Tableau de bord EDI | `PCTABBORDE` |
| Articles | `PCCONSART` |
| Produits | `MOD500` |
| Proformas | `PCPROFORMA` |
| Bons de livraison | `PCCONSBL`, `EXP010` |
| Livraisons à effectuer | `PCLIVREFF` |
| Ordres de préparation | `OPR100` |
| Facturation | `PCCONSFACT`, `FAC080` |
| Dossiers de fabrication | `DOSMEN` (menu « Commandes Clients / Fabrications ») |
| Clients | aucun programme : droit `clients.acceder`, toujours permis (`ToujoursPermis`) |
| Pré-BL palettes | aucun code identifié (exception de `ReglesAdresses`) |

## Règles pour les développements

1. **Un nouvel écran ou une nouvelle API à identifiant est protégé tout seul** : rien à ajouter. Mettre les identifiants
   dans le chemin (`@page "/…/{Numero:int}"`), **pas après le `?`** (qui reste en clair).
2. **Chaque service derrière un écran ou une API à identifiant contrôle les droits** : société de la session et
   représentant limité (`RepresentantImposeAsync`). Le jeton n'en dispense pas.
3. **Ne jamais lire `Navigation.Uri` brute** dans un écran : l'adresse peut être un jeton. Lire
   `JetonsAdresses.Lisible(Navigation.ToBaseRelativePath(Navigation.Uri))` (vérifié par `ReglesAdresses`).
4. **Un `NavigationLock` qui compare l'adresse cible** ignore une adresse claire à identifiant (elle revient
   aussitôt sous forme de jeton) et compare l'adresse lisible : voir `PageDossier` (Production).
5. **Pas de lien construit à la main vers un autre hôte**, ni de `window.open` d'une adresse à identifiant hors
   d'un clic de l'utilisateur.
6. **Tout nouveau module déclare son ou ses programmes PRT000P1** (`DescriptionModule.Programme`) **ou, s'il est converti
   au service unique de droits, son droit d'accès** (`DescriptionModule.DroitAcces` et ses `Droits`, sans `Programme` :
   voir [droits.md](droits.md)) : le menu, les écrans et les API du module suivent alors l'option Total (ou le droit
   d'accès) sans rien coder ; les options fines (Création, Modification, Visualisation, Édition…) se contrôlent dans ses
   services (par `IDroits` pour un module converti). Sans code identifié : l'ajouter aux exceptions de `ReglesAdresses`
   avec la raison (le test `Chaque_module_declare_son_programme_PRT000P1` échoue sinon).
7. Un gabarit d'adresse nouveau (autre contrainte que `int`, `long`, texte, facultatif) : l'ajouter à `TableRoutes`
   (le test `Chaque_ecran_a_identifiant_est_retrouve_depuis_son_adresse_claire` échoue sinon).

Tests : `tests/NetPrint.Architecture.Tests/ReglesAdresses.cs`.

## Inventaire du 27/11/2026

Adresses à identifiant (toutes protégées par jeton) : 45 écrans et 26 API.

| Module | Écrans | API | Représentant limité |
| --- | --- | --- | --- |
| Ventes, devis | fiche, saisie, offre | offre, récapitulatif, envois, documents | contrôlé (fiche, saisie, offre, récapitulatif, décomposition, contrôle, compléments) |
| Ventes, commandes, EDI, proformas, produits, clients | fiches, saisie, lancement, passage en commande | ARC, envois, proformas, documents | contrôlé (services Commandes, EDI, Proformas, Produits, Vue client) |
| Logistique | BL, pré-BL, OPR | PDF, préparation, envois | contrôlé à la lecture (BL, OPR, préparation) |
| Facturation | facture, saisie | PDF | contrôlé à la lecture (consultation des factures) |
| Production | dossier et ses onglets | outils, formes, ARC, éditions | contrôlé (liste, fiche, onglets, éditions ; copie et renouvellement depuis le 27/11) |

Les documents joints (`api/…/documents/{id}`) sont lus par leur identifiant : à vérifier module par module que le
document appartient à la société et, si besoin, au représentant.
