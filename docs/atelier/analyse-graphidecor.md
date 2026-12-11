# Application tablette « ProduitsFinisGraphiDecor » : analyse (11/12/2026)

*Lot GD0, sans code. Sources : projet WinDev Mobile `C:\Mes Projets Mobile\ProduitsFinisGraphiDecor` (fenêtres `.wdw` en mode
texte) comparé fenêtre par fenêtre à `ProduitsFinisPPG` ; serveur PHP `rest_netprintGRA` (`articles_controllerGRA.php`, classe
`ArticlesController`, puis `ArticlesControllerCFP` chargée en dernier) comparé, adresse par adresse, à celui que PPG appelle
dans `rest_netprint` ; `custom.ini` de production de GraphiDecor (`customGRAPF.ini`, fourni par Julien le 11/12).
*(supposé)* = déduit, non vérifié.*

Contexte : quatrième version de tablette SSCC, deuxième de la **famille Produits finis** après PPG
([analyse PPG](analyse-produits-finis-ppg.md), [conception](conception-tablettes-sscc.md)). Société **29 (GRAPHIDECOR)**, code de
version `GRAPHIDECOR` (conception § 6.4).

## 1. En bref

- **GraphiDecor est une version plus ancienne de PPG** : même menu (19 fonctions, mêmes droits `AUTO_*`, mêmes fonctions
  masquées 12, 16 et 19), mêmes écrans. PPG a ensuite ajouté des contrôles réseau, le bouton « Fiche expé » du chargement, et
  fait évoluer côté serveur le pré-BL, le picking et le dépointage.
- Côté tablette, les écarts sont **surtout des noms d'adresses** : GraphiDecor appelle `controleSSCC`, `login`, `preBL`,
  `preBLPalettePicking`, `editeEtiquetteSSCC`, `generePrepa` là où PPG appelle `PPGcontroleSSCC`, `PPGlogin`, `PPGpreBL`,
  `PPGpreBLPalettePicking`, `GRAediteEtiquetteSSCC`, `GRAgenerePrepa`. Le prototype n'a pas d'adresses PHP : seuls comptent les
  traitements derrière.
- Côté serveur, sur 40 traitements comparés, **17 sont identiques** (au texte près) et la plupart des autres ne diffèrent que
  par des détails ; **les vrais écarts sont dans l'expédition** (pré-BL, picking, dépointage, contrôle du chargement) et dans quelques
  règles de dépôt (§ 3).
- **Les paramètres de production diffèrent beaucoup** de ceux du `custom.ini` de `rest_netprintGRA`, dont sont tirés les défauts
  de SAASPARDEF (§ 5).

## 2. Écarts de la tablette (WinDev)

Hors contrôles réseau (`ControleEchangeReseau`, ajoutés dans PPG), hors noms d'adresses et hors classes (lues en texte dans
GraphiDecor seulement) :

| Fonction | Fenêtres | GraphiDecor | PPG |
|---|---|---|---|
| 1 Déclaration de fabrication | DeclarationFab2 | Envoie le **dépôt de réception de la tablette** (`DepotRecepStkNonPaye`) | Le serveur prend le dépôt principal |
| 5 Stockage | StockageKimmel2 | Refuse une unité (hors palette « G ») qui n'est pas dans les dépôts de la tablette (stock payé ou non payé) | Pas de contrôle |
| 9, 10, 11 Prépa, picking, chargement | PreBL1 à 3, PrepaPicking1 à 3, ChargementExpedition1 à 3, FI_Unites | Pré-BL lu avec les seuls dépôts de la tablette ; picking sans élément ni ligne d'EXP517 | Dépôts surplus et dépréciés transmis, élément et ligne 517 transmis (picking ligne à ligne) ; bouton **« Fiche expé »** au chargement |
| 16 Sortie - Destruction (masquée) | SortieDestructionUniteDetail1 | Contrôle du dépôt laissé au serveur | Contrôle du dépôt dans la tablette |
| Paramétrage | Param | Pas de dépôt surplus ni déprécié | Dépôt surplus, dépôt déprécié |

`FI_GroupPal` (groupage) : boutons renommés, même traitement (`GRARetirePalette`).

## 3. Écarts du serveur

Comparaison des traitements de `rest_netprintGRA` (adresses appelées par GraphiDecor) à ceux de `rest_netprint` (adresses
appelées par PPG), lignes non vides et hors commentaires.

