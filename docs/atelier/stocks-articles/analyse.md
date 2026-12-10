# Application tablette « StocksArticles » : analyse (08/12/2026)

*Lot SA0, sans code. Sources : projet WinDev Mobile `C:\Mes Projets Mobile\StocksArticles` (fenêtres `.wdw` en mode texte) et
service PHP `rest_netprint/articles_controller.php` (27 points d'appel, documentés dans `API_ARTICLES_CONTROLLER.md`) ;
`custom.ini` de PRINTOR (`customPrintorEtiquettes.ini`, fourni par Julien le 08/12) ; libellés du menu relevés sur le terminal
(capture de Julien du 08/12). *(supposé)* = déduit, non vérifié.*

Contexte : deuxième version de tablette SSCC reprise après PPG ([conception](../conception-tablettes-sscc.md)). Elle ouvre la
**famille Stocks articles**, que la version PET viendra compléter. Société : **8 (PRINTOR)**, qui garde aussi PPG : son
paramètre `ATELIER` / `VERSIONS` vaudra `PPG,STOCKSARTICLES`, d'où le premier vrai usage de l'écran de choix.

## 1. En bref

- Même modèle que PPG : **client léger**, aucune règle dans le terminal, chaque écran appelle le PHP. **Écran 1** = saisie
  (OF, OPR, emplacement, puis scan d'un ou plusieurs SSCC) et contrôle serveur (`controleSSCC` avec un **type de contrôle**) ;
  **écran 2** = récapitulatif et Valider ; retour à l'écran 1 vidé.
- **13 fonctions**, autour des unités SSCC des produits finis, avec deux nouveautés par rapport à PPG : la **préparation d'un
  OPR** (sortie de stock vers l'emplacement de préparation) et le **conditionnement en cartons** (PROD_COLISAGE, étiquettes
  carton et contenu). Pas de Kimmel, pas de palettes groupées, pas de pré-BL.
- Connexion et session : **identiques à PPG** (`USERS_TAB`, MD5, `SESSIONS` 8 h) ; le socle les reprend tel quel. Les droits
  `AUTO_*` sont en partie propres (§ 3).
- Contrôles des SSCC : **règles propres** (`controleSSCC` de `articles_controller` ≠ `PPGcontroleSSCC` : 64 % de texte commun),
  types `MES`, `MSP`, `MSS`, `SVM`, `PREP`, `COL`, `SOR` (§ 4).
- Plusieurs écritures sont **très proches** de celles déjà reprises pour PPG (§ 5) : la déclaration de fabrication surtout.

## 2. Les 13 fonctions du menu

Ordre de `FEN_Menu` (`ZM_Boutons` 1 à 13). Aucun bouton n'est masqué d'office : chacun suit son droit. Sur la capture du
terminal, « Sortie destruction » et « Inventaire SSCC » apparaissent grisés *(compte sans ces droits, supposé)*.

| N° | Bouton (libellé du terminal) | Droit | Fenêtres | Points d'appel PHP |
|---|---|---|---|---|
| 1 | Déclaration de fabrication | `auto_declaration_fab` | DeclarationFab1 à 4 | `getofarticles`, `APDepots`, `controleSSCC` (MES), `genereSortieFab` |
| 2 | Mise en stock magasin | `auto_mise_en_stock` | MiseEnStockMagasin1, 2 | `emplacement`, `controleSSCC` (MSP), `genereTransfertEmplacement` |
| 3 | Sortie de stock - Prépa | `auto_sortie_prepa` | SortieStockPrepa1 à 4 | `getOpr`, `getQuantitesStockArticle`, `controleSSCC` (PREP), `generePrepa` |
| 4 | Mise en stock surplus | `auto_mise_en_stock_surplus` | MiseEnStockSurplus1, 2 | `emplacement`, `controleSSCC` (MSS), `genereTransfertDepot` (vers le dépôt surplus) |
| 5 | Transfert surplus | `auto_transfert_surplus` | TransfertSurplusMagasin1, 2 | `emplacement`, `controleSSCC` (SVM), `genereTransfertDepot` (vers le dépôt principal) |
| 6 | Transfert total d'un emplacement | `auto_transfert_emplacement` | TransfertCompletEmplacement1, 2 | `emplacement`, `getUnitesEmplacements`, `genereTransfertEmplacement` |
| 7 | Conditionner | `auto_conditionnement` | ConditionnementUnites1 à 5 | `getOpr`, `ajouteCarton`, `editeEtiquetteCarton`, `controleSSCC` (COL), `ajouteUnitesDansCarton`, `retireUnitesCarton`, `clotureCarton` |
| 8 | Contenu d'un conditionnement | `auto_conditionnement` | ContenuConditionnement1, 2 | `getOpr`, `getEntite` |
| 9 | Informations unité | `auto_consultation` | InformationsUnite1, 2 | `getEntite`, `editeEtiquetteSSCC` |
| 10 | Consultation d'une référence | `auto_consultation` | EmplacementReference1 à 3, Image | `getEmplacementsArticle`, `getEntite`, `articleJPEG.php` (image de l'article, SPF019.AIMAGE) |
| 11 | Consultation d'un emplacement | `auto_consultation` | ConsultationEmplacement1, 2 | `getUnitesEmplacements` |
| 12 | Sortie destruction | `auto_destruction` | SortieDestructionUnite1, 2 | `emplacement`, `controleSSCC` (SOR), `genereSortie` (type simple ou destruction, n° de bon) |
| 13 | Inventaire SSCC | `auto_inventaire` | InventaireSSCC1 | `inventaireSSCC`, `emplacement`, `pointeSSCC` (STOS20) |

`auto_param` (paramétrage du terminal) n'est pas repris : les paramètres sont ceux de la société (comme PPG).

## 3. Droits `USERS_TAB`

Colonnes lues par `login` : `AUTO_DECLARATION_FAB`, `AUTO_MISE_EN_STOCK`, `AUTO_MISE_EN_STOCK_SURPLUS`, `AUTO_SORTIE_PREPA`,
`AUTO_CONDITIONNEMENT`, `AUTO_TRANSFERT_SURPLUS`, `AUTO_TRANSFERT_EMPLACEMENT`, `AUTO_CONSULTATION`, `AUTO_DESTRUCTION`,
`AUTO_INVENTAIRE` (et `AUTO_RETOUR_MAG`, `AUTO_REFENTE`, `AUTO_REG_UNITE`, `AUTO_TRANSFERT_MP`, lues mais inutilisées par cette
application).

- Six droits ont **le même nom et la même colonne** que dans PPG (déclaration, sortie prépa, consultation, destruction,
  transfert surplus, inventaire) : le socle les accepte (`VersionsDeclarees` refuse seulement un droit lié à deux colonnes).
- Quatre droits sont **nouveaux** : `auto_mise_en_stock`, `auto_mise_en_stock_surplus`, `auto_conditionnement`,
  `auto_transfert_emplacement`.
- Conséquence pour la société 8 : un opérateur qui a par exemple `AUTO_CONSULTATION` aura **les deux applications** et passera
  par l'écran de choix ; un opérateur qui n'a que `AUTO_MISE_EN_STOCK` ira droit au menu StocksArticles.

## 4. Contrôles des SSCC (`controleSSCC`)

Commun à tous les types : chaque SSCC scanné doit exister dans PROD_ENTITE (société) ; jointure article (SPF010), OF (AB001),
client (AA0003) et lot de stock (AL00F : DLU `PLDLU`, type de stock produits finis). Puis, selon le type :

| Type | Fonction | Règles (refus au premier SSCC en défaut) |
|---|---|---|
| `MES` | 1 | statut ≠ 0 → « déjà fabriquée » |
| `MSP` | 2 | statut 0 → « pas fabriquée » ; déjà dans l'emplacement de destination ; statut hors 1 / 2 / 3 → « conditionnée ou expédiée » |
| `MSS` | 4 | statut 0 → « pas fabriquée » ; statut hors 1 / 2 → « en préparation, conditionnée ou expédiée » |
| `SVM` | 5 | dépôt ≠ dépôt surplus → « pas en surplus » ; statut 0 ; statut hors 1 / 2 |
| `PREP` | 3 | statut hors 0 / 1 / 2 → « déjà en préparation… » ; **DLU dépassée** ; statut 0 : l'article et l'OF doivent correspondre à la commande de la ligne d'OPR (OPR015 / AB0020), sinon « Incohérence entre Commande OF et Article » |
| `COL` | 7 | statut 4 « déjà conditionnée », 5 « expédiée », 6 « détruite », 7 « inutilisable », autre que 3 « non préparée » ; OPR de l'unité ≠ OPR du carton |
| `SOR` | 12 | statut 4 « conditionnée », 5, 6… *(détail à reprendre au lot SA6)* |

Statuts PROD_ENTITE : 0 à fabriquer, 1 fabriquée, 2 en stock, 3 en préparation, 4 conditionnée, 5 expédiée, 6 sortie ou
détruite, 7 retournée / inutilisable.

## 5. Ce qui ressemble à PPG (texte des services PHP comparé)

| StocksArticles | PPG déjà repris | Texte commun | Proposition |
|---|---|---|---|
| `genereSortieFab` (déclaration de fabrication) | `GRAGenereSortieFab` (lot T1) | **98 %** | Comparer ligne à ligne en SA2 ; si l'écart est nul ou paramétrable sans condition de version, **remonter au socle** |
| `getEntite` (fiche d'une unité) | `GRAGetEntite` (86 %), `PPGgetEntite` (98 %) | 86-98 % | Idem en SA1 |
| `getUnitesEmplacements` (contenu d'un emplacement) | même nom (lot T2) | 87 % | Idem en SA1 |
| `genereTransfertDepot` | `APGenereTransfertDepotDetail` (lot T3) | 90 % | Comparer en SA3 |
| `genereSortie` | `APGenereSortie` (non repris : fonction 16 masquée dans PPG) | 88 % | SA6 ; servira à PPG si T7 se fait |
| `editeEtiquetteSSCC` | `GRAediteEtiquetteSSCC` (lot T2) | 82 % | Comparer en SA1 |
| `generePrepa` | `GRAgenerePrepa` (lot T6, pré-BL) | 88 % | Logique proche, entrée différente (OPR au lieu de pré-BL) : famille |
| `controleSSCC` | `PPGcontroleSSCC` | 64 % | **Propre à la famille** (règles différentes : c'est l'écart attendu entre versions) |

Règle de la conception (§ 6.3) : ce qui est identique monte au socle, au vu des sources, quand la deuxième famille le
rencontre ; en cas de doute, ça reste dans la famille.

## 6. Paramètres de la société

Le PHP lit le `custom.ini` de l'installation. Celui de **PRINTOR (société 8)** a été fourni par Julien. Correspondance avec le
domaine `ATELIER` de SAASPARVAL (clés déjà créées pour PPG, sauf mention) :

| custom.ini | Clé ATELIER | PRINTOR (8) | Défaut PPG (SAASPARDEF) | Usage |
|---|---|---|---|---|
| `depotPrincipal` | `DEPOTPRINCIPAL` | 1 | 1 | dépôt de destination du transfert surplus, consultation |
| `depotSurplus` | `DEPOTSURPLUS` | 2 | 2 | mise en stock surplus, contrôle SVM |
| `emplacementMS` | `EMPLMS` | **0000** | 888 | emplacement par défaut de la mise en stock |
| `emplacementPrepa` | `EMPLPREPA` | PREPA | PREPA | emplacement des unités préparées (OPR) |
| `typeStockPF` | `TYPESTOCKPF` | P1 | | type de stock des produits finis |
| `partieFixeSSCC` | `PARTIEFIXESSCC` | 370085211 | | SSCC |
| `mouvementTransfert` | `MVTTRANSFERT` | **TR** | TD | transferts de dépôt |
| `mouvementPrepa` | `MVTPREPA` | **SP** | TP | transfert vers la préparation |
| `mouvementSortieSimple` | **`MVTSORTIESIMPLE`** (nouveau) | SS | | sortie simple |
| `mouvementDestruction` | **`MVTDESTRUCTION`** (nouveau) | SD | | destruction |
| `etiquetteCartonLargeur` / `Hauteur` | **`ETIQCARTONL`** / **`ETIQCARTONH`** (nouveaux) | 100 / 100 | | étiquettes carton (mm) |
| `cheminPDFCarton` | **`DOSSIERETIQCARTON`** (nouveau) | /home/etiquettesCAB | | dossier de l'IFS où déposer les PDF des étiquettes carton (§ 8, point 2) |
| `nomSociete`, `villeSociete` | — | PRINTOR PACKAGING, 45305 ASCOUX | | expéditeur de l'étiquette carton : lus dans la société *(ou clés à créer si le libellé diffère, à voir en SA5)* |

**Un seul jeu de valeurs pour la société 8** : PPG = PRINTOR PackaGing (Julien, 08/12) ; les deux applications sont servies par
la même installation PHP (les contrôleurs `articles_controller` et `articles_controllerGRAPPG` sont dans le même `rest_netprint`),
donc par ce même `custom.ini`. Pas de valeur par version. Le 08/12, SAASPARVAL de la société 8 ne contenait que `DEPOTRECEPNP`,
`DEPOTRECEPP` et `VERSIONS` : la tablette PPG tournait sur les défauts de SAASPARDEF (repris du `custom.ini` de Graphidecor), dont
six diffèrent de PRINTOR (`EMPLMS` 0000, `EMPLPREBL` PREPA, `DEPOTSDEPRECIES` 4,24, `PARTIEFIXESSCC` 370085211, `MVTTRANSFERT` TR,
`MVTPREPA` SP) : valeurs de la société 8 à saisir (corrige aussi PPG). Les dépôts Kimmel (`DEPOTKIMMEL` 21 / `DEPOTKIMMELP` 23)
ne sont pas dans ce `custom.ini` : à vérifier côté PPG (§ 8, point 3).

## 7. Lots proposés

| Lot | Contenu | Pourquoi dans cet ordre |
|---|---|---|
| **SA1** Famille et consultations ✅ 09/12 ([détail](analyse-SA1.md)) | Famille Stocks articles (`NetPrint.Modules.Atelier.StocksArticles`, `.Partage`, `.Client`), version `STOCKSARTICLES` (menu, 10 droits) ; *(chargement différé : abandonné, SA1 § 5)* ; fonctions 9, 10 (avec l'image de l'article), 11 ; réédition SSCC ; `VERSIONS` société 8 = `PPG,STOCKSARTICLES` (écran de choix en vrai) ; comparaison fiche d'unité / emplacement avec PPG | Lecture seule ; pose la famille ; vérifie le choix d'application |
| **SA2** Déclaration de fabrication ✅ 09/12 ([détail](analyse-SA2.md)) | Fonction 1 ; dépôts, articles d'un OF et écriture de la déclaration remontés au socle (écarts devenus des données : ligne d'OF, dépôt) ; lecture des étiquettes GS1 | Le besoin le plus fréquent ; 98 % déjà écrit |
| **SA3** Mises en stock et transferts ✅ 09/12 ([détail](analyse-SA3.md)) | Fonctions 2, 4, 5, 6 ; emplacement, rangement et contrôle des statuts remontés au socle ; transfert de dépôt de la famille (A700F, SYN100) | Mouvements de base |
| **SA4** Préparation OPR ✅ 09/12 ([détail](analyse-SA4.md)) | Fonction 3 (OPR015, contrôle DLU et cohérence commande / OF, sortie de fabrication des unités non fabriquées, transfert vers PREPA) | Dépend des mouvements (SA3) |
| **SA5** Conditionnement ✅ 10/12 ([détail](analyse-SA5.md)) | Fonctions 7, 8 (PROD_COLISAGE : créer, ajouter / retirer des unités, clôturer avec le poids, rouvrir, supprimer ; étiquettes carton et contenu) | Dépend de la préparation (SA4) |
| **SA6** Sortie / destruction, inventaire ✅ 10/12 ([détail](analyse-SA6.md), bilan § 6) | Fonctions 12, 13 (A700F SS / DU, STOS20) | Indépendant ; utile ensuite à PPG (T7) |

Chaque lot : analyse `analyse-SAx.md` (règles, écarts au PHP), tests de règles, parcours Playwright en lecture seule étendu,
essai sur la tablette de la société 8.

## 8. Points ouverts (Julien)

1. ~~Libellés des 13 boutons~~ : relevés sur le terminal le 08/12 (§ 2).
2. ~~Étiquettes carton~~ (fait en SA5 : `QSYS2.IFS_WRITE_BINARY`) : le PHP **dépose seulement un PDF** dans le dossier de `cheminPDFCarton` (`/home/etiquettesCAB` sur
   l'IFS), l'impression se fait ailleurs (Julien, 08/12). Le prototype fera de même : PDF (étiquette carton avec code 39,
   étiquette de contenu) écrit dans le dossier du paramètre `DOSSIERETIQCARTON`. Moyen d'écrire sur l'IFS à choisir en SA5
   (partage réseau de l'IFS, ou `QSYS2.IFS_WRITE_BINARY` par la connexion DB2).
3. ~~Paramètres de la société 8~~ : un seul jeu de valeurs (PPG = PRINTOR PackaGing, même installation PHP) ; six valeurs
   PRINTOR à saisir dans SAASPARVAL (§ 6), ce qui corrige aussi la tablette PPG. Reste à vérifier : d'où PPG tient ses dépôts
   Kimmel (21 / 23), absents du `custom.ini` de PRINTOR.
4. ~~Installation PHP de PRINTOR~~ : `custom.ini` fourni (`societe=8`).
5. Fonctions `controleSSCC2` et `repriseStock` (sans session) : utilisées par les applications de reprise, pas par
   StocksArticles : hors périmètre *(supposé)*.
6. Mise en page téléphone (`FenChangeAgencement`) : comme PPG, on ne reprend que la tablette en portrait *(supposé)*.
