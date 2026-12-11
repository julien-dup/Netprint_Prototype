# Application tablette « StocksArticles PETREL » : analyse (10/12/2026)

*Lot PET0, sans code. Sources : projet WinDev Mobile `C:\Mes Projets Mobile\stockArticlePET\StocksArticlesPET` (fenêtres
`.wdw` en mode texte ; le dossier parent `stockArticlePET` contient l'ancienne version binaire du projet, non lue), comparé
fenêtre par fenêtre à `C:\Mes Projets Mobile\StocksArticles` ; service PHP `rest_netprint/articles_controllerPET.php`
(surcouche, 14 points d'appel) comparé fonction par fonction à `articles_controller.php` ; `custom.ini` de l'installation
`rest_netprint_PHP_Doc` (société 31, PETREL). *(supposé)* = déduit, non vérifié.*

Contexte : troisième version de tablette SSCC, deuxième de la **famille Stocks articles** ([analyse de StocksArticles](analyse.md),
[conception](../conception-tablettes-sscc.md)). C'est une version **spéciale pour PETREL** (société 31) de StocksArticles :
code de version `PET` (conception § 6.4), libellé **« Stocks articles PETREL »**.

## 1. En bref

- **Même menu, mêmes 13 fonctions, mêmes droits `AUTO_*`, même connexion** que StocksArticles : `FEN_Menu`, `FEN_Connexion`
  et 27 autres fichiers (fenêtres, classes, procédures) sont identiques au code près. Tout ce que la famille sait faire sert tel quel.
- Les écarts sont **concentrés sur le conditionnement** (fonction 7) : type de carton choisi à la création, carton ou palette,
  poids proposé, hauteur de la palette, **clôture de l'OPR** (nouveau bouton, avec un courriel à l'assistante), étiquette
  carton avec la référence client propre au client et l'unité de vente.
- Trois petits écarts ailleurs : la lecture de l'OPR (`PETgetOpr` : ordre des lignes, commentaires sur 4 lignes, référence
  client), le **programme de réédition de l'étiquette SSCC** (`DOS155NAV` au lieu de `DOS159NAV`) et la **préparation
  jusqu'à 160 unités** d'un coup (la famille en accepte 100).
- Paramètres : ceux de la famille, avec les valeurs de PETREL (§ 6). Rien de nouveau en base : les colonnes
  `PROD_COLISAGE.MATIERE_CARTON` et `HAUTEUR_PALETTE` existent déjà (lues par le module Logistique).

## 2. Écarts de la tablette (WinDev)

Comparaison du code de toutes les fenêtres (`.wdw`), classes (`.wdc`) et procédures globales (`.wdg`) des deux projets.
Une seule fenêtre en plus : `FEN_ChoixTypeCarton`. Aucune en moins.