**Identiques** : `GRAAjoutePalette`, `GRACreerPaletteGroupee`, `GRAEmplacementsTransit`, `GRAGenereReceptionKimmel`,
`GRAGenereTransit`, `GRAGetEntite`, `GRARetirePalette`, `GRAStockageKimmel`, `destockage*`, `emplacement`, `inventaireSSCC`,
`logout`, `preBLExpediePalette`, `preBLPointePalette`, `testConnexion` ; `login` / `PPGlogin`, `generePrepa` / `GRAgenerePrepa`,
`editeEtiquetteSSCC` / `GRAediteEtiquetteSSCC` (même programme) au nom près.

**Écarts de règle** :

| Traitement | GraphiDecor | PPG |
|---|---|---|
| `GRAGenereSortieFab` (déclaration) | Dépôt reçu de la tablette (dépôt de réception), à défaut dépôt principal | Dépôt principal |
| `preBL` / `PPGpreBL` | Palettes du pré-BL dans les **dépôts de la tablette** (stock payé si `HSTOCKP` = O, sinon non payé) | Tous dépôts (« chargement expé tout dépôt confondus ») ; élément, ligne 517, commande |
| `preBLPalettePicking` | Palette de picking créée **à l'emplacement de l'unité d'origine**, `TYPE_PALETTE` = `PICK` ; ni mouvement A900F, ni étiquette, ni recalcul du stock ; ligne EXP517 trouvée par le SSCC seul | Palette créée **dans l'emplacement du pré-BL** avec mouvement A900F, étiquette éditée, stock recalculé ; ligne EXP517 par élément et ligne |
| `preBLDepointePalette` | Unité d'origine rendue seulement pour une palette `PICK` ; l'origine repasse au **statut 3** ; palette de picking au statut 6 sans remettre sa quantité à 0 ; pas de mouvement A900F | Origine au **statut 2**, quantité de la palette de picking à 0, retour de l'emplacement par A900F, stock recalculé |
| `controleSSCC` / `PPGcontroleSSCC`, type EXP (chargement) | Unité **au statut 3 et dans l'emplacement du pré-BL**, sinon refus | Pas ces deux contrôles ; commande et ligne renvoyées |
| `editeFicheExpedition` | Programme **`DOS157NAV`** | `DOS156NAV` |
| `APGenereTransfertDepotGlobal` | Palettes créées au **statut 2** ; unité lue sans filtre de dépôt | Statut 1 ; unité lue dans le dépôt d'origine |
| `APGenereSortie` (fonction 16, masquée) | Refus explicite si l'unité n'est pas dans le dépôt | Unité cherchée dans le dépôt |
| `APDepots` | Dépôts annulés (`DTAG = '*'`) exclus | Inclus |
| `getEmplacementsArticle`, `getUnitesEmplacements` | Unités de quantité nulle exclues ; palette groupée et conditionnement final renvoyés | Incluses |
| `getofarticles` | Articles stockés seulement (`ASTK = 'O'`), stock du lot au dépôt | Tous les articles de l'OF |
| `pointeSSCC` (fonction 19, masquée) | Palette « G » : toutes ses unités pointées | Partie fixe du SSCC |

**Absents de `rest_netprintGRA`** alors que la tablette de GraphiDecor les appelle : `genereTransfertEmplacement` (fonction 6
« Rangement Kimmel », et fin de la mise en stock magasin), `APControleArticle` (fonction 18 « Entrée simple »), `APGetEntite`
(fonction 16, masquée). Avec ce serveur, ces fonctions ne marcheraient pas : soit GraphiDecor ne s'en sert pas, soit ce code
n'est pas celui de sa production (§ 8, point 1). Le prototype les a déjà (lots T3) et les garde.

Petits écarts sans effet pour le prototype : numérotation des palettes (`$nLot + 1` après l'attribution, dans plusieurs
traitements : le prototype attribue ses n° par le socle), journaux PHP, encodage UTF-8 des libellés.

## 4. Ce qui sert tel quel

Le prototype de PPG (lots T0 à T6) couvre déjà les 16 fonctions visibles. Pour GraphiDecor : connexion, menu, consultations,
Kimmel (envoi, réception, stockage hors contrôle de dépôt), fusion, groupage, picking dans un groupage, reconditionnement,
transferts, entrée simple : **identiques**.

## 5. Paramètres de la société 29

`customGRAPF.ini` (production) comparé aux défauts de SAASPARDEF, qui viennent du `custom.ini` de `rest_netprintGRA`
(**pas celui de production**) :

