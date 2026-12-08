# Tablettes de gestion de stock par unités (SSCC) : conception

_Rédigé le 08/12/2026 ; découpage validé par Julien le 08/12/2026._

## 1. Intention

Six applications tablette WinDev (Android) gèrent aujourd'hui le stock par unités SSCC pour des groupes de sociétés différents. Toutes passent par un serveur PHP (`rest_netprint`, `rest_netprintGRA`, `rest_nortier`). Elles sont reprises dans le prototype comme **une seule tablette d'atelier** (client WebAssembly sous `/atelier`). Chaque groupe de sociétés y retrouve **sa version**, avec ses propres écrans et ses propres règles. Ce sont surtout le contrôle et la saisie des SSCC qui diffèrent d'une version à l'autre.

La première version, **Produits finis PPG**, est livrée (lots T0 à T6, `analyse-produits-finis-ppg.md`). La suivante est **StocksArticles**.

Le but de ce document : que les cinq versions suivantes coûtent le moins possible, sans qu'une évolution demandée par un client puisse casser la version d'un autre.

## 2. Les six versions

| Version (code) | Projet WinDev (`C:\Mes Projets Mobile`) | Services PHP | Famille | Société |
|---|---|---|---|---|
| `PPG` (fait) | `ProduitsFinisPPG` | `rest_netprint/articles_controllerGRAPPG.php` (GRA + surcouche `PPG…`) | Produits finis | 8 (PRINTOR) |
| `GRAPHIDECOR` | `ProduitsFinisGraphiDecor` | `rest_netprintGRA/articles_controllerGRA.php` | Produits finis | 29 |
| `CFP` | `ProduisFinisCFP` | `rest_netprintGRA/articles_controllerGRA.php` + `articles_controllerCFP.php` (surcouche `CFP…`) | Produits finis | 20 (sans doute pas encore en base) |
| `STOCKSARTICLES` | `StocksArticles` | `rest_netprint/articles_controller.php` | Stocks articles | 8 (PRINTOR) |
| `PET` | `stockArticlePET\StocksArticlesPET` | `articles_controller.php` + `articles_controllerPET.php` (surcouche `PET…`) | Stocks articles | 31 (PETREL) |
| `PALETTE` | `StocksArticlesPalette` | `rest_nortier/articles_palettes_controller.php` (services `AP…`) | Palette | 1 |

La société 8 (PRINTOR) a accès à deux versions : `PPG` et `STOCKSARTICLES`. Toutes les sociétés sont sur DB2 (réponses de Julien du 08/12).

### Ce que la comparaison des sources a montré (08/12)

On a comparé, service par service, le texte des fonctions PHP de même rôle :

- **Produits finis.** PPG, GraphiDecor et CFP ont le même menu (19 boutons, mêmes droits `AUTO_*`). Sur ~30 services, GraphiDecor est **identique à 100 %** à PPG. Les écarts portent sur la connexion, le contrôle SSCC (99 %), le picking du pré-BL (83 %), la fiche d'expédition (73 %) et la reprise de stock (80 %). CFP reprend GRA, mais son contrôle SSCC est **très différent** (49 %) et il a son propre circuit de pré-BL et de préparation : liste des palettes, détail, clôture et déclôture de la préparation, palettes expédiées. GraphiDecor et CFP ont aussi des fenêtres de plus que PPG : `InformationsUnite3`, sorties-destruction détail / global, `FEN_Prepa` pour CFP.
- **Stocks articles.** StocksArticles et PET ont le même menu (13 boutons, mêmes droits). PET appelle les services de base, sauf l'OPR, les cartons (type de carton, matières, calcul du poids), la clôture de l'OPR et l'étiquette SSCC (`PET…`).
- **Palette.** Elle a un menu propre (13 boutons : ranger / déplacer, retour magasin, sortie prépa et picking…) et utilise les services `AP…`. Plusieurs de ces services sont déjà repris dans PPG : dépôts, entrée simple, sortie, transferts de dépôt détail et global.
- **Point commun aux six.** La connexion se fait par `USERS_TAB` (MD5), la session par `SESSIONS` (8 heures), et le menu est filtré par des colonnes `AUTO_*`. Chaque famille lit des colonnes différentes de la même table.
- **À noter.** `rest_nortier/articles_controller.php` est une copie modifiée de celui de `rest_netprint` : sortie à 65 %, reprise de stock à 64 %, transfert de dépôt à 82 %.