| Fonction | Fenêtres | Écart PETREL |
|---|---|---|
| 3 Sortie de stock – Prépa | SortieStockPrepa1, 3 | Lecture de l'OPR par `PETgetOpr` ; **commentaires de l'OPR non affichés** ; écran de scan avec **160 lignes** prêtes (au lieu d'une ligne ajoutée à chaque scan) et doublon d'un même scan ignoré |
| 7 Conditionner | ConditionnementUnites1 à 5, FI_Unites, **FEN_ChoixTypeCarton** | **Nouveau carton** : choix du type de carton dans une liste (`PETgetMatieresCarton`), puis `PETajouteCarton` avec la matière ; liste des cartons avec le type et l'indication palette ; **clôture d'un carton** : poids proposé (`calculePoidsCarton`), obligatoire, et **hauteur de palette** obligatoire si le carton est une palette ; **bouton de clôture de l'OPR** (`PETclotureOPR`), qui referme l'écran ; commentaires de l'OPR affichés seulement s'ils contiennent autre chose que des espaces et retours à la ligne |
| 8 Contenu d'un conditionnement | ContenuConditionnement1 | Lecture de l'OPR par `PETgetOpr` |
| 9 Informations unité | InformationsUnite2 | Réédition par `PETediteEtiquetteSSCC` |
| 13 Inventaire SSCC | InventaireSSCC1 | Code de 9 caractères accepté (« code barre à 9 caractères chez PETREL ») : déjà le cas dans la famille (partie fixe `PARTIEFIXESSCC`) |
| Toutes | CEntite, CEmplArticle | Quantité d'une unité décimale : déjà le cas dans la famille |

Les autres écarts relevés sont sans effet : nom de la vérification du format de réponse (`"PETgetOpr"` au lieu de `"getOpr"`,
copié dans des écrans qui n'appellent pas l'OPR), espaces, casse, seuil d'agencement pour téléphone.

## 3. Écarts du service PHP

Le serveur de PETREL charge les classes `ArticlesController`, puis `ArticlesControllerGRAPPG`, puis `ArticlesControllerPET`
(`index.php`) : une adresse définie deux fois prend **la dernière** (`RestServer::addClass`). La surcouche PET remplace donc,
pour PETREL, neuf services de la base en plus de ses cinq services `PET…`.

| Service | Écart avec la base |
|---|---|
| `PETgetOpr` (au lieu de `getOpr`) | Lignes triées par **commande puis article** (base : article puis commande) ; commentaires = les 4 lignes `OETXT1` à `OETXT4` séparées par des retours à la ligne (base : une ligne) ; **référence client propre** `SPF022.ARREF` (article + client du dossier) en plus de `ARFIMP` ; par carton : **type** (`MATIERE_CARTON`, désignation `C000F.GNOM`, « AUCUN » sans type) et **palette** (`C000F.GTYPEMB = '2'`) ; par unité : référence client propre et **unité de vente** (`SPF010.AUNITE`) |
| `PETgetMatieresCarton` (nouveau) | Matières de la société avec `C000F.GSTAT3 = 'CAR'` (code `RMATIE`, désignation `GNOM`), plus « AUCUN » (000000). Sans session |
| `PETajouteCarton` (au lieu de `ajouteCarton`) | Écrit aussi `MATIERE_CARTON` (0 si aucun) |
| `clotureCarton` (remplacé) | Écrit aussi `HAUTEUR_PALETTE` (0 par défaut) |
| `calculePoidsCarton` (nouveau) | Poids proposé = somme sur les unités du carton de `quantité × SPF010.APDSU / SPF010.AEMBP` (si `AEMBP` > 0), **plus le poids à vide** de la matière du carton (`C000F.GPDSUN`) |
| `PETclotureOPR` (nouveau) | Refus si un carton de l'OPR est ouvert (« il reste n cartons ouverts »), si une unité de l'OPR n'est pas dans un carton ou pas au statut 4 (« n unités non conditionnées »), si une ligne d'article stocké (`SPF010.ASTK = 'O'`) n'est pas entièrement préparée (`OPR015.ODQTEA > ODQPREP` : « n lignes à préparer »). Sinon : **courriel** à l'assistante de chaque commande de l'OPR (`AI00F.ACMELE` du profil `OPR010.OEPROF`), objet « Clôture OPR n », corps : opérateur, client, commandes, articles, quantités préparées. **Rien n'est écrit en base** : la clôture est un contrôle suivi d'un courriel |
| `editeEtiquetteCarton` (remplacé) | Référence client propre si elle existe (sinon `ARFIMP`) ; quantité suivie de l'unité de vente ; quantité sans décimales si elle est entière |
| `PETediteEtiquetteSSCC` (au lieu de `editeEtiquetteSSCC`) | Programme **`DOS155NAV`** (base : `DOS159NAV`), même paramètre (société sur 4 + SSCC) |
| `ajouteUnitesDansCarton` (remplacé) | Messages d'erreur sans le détail technique : sans effet |
| `getEntite`, `getUnitesEmplacements`, `retireUnitesCarton`, `supprimeCarton`, `ouvreCarton` (remplacés) | Texte identique |

Les services remplacés de PETREL n'ont pas le contrôle des statuts ajouté à la base le 11/11/2026 (`controleStatutsSSCC`) :
la famille le fait déjà pour toutes ses versions, on le garde *(supposé : pas de raison de l'enlever pour PETREL)*.

## 4. Ce qui sert tel quel

Fonctions 1, 2, 4, 5, 6, 10, 11, 12 et 13 : **aucun écart**, ni dans la tablette ni dans les services qu'elles appellent
(`controleSSCC`, `genere…`, `inventaireSSCC`, `pointeSSCC` restent ceux de la base). Fonctions 3, 8 et 9 : la famille, avec la
lecture de l'OPR et la réédition de PETREL. Fonction 7 : la famille, enrichie (§ 5).

## 5. Comment le reprendre

Règle de la conception : une version remplace des **opérations entières** de sa famille par des services à clé rangés dans
`Versions/Pet/` ; jamais de `if (version == …)` dans le code commun.

| Écart | Proposition |
|---|---|
| Version `PET` | `VersionAtelier("PET", "Stocks articles PETREL", famille Stocks articles, même menu, mêmes fonctions)` ; `AddVersionAtelier` ; `ReglesAtelierVersions.Versions` ; `VERSIONS` = `PET` pour la société 31 |
| Réédition de l'étiquette SSCC | Opération remplaçable de la famille (programme `DOS159NAV`), remplacée pour `PET` (`DOS155NAV`) |
| Lecture de l'OPR (ordre, commentaires, référence client) | Opération remplaçable « lire l'OPR » ; la version PET ajoute le tri, les 4 lignes de commentaires et la référence client propre. Affichage des commentaires : propriété de la version (préparation : non ; conditionnement : oui si non vides) *(proposition)* |
| Nombre d'unités par opération | Donnée de la version (100 pour STOCKSARTICLES, 160 pour PET) plutôt qu'une constante de la famille *(proposition)* |
| Types de carton, palette, poids proposé, hauteur de palette | **Écran propre à la version** pour la création et la clôture d'un carton (API `/api/atelier/stocks-articles/pet/…`, `ExigerVersion("PET")`) ; écriture de `MATIERE_CARTON` et `HAUTEUR_PALETTE` ; la famille garde son écran pour STOCKSARTICLES |
| Clôture de l'OPR | Fonction propre à la version (bouton dans l'écran de conditionnement de PET) ; courriel par la messagerie de NetPrint (`NetPrint.Noyau.Messagerie`) |
| Étiquette carton | Opération remplaçable « contenu de l'étiquette » : référence client propre, unité de vente |

## 6. Paramètres de la société 31

> **Mise à jour du 11/12** : le `custom.ini` lu ici (installation `rest_netprint_PHP_Doc`) n'est **pas celui de PETREL en
> production**. Les vraies valeurs (`customPET.ini` fourni par Julien) sont dans [PET1 § 2](analyse-PET1.md) : partie fixe
> **310102026**, `EMPLMS` PROD, `MVTTRANSFERT` TR, `MVTPREPA` SP, `MVTDESTRUCTION` SD, étiquettes carton dans `/home/PET/carton`.
> Le tableau ci-dessous est gardé pour mémoire.

`custom.ini` de l'installation `rest_netprint_PHP_Doc` (société 31), comparé aux défauts de SAASPARDEF (domaine `ATELIER`) :

| custom.ini | Clé | PETREL (31) | Défaut | À saisir |
|---|---|---|---|---|
| `depotPrincipal` / `depotSurplus` | `DEPOTPRINCIPAL` / `DEPOTSURPLUS` | 1 / 2 | 1 / 2 | non |
| `emplacementMS` | `EMPLMS` | 888 | 888 | non |
| `emplacementPrepa` | `EMPLPREPA` | PREPA | PREPA | non |
| `emplacementPREBL` | `EMPLPREBL` | PREPA | DESTOCK | **oui** (non utilisé par la famille, pour la cohérence) |
| `typeStockPF` | `TYPESTOCKPF` | P1 | P1 | non |
| `partieFixeSSCC` | `PARTIEFIXESSCC` | **123456789** | (vide) | **oui** (à confirmer : valeur d'exemple ?) |
| `mouvementTransfert` / `mouvementPrepa` | `MVTTRANSFERT` / `MVTPREPA` | TD / TP | TD / TP | non |
| `mouvementSortieSimple` / `mouvementDestruction` | `MVTSORTIESIMPLE` / `MVTDESTRUCTION` | SS / DU | SS / DU | non |
| `depotsDeprecies[]` | `DEPOTSDEPRECIES` | 4, 24 | 4 | **oui** : `4,24` |
| `cheminPDFCarton`, `etiquetteCartonLargeur` / `Hauteur` | `DOSSIERETIQCARTON`, `ETIQCARTONL` / `H` | /home/etiquettesCAB, 100 / 100 | idem | non |
| `nomSociete` / `villeSociete` | `ETIQEXPNOM` / `ETIQEXPVILLE` | PETREL / 45305 PITHIVIERS CEDEX | (vide) | **oui** |
| — | `VERSIONS` | `PET` | (vide) | **oui** |

## 7. Lots proposés

| Lot | Contenu | Pourquoi dans cet ordre |
|---|---|---|
| **PET1** Version et lectures ✅ 10/12 ([détail](analyse-PET1.md)) | Version `PET` (menu, droits, `VERSIONS` de la société 31) ; réédition `DOS155NAV` ; lecture de l'OPR de PETREL (tri, commentaires, référence client) ; 160 unités par opération ; paramètres de la société 31 | Ouvre la version : 12 fonctions sur 13 utilisables tout de suite |
| **PET2** Cartons de PETREL ✅ 11/12 ([détail](analyse-PET2.md) : particularités de la version plutôt qu'un écran propre) | Type de carton (`C000F` `CAR`), carton ou palette, poids proposé, hauteur de palette, étiquette carton (référence client propre, unité de vente) | Le cœur de l'écart ; dépend de PET1 |
| **PET3** Clôture de l'OPR ✅ 11/12 ([détail](analyse-PET3.md), bilan § 5) | Contrôles (cartons ouverts, unités non conditionnées, lignes à préparer) et courriel à l'assistante | Indépendant des étiquettes ; demande la messagerie de la société 31 |

Chaque lot : analyse `analyse-PETx.md`, tests de règles, essai sur une tablette de la société 31.

## 8. Points ouverts (Julien)

1. **Code de version** : `PET` (conception, liste des codes vérifiée par les tests d'architecture) avec le libellé « Stocks
   articles PETREL » ; ou renommer le code en `PETREL` ?
2. ~~`PARTIEFIXESSCC`~~ : **310102026** (`customPET.ini` de PETREL, 11/12 ; 123456789 venait d'un autre `custom.ini`).
3. **160 unités** en préparation chez PETREL : à garder pour la version seulement, ou à étendre à toute la famille ?
4. **Courriel de clôture d'OPR** : la messagerie de NetPrint est-elle paramétrée pour la société 31 (serveur SMTP, expéditeur) ?
5. **Recette** : la société 31 a-t-elle des données en base de recette (OPR, unités, comptes `USERS_TAB`, matières `CAR` dans
   C000F) pour essayer ?