| custom.ini | Clé `ATELIER` | Production (29) | Défaut | À saisir |
|---|---|---|---|---|
| `depotPrincipal` / `depotPrincipalPaye` / `depotSurplus` | `DEPOTPRINCIPAL` / `DEPOTPRINCIPALP` / `DEPOTSURPLUS` | 1 / 3 / 2 | 1 / 3 / 2 | non |
| `depotKimmel` / `depotKimmelPaye` | `DEPOTKIMMEL` / `DEPOTKIMMELP` | **5 / 25** | 21 / 23 | **oui** |
| `depotsDeprecies` | `DEPOTSDEPRECIES` | 4 | 4 | non |
| `emplacementMS` | `EMPLMS` | **PROD** | 888 | **oui** |
| `emplacementPrepa` | `EMPLPREPA` | **EXPE** | PREPA | **oui** |
| `emplacementPREBL` | `EMPLPREBL` | **PREPA** | DESTOCK | **oui** |
| `emplacementTransit` / `emplacementDestockage` | `EMPLTRANSIT` / `EMPLDESTOCK` | TRANSIT / DESTOCK | idem | non |
| `typeStockPF` | `TYPESTOCKPF` | P1 | P1 | non |
| `partieFixeSSCC` | `PARTIEFIXESSCC` | (vide) | (vide) | non |
| `mouvementTransfert` | `MVTTRANSFERT` | **TR** | TD | **oui** |
| `mouvementTransfertLog` | `MVTTRANSFERTLOG` | **TR** | TK | **oui** |
| `mouvementPrepa` | `MVTPREPA` | **SP** | TP | **oui** |
| `mouvementEntreeSimple` | `MVTENTREESIMPLE` | ES | ES | non |
| — | `VERSIONS` | `GRAPHIDECOR` | (vide) | **oui** |

Paramètres de la tablette, absents du `custom.ini` : dépôts de réception (`DEPOTRECEPNP`, `DEPOTRECEPP`) et profil d'impression
(`PROFILIMPR`) de la société 29 : à fournir (§ 7). `mouvementSortieSimple` SS, `mouvementDestruction` SD,
`mouvementDestockage` DS : fonctions masquées, pas de clé à saisir maintenant.

## 6. Comment le reprendre

Comme pour StocksArticles PETREL : la version `GRAPHIDECOR` rejoint la famille Produits finis avec le menu de PPG, et ses
écarts deviennent des **particularités de la version** (un `IParticularitesProduitsFinis` comme `IParticularitesStocks`) :
dépôt de la déclaration, contrôle de dépôt au stockage, dépôts du pré-BL, statut des palettes du transfert global, programme
de la fiche d'expédition. Deux écarts serveur paraissent valoir pour toutes les versions et monteraient dans la famille
*(proposition)* : dépôts annulés exclus de la liste des dépôts, unités de quantité nulle exclues des consultations.

Le picking, le dépointage et le contrôle du chargement (§ 3) sont la vraie question : **GraphiDecor garde-t-il ses règles
d'avant, ou prend-il celles de PPG** (plus récentes, avec les mouvements A900F, l'étiquette de la palette de picking et le
retour à l'emplacement d'origine) ? Ma recommandation : celles de PPG, déjà reprises et testées, sauf avis contraire de
GraphiDecor. Garder les leurs demanderait un lot de plus (opérations remplaçables de l'expédition).

## 7. Lots proposés

| Lot | Contenu |
|---|---|
| **GD1** Version et écarts ✅ 11/12 ([détail](analyse-GD1.md)) | Version `GRAPHIDECOR` (menu de PPG) ; particularités : dépôt de la déclaration, contrôle de dépôt au stockage, dépôts du pré-BL, statut des palettes du transfert global, `DOS157NAV` ; dépôts annulés et quantités nulles (famille) ; paramètres de la société 29 |
| ~~**GD2** Expédition à l'ancienne~~ (non : règles de PPG, 11/12) | Picking à l'emplacement d'origine (`TYPE_PALETTE` = PICK), dépointage sans mouvement, contrôle du chargement (statut 3 et emplacement du pré-BL) |

## 8. Points ouverts (Julien)

1. Le **code PHP** de `rest_netprintGRA` est-il celui de la production de GraphiDecor ? (son `custom.ini` ne l'était pas).
2. **Expédition** (§ 6) : règles de PPG pour GraphiDecor (recommandé), ou les leurs (lot GD2) ?
3. **Dépôts de réception** de la tablette de GraphiDecor (stock non payé, stock payé) et **profil d'impression** des étiquettes.
4. **Recette** : la société 29 a-t-elle des données (OF, unités, pré-BL, comptes `USERS_TAB`) pour essayer ?