## 3. Objectifs, non-objectifs, anti-objectifs

**Objectifs**
- Un seul socle (connexion, session, droits, menu, isolation, coque WebAssembly, composants, primitives DB2) écrit une fois pour les six versions.
- Le code identique dans une famille n'est écrit qu'une fois. Ce qui diffère est **isolé dans la version** qui en a besoin.
- La version est choisie par la société, sans valeur en dur. Une société à deux versions passe par un écran de choix.
- Ajouter une version = ses écrans, ses règles, ses droits, sans toucher aux autres versions.

**Non-objectifs**
- Changer le comportement de PPG. L'extraction du socle (S0) est un déplacement de code, vérifié par les tests et le parcours Playwright existants.
- Reprendre le PHP tel quel. Comme pour PPG, on reprend les règles, en C#, sur DB2.
- Un moteur de règles paramétrable (tableaux d'options, scripts). Les écarts entre versions sont du code.
- Le paysage. La tablette reste en portrait.

**Anti-objectifs : ce qui serait un échec même si ça marche**
- Une correction pour un client qui modifie le comportement d'une autre version.
- Des `if (version == …)` à l'intérieur d'une opération commune.
- Une version qui en référence une autre.
- Une tablette qui affiche les fonctions d'une version que la société n'a pas.

## 4. Contraintes (reprises du projet)

- .NET 10, Blazor. La tablette est un client WebAssembly sous `/atelier` (`RoutesAtelier`, `LayoutAtelier`). L'API est `/api/atelier`, ouverte aux seules sessions d'atelier. `RestrictionAtelier` limite une session d'atelier aux adresses de l'atelier (`docs/guide-technique/fondations/atelier.md`).
- Le client WebAssembly ne référence ni le Socle, ni le Noyau, ni un projet serveur (test `ReglesAtelier`).
- DB2 : une transaction par opération ; unités lues avec `WITH RS USE AND KEEP EXCLUSIVE LOCKS` ; programmes IBM i appelés par `QSYS2.QCMDEXC` ; toute table écrite est journalisée.
- Réglages métier dans `SAASPARDEF` / `SAASPARVAL` (domaine `ATELIER`), jamais en dur.
- Règle 7 : adresses protégées ; un écran ne lit jamais `Navigation.Uri` brute.
- Charte de la tablette : composants propres (pas de Web.Commun), mêmes classes CSS, portrait, corps qui défile.
- Pas de compilation dans la session : Julien compile et teste. Pas de commit sans « go commit ».

## 5. Approches étudiées

| Approche | Pour | Contre | Retenue |
|---|---|---|---|
| **Une branche Git par version** | Indépendance apparente | Le code diverge ; chaque correction du socle est à reporter six fois, avec conflits | Non |
| **Six applications indépendantes** (client, API, connexion à part) | Isolation totale | Socle T0 refait six fois, ainsi que ses tests et ses règles d'isolation ; ~95 % de code identique recopié dans une famille | Non |
| **Une application paramétrée** (options par version dans un code unique) | Un seul code | Les règles de contrôle SSCC divergent trop (CFP à 49 %) ; le code se remplit de conditions et chaque correction risque de toucher les autres | Non |
| **Socle + familles + versions qui remplacent des opérations entières** | Code commun écrit une fois, écarts isolés, cohérent avec la façon dont le PHP est déjà organisé (base + surcouche `PPG…` / `CFP…` / `PET…`) | Demande d'extraire le socle de PPG d'abord (lot S0) | **Oui** (Julien, 08/12) |

## 6. Conception

### 6.1 Trois niveaux

```
Atelier (socle des six)
 │  connexion USERS_TAB / SESSIONS, droits, choix de la version, menu générique, isolation (RestrictionAtelier),
 │  coque WebAssembly (layout, MessagesAtelier, saisie d'un SSCC, fiche d'unité), primitives DB2
 │  (lecture d'unité, mouvements A700F / A900F, appels IBM i, verrous), services AP… communs
 │
 ├─ Famille Produits finis   : écrans + opérations GRA (Kimmel, palettes, pré-BL, expédition…)
 │     ├─ PPG         : remplace contrôle SSCC, picking pré-BL, reprise
 │     ├─ GRAPHIDECOR : remplace peu de choses
 │     └─ CFP         : remplace contrôle SSCC, pré-BL, préparation ; écrans en plus
 ├─ Famille Stocks articles  : écrans + opérations (OPR, cartons, mise en stock magasin / surplus, transferts)
 │     ├─ STOCKSARTICLES
 │     └─ PET         : remplace OPR, cartons, étiquette SSCC
 └─ Famille Palette          : écrans + opérations AP… (une seule version : PALETTE)
```

### 6.2 Projets (dans `src/Modules`)

| Projet | Rôle | Référence |
|---|---|---|
| `NetPrint.Modules.Atelier` | Socle serveur : comptes, session, droits, choix de version, API commune, primitives DB2, opérations communes (AP…) | Socle, Atelier.Partage |
| `NetPrint.Modules.Atelier.Partage` | Contrats communs : adresses, `FonctionAtelier`, `VersionAtelier`, fiche d'unité, refus | rien |
| `NetPrint.Modules.Atelier.Client` | Coque WebAssembly : `RoutesAtelier`, `LayoutAtelier`, menu, écran de choix, composants communs | Atelier.Partage |
| `NetPrint.Modules.Atelier.<Famille>` | Serveur de la famille : opérations, accès DB2 propre, endpoints, **et ses versions** (`Versions/<Code>/`) | Atelier, <Famille>.Partage |
| `NetPrint.Modules.Atelier.<Famille>.Partage` | Contrats de la famille | Atelier.Partage |
| `NetPrint.Modules.Atelier.<Famille>.Client` | Écrans de la famille et ceux des versions (`Versions/<Code>/`), bibliothèque Razor | Atelier.Client, <Famille>.Partage |

`<Famille>` vaut `ProduitsFinis`, `StocksArticles` ou `Palette`. Cela fait 3 projets pour le socle et 3 par famille.

**Ma décision : les versions sont des dossiers et des espaces de noms dans leur famille, pas des projets à part.** Raison : six versions à trois projets chacune donneraient 18 projets de plus, dont la plupart ne contiendraient que quelques classes. L'étanchéité est garantie par un test d'architecture sur les espaces de noms (§ 6.7). Si une version grossit au point de le justifier, on la sort dans son propre projet sans rien changer au reste.

### 6.3 Comment une version remplace une opération

- Dans une famille, chaque opération qui peut différer est une **interface**. Exemples : `IControleSscc`, `IAjoutCarton`, `IPreBl`. La famille fournit l'implémentation par défaut.
- Une version enregistre sa propre implémentation **uniquement** pour les opérations qu'elle remplace. L'enregistrement se fait par services à clé .NET (`AddKeyedScoped<IControleSscc, ControleSsccCfp>("CFP")`).
- À chaque requête, la résolution prend l'implémentation de la version de la session si elle existe, sinon celle de la famille. Cette résolution est écrite **une seule fois** dans le socle (une petite fabrique générique), jamais dans les opérations.
- Une opération remplacée l'est **en entier**. On ne surcharge pas un morceau d'opération avec des options.
- Un écran se remplace de la même façon : la version déclare sa propre adresse dans son menu (§ 6.4). Exemple : le pré-BL de CFP a son écran.
- Ce qui est identique dans deux familles (services `AP…`, fiche d'unité, consultation d'un emplacement si elle s'avère identique) **monte au socle**. On ne le décide qu'au vu des sources, quand la deuxième famille le rencontre.

### 6.4 Version, menu et droits

- `VersionAtelier` (Partage du socle) : code, libellé affiché, famille, liste des `FonctionAtelier` (rang, libellé, droit, adresse, masquée). Le menu de PPG (`FonctionsAtelier.Toutes`) devient la liste de la version PPG.
- **Droits** : chaque version déclare ses colonnes `AUTO_*` de `USERS_TAB`. À la connexion, le socle lit les colonnes déclarées par les versions de la société. Par exemple, Stocks articles lit `AUTO_MISE_EN_STOCK`, `AUTO_CONDITIONNEMENT` et `AUTO_TRANSFERT_EMPLACEMENT`, qui n'existent pas pour Produits finis.
- **Version de la société** : nouveau paramètre `ATELIER` / `VERSIONS` dans SAASPARDEF / SAASPARVAL. Il contient une liste de codes séparés par des virgules, avec un script `db/db2/…`. Valeurs : société 8 = `PPG` en S0, puis `PPG,STOCKSARTICLES` quand StocksArticles est livrée ; 29 = `GRAPHIDECOR` ; 20 = `CFP` ; 31 = `PET` ; 1 = `PALETTE` (chacune posée par le lot qui livre la version). Sans valeur, la connexion de la tablette est refusée avec un message clair. On ne choisit pas de version par défaut, pour ne pas montrer à une société les fonctions d'une autre.
- **Choix de la version** : après la connexion, s'il y a une seule version (en tenant compte des droits de l'opérateur), on va droit à son menu. S'il y en a plusieurs, l'écran `/atelier/choix` affiche un gros bouton par version. _Réalisé (S0) en page statique de NetPrint.Web, comme la connexion de l'atelier : ses boutons postent un formulaire avec jeton anti-falsification._ Le choix est rangé dans la session, et le menu offre un retour au choix. Une version dont l'opérateur n'a aucun droit n'est pas proposée.
- **Contrôle côté serveur** : chaque appel à l'API vérifie que la version de la session est autorisée pour la société **et** que la fonction appelée appartient à cette version. Un appel à une fonction d'une autre version donne 403, comme un droit refusé aujourd'hui. _Réalisé : `ExigerFamille` sur l'API d'une famille, `ExigerVersion` en plus sur l'API propre à une version (relecture du lot S0, 08/12)._

### 6.5 Adresses

- Écrans : `/atelier/<famille>/…`. Les adresses actuelles de PPG (`/atelier/produits-finis/…`) ne changent pas. Viennent s'y ajouter `/atelier/stocks-articles/…` et `/atelier/palette/…`. Un écran propre à une version : `/atelier/<famille>/<version>/…` (par exemple `/atelier/produits-finis/cfp/prebl`).
- API : `/api/atelier/…` pour le socle, `/api/atelier/<famille>/…` pour une famille. La version vient de la session, jamais de l'adresse. Les adresses actuelles de l'API de PPG peuvent rester telles quelles en S0, puis passer sous `/api/atelier/produits-finis/…` si c'est sans risque. C'est au constructeur de décider, à condition que `ReglesAtelier` reste vert.
- `AdressesAtelier` (socle) + une classe d'adresses par famille ; `RestrictionAtelier` les reconnaît toutes.

### 6.6 Client WebAssembly

- Une seule coque : `NetPrint.Modules.Atelier.Client`. Elle déclare les bibliothèques Razor des familles dans le routeur (`AdditionalAssemblies`).
- _S0 (08/12) : reporté au lot SA1, avec la deuxième famille (une seule famille : rien à différer)._
- **Chargement différé** des assemblies de famille (`BlazorWebAssemblyLazyLoad` + `LazyAssemblyLoader` dans `OnNavigateAsync`), pour qu'une tablette ne télécharge que sa famille. **Ma décision, à vérifier en S0** : si le chargement différé pose problème avec le rendu WebAssembly de la Blazor Web App en .NET 10, on charge tout. Le volume reste raisonnable, et on le note dans le guide technique.

### 6.7 Tests d'architecture (`ReglesAtelier`, étendu)

- Un projet client ne référence que des `*.Partage`, `Atelier.Client` et des bibliothèques de familles. Jamais un projet serveur, le Socle ou le Noyau.
- Une famille ne référence pas une autre famille.
- Un type dans `…Versions.<A>` ne dépend d'aucun type de `…Versions.<B>`. Le test lit les dépendances des types par réflexion, ou par une analyse des `using` et des noms qualifiés si c'est plus simple.
- Le socle ne référence aucune famille.
- Toutes les adresses de toutes les versions sont reconnues par `RestrictionAtelier`. Le test est généré à partir des listes de fonctions des versions, et ne recopie plus les adresses à la main.

### 6.8 Tests et documentation

- Tests de règles par famille et par version (`NetPrint.Modules.Atelier.<Famille>.Tests`), sur le modèle de `NetPrint.Modules.Atelier.Tests`.
- Parcours Playwright : celui de PPG reste le filet de S0. Ensuite, un parcours en lecture seule par version, avec un compte de test dans la bonne société.
- Pour chaque version, avant son premier lot : une analyse `docs/atelier/<version>/analyse.md` sur le modèle de `analyse-produits-finis-ppg.md` (fonctions, services, règles, écarts avec la version de base de la famille, lots), puis une analyse par lot.
- Ce document et le guide technique (`fondations/atelier.md`) sont mis à jour à chaque lot qui change la structure.

## 7. Lots

| Lot | Contenu | Condition de fin |
|---|---|---|
| **S0** Socle et familles ✅ 08/12 | Extraction du socle et de la famille Produits finis à partir du code PPG, et PPG devient une version. Ajout de `VersionAtelier`, du paramètre `ATELIER` / `VERSIONS` (script + valeur `PPG` pour la société 8), de l'écran de choix (inutilisé tant que la société 8 n'a qu'une version ; essayé par un test), de la fabrique de résolution par version et des tests d'architecture étendus. **Aucun changement de comportement pour PPG.** | Tests verts, parcours Playwright de PPG vert, tablette de la société 8 identique à aujourd'hui |
| **SA0** StocksArticles : analyse | `docs/atelier/stocks-articles/analyse.md` : 13 fonctions, 27 services de `articles_controller.php`, droits, paramètres (custom.ini → SAASPARVAL), découpage en lots | Validé par Julien |
| **SA1…** StocksArticles | Création de la famille Stocks articles, puis par lots : consultations ; déclaration de fabrication ; mises en stock et transferts ; préparation OPR ; cartons ; destruction et inventaire. L'ordre est fixé dans l'analyse SA0 | Comme T0 à T6 |
| Puis, dans l'ordre fixé par Julien | **GraphiDecor** (peu d'écarts), **PET** (surcouche cartons et OPR), **CFP** (contrôle SSCC, pré-BL, préparation), **Palette** (troisième famille, services `AP…`) | Une analyse par version d'abord |

## 8. Ce qui est laissé au constructeur

- Le nom exact des interfaces d'opérations et le grain du découpage, au vu du code de PPG, à condition qu'une opération remplaçable soit un cas d'usage entier.
- Le détail de la fabrique de résolution par version : services à clé, ou petite fabrique explicite.
- Ce qui reste au socle ou descend dans la famille Produits finis lors de S0. En cas de doute, ça va dans la famille ; on le remonte quand une deuxième famille en a besoin.
- La technique du test d'étanchéité entre versions.
- Le maintien ou non des adresses actuelles de l'API de PPG (§ 6.5).

## 9. Réponses de Julien (08/12/2026)

1. Sociétés : 8 PRINTOR = PPG + StocksArticles ; 31 PETREL = PET ; 1 = Palette ; 20 = CFP (sans doute pas encore en base) ; 29 = GraphiDecor.
2. Toutes les sociétés sont sur DB2 (pas d'autre serveur).
3. Pas d'ordre de préférence : StocksArticles d'abord. Les essais de StocksArticles se font sur la société 8, qui servira aussi à essayer l'écran de choix entre deux versions.
