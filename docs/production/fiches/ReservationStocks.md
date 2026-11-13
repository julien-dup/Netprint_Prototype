# Réservation des stocks pour un dossier de fabrication (AJ001 / AJ002)

> *Objet :* identifier ce que recouvre « réservation stocks » dans le périmètre du module ordres / dossiers de fabrication, et documenter ce qui est lisible.
> *Sources lues :* `X:\NP11SRC\temp` (RPG, CLP, PF/LF), `D:\Mes Projets\ReservationsPlanning`, `D:\Mes Projets\GammeDP2`, `D:\Mes Projets\ComposantsExternes\FEN_RecReservation.wdw`, cartographie `D:\docs\Netprint\cartographie-db2\` (`carto_tables.csv`, `carto_windev_projets.csv`, `programmes_fichiers.csv`, `carto_programmes.csv`), fiches existantes `retrodoc-saas\fiches\STOCK03.md` et `Mouvements de stock\fiches\STO061.md`.
> *Date d'analyse :* 2026-11-13.

## 1. Conclusion : ce qui correspond à « réservation des stocks pour un dossier de fabrication »

C'est le couple de tables **AJ001 (en-tête) / AJ002 (détail) « Fichier des Réservations »**. Une réservation :
- bloque une quantité de **papier, de matière, de semi-fini ou d'article** d'un type de stock et d'un dépôt ;
- est **imputée sur un dossier** (`REDOS / REDCLE` en en-tête, `RDDOS / RDDCLE / RDDLIG` en détail) ;
- est consommée par les **sorties sur réservation** ;
- est cumulée dans la position de stock **AK00F.PRQRES** (quantité réservée), qui fait baisser le disponible.

Volumes (cartographie) : AJ001 124 147 lignes, AJ002 179 764 lignes, tables actives et journalisées. Domaine : DOS (9 programmes), STO (5-6), NEG (2).

**Ce qui manque pour la documenter entièrement :**
- **la saisie** des réservations sur un dossier se fait par le programme 5250 **STO100S**, appelé par **DOS510, touche F15 « Gestion des réservations »**, pour les dossiers de type 1 et 2 (`DOS510.rpgle` l. 1239-1262). **Le source de STO100S n'est pas dans NP11** (seuls `STO100C.clp` et `STO100CLP.clp` existent), et STO100S est absent de `carto_programmes.csv` ;
- la cartographie cite un projet WinDev **ReservationsStocks** (« utilisé », 31 tables, Stocks et logistique). **Ses sources ne sont pas dans `D:\Mes Projets`** (recherche sur tout `D:`), ni décrites dans la rétro-documentation.

Les règles ci-dessous sont donc celles des programmes **autour** de la saisie : création automatique (DOSREP), consommation (STO061), dates (DIR032), soldes (STO490, DOS700), suppression (DOS591), recalcul du réservé (STOCK03).

### Autres candidats écartés

| Candidat | Rôle (une ligne) | Pourquoi écarté |
|---|---|---|
| Projet WinDev **ReservationsPlanning** (`FEN_ResasPlanning`, `FEN_SaisieResa`) | Réservation de **capacité machine** Direct Planning au stade devis (DIR020E / DIR020P), reprise ensuite dans la gamme du dossier par GammeDP2 | Pas de stock. Voir toutefois l'anomalie A1 (§6) : son bouton « Solder » écrit dans AJ001 / AJ002 |
| **DIR020S / DIR025** (5250) | Gestion des réservations Direct Planning (en-tête, détail) | Même objet que ReservationsPlanning ; inactifs depuis 12 mois selon la cartographie |
| **PLA020 / PLA020S / PLA030** | Ancienne gestion et solde automatique des « réservations planning » | Planning, inactifs |
| **NEG100** (reste à livrer des lignes de négoce) | Réservation implicite des articles de négoce et produits finis, ajoutée au réservé par STOCK03 | Commandes de négoce, pas de fabrication (déjà traité côté Ventes) |
| **UTIRESA** | Utilitaire : rattache les lignes AJ002 de dossiers de négoce au bon n° de réservation `NEG100.DNRESA` | Correctif ponctuel, inactif |
| **STO046** | Fiche de disponibilité papier/matière (lecture AJ001 / AJ002) | Consultation |
| **AJ001R2**, `ComposantsExternes\FEN_RecReservation` | Recherche de réservations (5250 et WinDev) | Recherche seule |
| **STO110P / STO115P / STO116P / STO120P / STO125P**, STO105CLP, STO120CLP | Éditions des **bons de réservation** (1 bon par référence ou par réservation, laser, différée) ; marquent le bon imprimé | Éditions |
| **STO130 / STO135P** | Édition des réservations non utilisées | Édition |
| **STO410 / STO411** | Report des réservations et commandes au changement de période | Clôture de période |
| **STO140D / STO140S** | Commandes fournisseurs (AJ001 / AJ002 en mise à jour) | Achats |
| **UTI550, UTI900** | Contrôles de cohérence NEG100 / AK00F / AJ002 | Utilitaires |

## 2. Modèle de données

### AJ001 — en-tête (clé unique `RSOC, RERES`)

| Zone | Sens |
|---|---|
| RSOC | Société |
| RERES | N° de réservation (chrono, 5 chiffres) |
| RETSTO | Type de stock |
| REDEP | Dépôt |
| REEDIT | Bon imprimé (`N` à la création par DOSREP) |
| REAA / REMM / REJJ | Date de réservation |
| REAAPR / REMMPR / REJJPR | Date **probable** d'utilisation |
| REDOS / REDCLE | Dossier imputé |
| RESOLD | Solde : blanc = en cours, `S` = soldée |
| REGEN / RECLI | Client |

Logiques utiles : AJ001L1 (non soldées, par n°), **AJ001L3 (non soldées, par dossier)**, AJ001L10 (par dossier, n° décroissant).

### AJ002 — détail (clé unique `RSOC, RDRES, RDLIG`)

| Zone | Sens |
|---|---|
| RDRES / RDLIG | N° de réservation / n° de ligne |
| RDTSTO / RDDEP | Type de stock / dépôt (« maj directe de l'entête » selon le PF) |
| RDAAPR / RDMMPR / RDJJPR | Date probable |
| RDEDIT | Bon imprimé |
| RDDOS / RDDCLE / RDDLIG | Dossier et ligne de dossier imputés (ligne 0 = sur le dossier sans ligne) |
| RDREF / RDIND | Référence article (15 c.) / indice |
| RDLOT | N° de lot (6 c.) |
| RDFAM / RDSFAM | Famille / sous-famille (matière) |
| RDSORT / RDSSOR / RDFB / RDBCK / RDGRAM / RDCOLO / RDLARG / RDHAUT | Caractéristiques papier (sorte, sous-sorte, feuille ou bobine, blanc/couleur/carbone, grammage, couleur, laize, hauteur) |
| **RDQRES** | Quantité réservée en unité de stock |
| **RDQSOR** | Quantité déjà sortie en unité de stock (mise à jour par les mouvements de stock) |
| RDQRML / RDQRUN | Quantité réservée en mètres linéaires / en unités (papier, pour l'impression du bon) |
| RDUS | Unité de stock |
| RDSOLD | Solde : blanc, `S` |
| RDOBS | Observation (120 c.) |

Logiques : AJ002L1 (non soldées, par n° + ligne), AJ002L3 (non soldées, par n° + référence + indice), **AJ002L4 (`RDSOLD <> 'S'`, par type de stock, dépôt, référence, indice, n° : lue par STOCK03)**, AJ002L5.

Commentaires du PF AJ002 : `RDQSOR` est mise à jour « par le prog Mvts de stock à concurrence de la quantité réservée », avec mémorisation sur le mouvement de la clé de réservation d'origine `SOC / RES / LIG`. Le solde « en qté au niveau des positions » se fait « avec la diff entre Réservé & Sortie » ; « pas de solde en réajustement de Qté ».

**Reste à sortir d'une ligne** = `RDQRES − RDQSOR` si positif.

## 3. Cycle de vie

```mermaid
flowchart LR
    A[Création<br/>STO100S via DOS510 F15<br/>ou ReservationsStocks WinDev<br/>ou DOSREP automatique] --> B[AJ001 + AJ002<br/>RDQRES]
    B --> C[STOCK03<br/>AK00F.PRQRES += reste à sortir]
    B --> D[DIR032<br/>date probable selon planning]
    B --> E[Sortie sur réservation SR<br/>STO061 : RDQSOR += qté]
    E -->|RDQRES ≤ RDQSOR| F[RDSOLD = S]
    B --> G[Solde : STO490, DOS700<br/>RESOLD / RDSOLD = S<br/>PRQRES -= reste]
    B --> H[Suppression : DOS591 dossier PET]
```

## 4. Règles métier relevées

- **R1. Saisie depuis le dossier (DOS510 F15).** Disponible pour les dossiers de type `CCTYPC` 1 ou 2 (fabrication client, fabrication mise en stock). Autorisation par PRTAUTO sur le programme `STO100`, puis `CALL STO100S` avec `PAR1` et `PAR15` (société, n° de réservation 0, dossier, clé). *(DOS510.rpgle l. 760-763, 1239-1262)*
  - `STO100C.clp` (lanceur hors dossier) contrôle d'abord par `FRACCPRT` qu'aucun changement de période (`STO210`) n'est en cours ; sinon message « ATT: Changement de période en cours. » et sortie. *(STO100C.clp)*
  - Les autorisations PRT000P1 du programme `STO100` (AOPT01-04 : total, création, modification, suppression) sont aussi lues par ReservationsPlanning (`FEN_ResasPlanning` l. 1617-1628), ce qui montre que ce projet est un clone du projet de réservations de stock.
- **R2. Nombre de réservations du dossier.** DOS510 compte les AJ001 du dossier (`REDOS`, `REDCLE`), toutes réservations confondues, soldées comprises. *(DOS510.rpgle l. 3871-3890)*
- **R3. Suppression du dossier refusée** s'il existe une réservation AJ001. *(fiche DOS500S, R7)*
- **R4. Création automatique par la répartition des articles par planche (DOSREP).** *(DOSREP.rpgle l. 2438-2578, 2797-2820)*
  - Type de stock : `DOS008.PSTYPS` s'il est renseigné, sinon le type matières `STO005.PSTYPM`. Dépôt : dépôt principal `STO005.PSDEPP`.
  - N° : `GETNUM(société : 'RV' : ' ' : 'D')` (fonction de numérotation AXISRV), une seule réservation par dossier (`LRRESM`, conservé dans ABREPE).
  - En-tête : dossier, clé, date du jour à la création, `REEDIT = 'N'`.
  - Une ligne par ligne de répartition, n° de ligne = n° de ligne de répartition. Référence = matière d'emballage de l'article (`SPF010.AMATUC`, « matière UC »), sauf `999999`.
  - Quantité = **nombre de caisses** `NBUC` = quantité commandée / unités par emballage, arrondi au supérieur (l. 1707-1712), **+ 5** si le paramètre `PSAUTO` ≠ `O`. Date probable = date de livraison demandée du dossier.
  - Une ligne déjà entamée (`RDQSOR > 0`) ou soldée n'est ni supprimée ni réécrite. Si la position AK00F n'existe pas, elle est créée avec `PRQRES = RDQRES`. Puis STOCK03 sur le type et le dépôt, pour toutes les références.
  - Rien n'est créé si `DOS005.PIGNOR = 'O'`.
- **R5. Date probable d'utilisation (DIR032, traitement batch actif).** *(DIR032.rpgle l. 81-215)*
  - Pour chaque réservation non soldée imputée sur un dossier, dont le type de stock a un mode `AG00F.TSOP10` renseigné :
    - `TSOP10 = '1'` : date planifiée (`CDATP`) de la **première tâche** de la gamme planifiée ABDIRIMP du dossier (`CPLAN = 'N'`, ordre n° d'ordre, branche, séquence, suffixe) ;
    - sinon : la **plus petite** date planifiée des tâches sur un poste de charge lié au type de stock (DIR006).
  - Si cette date est postérieure à aujourd'hui : date probable = date planifiée − `TSNBJR` jours, puis jour travaillé précédent du calendrier D200L1. Mise à jour de l'en-tête AJ001 puis de toutes les lignes AJ002 de la réservation.
  - Un en-tête verrouillé (« peut être en mise à jour par pc conso ») est ignoré.
- **R6. Consommation : sortie sur réservation (`SR`, STO061 variante 2).** Quand le mouvement porte sur une réservation (`CECARE = 'O'`), la sortie ajoute la quantité mouvementée à `RDQSOR`. La ligne passe à `RDSOLD = 'S'` si `RDQRES ≤ RDQSOR`, **ou** si l'utilisateur a demandé le solde de la ligne (`SOLDE = 'O'`). Quand plus aucune ligne de la réservation n'est ouverte, l'en-tête passe à `RESOLD = 'S'`. STOCK03 est ensuite appelé. *(STO061.rpgle l. 6457-6475, 6579-6595, 6848-6852, 6916-6921 ; fiche STO061, tableau des variantes, « SR »)*
- **R7. Recalcul du réservé (STOCK03).** `PRQRES` = somme des `RDQRES − RDQSOR` positifs des lignes AJ002 non soldées du type de stock, du dépôt, de la référence et de l'indice. Le négoce et le produit fini y ajoutent le reste à livrer NEG100. *(fiche STOCK03, R8-R9)*
- **R8. Solde des réservations par dossier (STO490, 5250).** Saisie d'une liste de dossiers (450 au plus, dossiers de type 3 et 4 refusés, doublons refusés), puis F9. *(STO490.rpgle l. 260-297, 353-414)*
  - Pour chaque réservation **non soldée** du dossier (AJ001L3) dont le type de stock est **valorisé par lot** (`AG00F.TSMETH = '2'`) : `RESOLD = 'S'`. Chaque ligne non soldée passe à `RDSOLD = 'S'`, son dépôt à blanc reçoit celui de l'en-tête, et `PRQRES` de la position est diminué du reste à sortir. STOCK03 est ensuite appelé sur la référence.
  - Les réservations sur un type de stock d'une autre méthode **ne sont pas soldées**.
- **R9. Solde du dossier (DOS700).** Toutes les réservations non soldées du dossier passent à `RESOLD = 'S'`, leurs lignes à `RDSOLD = 'S'`, et le reste à sortir est retiré de la position. *(DOS700.rpgle l. 1879-1908)*
- **R10. Dossier PET (DOS591).** Pour un dossier de type de produit `PET`, la suppression d'une ligne d'article (`NOLIG = 0`) **supprime toutes les réservations du dossier** (`DELETE` AJ001 et AJ002 par dossier), puis lance STOCK03 sur trois types de stock : matières `PSTYPM`, semi-finis `PSTSSF`, produits finis `PSTSP1`. DOS591 lit aussi la quantité déjà sortie sur les réservations du dossier (`SUM(RDQSOR)`). *(DOS591.rpgle l. 870-879, 1811-1843)*
- **R11. Édition des bons de réservation** : STO110P à STO125P lisent AJ001 / AJ002 et marquent le bon imprimé (fichiers en mise à jour, `REEDIT` / `RDEDIT`). *(programmes_fichiers.csv ; sources non lues)*

## 5. Tables lues et écrites

| Table | Écrite par | Lue par |
|---|---|---|
| AJ001 | STO100S (absent), ReservationsStocks (absent), DOSREP (création), DIR032 (dates), STO061 (solde), STO490, DOS700 (solde), DOS591 (suppression), STO110P / STO116P (bon imprimé), STO411 (report), **ReservationsPlanning (anomalie A1)** | DOS510, DOS500S, AJ001R2, STO046, STO091, STO135P, FEN_RecReservation… |
| AJ002 | mêmes programmes + NEG510 / NEG520 / NEG300 / PRO500S (négoce), EXP010S (BL) | STOCK03, STOCK01, STOCK02, STO046, STO255P, STO260P… |
| AK00F | STOCK03 (`PRQRES`), STO490 et DOS700 (diminution directe), DOSREP (création de position) | |
| AG00F | — | DIR032 (`TSOP10`, `TSNBJR`), STO490 (`TSMETH`), STOCK03 |
| ABDIRIMP, DIR006, D200L1 | — | DIR032 |

Avant toute écriture dans AJ001 / AJ002, vérifier les utilisateurs dans `carto_tables.csv` : 17 projets WinDev et plus de 40 programmes RPG les lisent.

## 6. Anomalies relevées

- **A1. ReservationsPlanning solde des réservations de stock.** Dans `FEN_ResasPlanning`, le bouton « Solder réservation » exécute `UPDATE AJ001 SET RESOLD = 'S' WHERE RERES = <n° de réservation planning>` puis `UPDATE AJ002 SET RDSOLD = 'S' WHERE RDRES = <même n°>` (l. 680-689). « Réactiver » remet `RESOLD = ' '` (l. 732-733).
  - Le n° vient de DIR020E (`RPRES`, compteur AA00082 `RP`), alors que les réservations de stock sont numérotées à part (`RV` dans DOSREP). Ce bouton **solde donc la réservation de stock qui porte le même numéro**, sans toucher à DIR020E ni à AK00F.
  - C'est un reste du clonage du projet de réservations de stock (fichier `ResasStocks.Ini`, `ETAT_Reservation`, appel `AppelSTOREVNAV` en commentaire, l. 829-972). **À confirmer avec l'utilisateur et à ne pas reproduire.**
- **A2. Solde partiel selon la méthode de valorisation (STO490).** Les réservations sur un type de stock non valorisé par lot restent ouvertes après « Solde des réservations » (R8).
- **A3. Double décrément possible du réservé.** STO490 et DOS700 retirent le reste à sortir de `PRQRES` par UPDATE direct ; STO490 appelle ensuite STOCK03, qui recalcule `PRQRES` depuis AJ002. La valeur finale est celle de STOCK03, mais entre les deux la position est fausse. DOS700 n'appelle pas STOCK03.
- **A4. Suppression aveugle (DOS591, PET).** Toutes les réservations du dossier sont supprimées, y compris celles déjà entamées (`RDQSOR > 0`) et celles créées à la main. Le lien mouvement → réservation d'origine (`SOC / RES / LIG`) est alors perdu.
- **A5. Sur-réservation forfaitaire (DOSREP).** + 5 caisses par ligne si `PSAUTO ≠ 'O'`.
- **A6. Asynchronisme et concurrence de STOCK03** : voir la fiche STOCK03 (notes 1 à 3).

## 7. Notes pour la reprise native

1. Une réservation de stock d'OF = un en-tête (dossier, type de stock, dépôt, date probable) + des lignes (article ou papier, lot, quantité réservée, quantité sortie, solde). Le **réservé d'une position** se calcule à la lecture (vue sur AJ002 non soldé) ou dans la même transaction que la réservation. Plus de recalcul asynchrone STOCK03.
2. Les règles de saisie (contrôles, conversion d'unités papier par STO141B, choix du lot, édition du bon) sont dans STO100S et le projet ReservationsStocks, **absents** : il faut leurs sources pour reprendre la saisie.
3. La date probable (R5) dépend du planning (ABDIRIMP, alimenté par Direct Planning). Elle se reprend telle quelle dès que la gamme planifiée existe dans le SaaS.
4. Solde : un seul service « solder les réservations d'un dossier », appelé par le solde du dossier et par l'écran de solde, **sans** la restriction `TSMETH = '2'` si l'utilisateur la confirme comme anomalie.

## 8. Questions pour l'utilisateur

1. « Réservation stocks » désigne-t-il bien les réservations AJ001 / AJ002 (papier, matière, emballage) d'un dossier, et non les réservations de capacité de ReservationsPlanning ?
2. Où sont les sources de **STO100S** (et de son écran) et du projet WinDev **ReservationsStocks** (GDS, autre poste, autre bibliothèque) ? Lequel des deux est utilisé aujourd'hui ?
3. Le bouton « Solder réservation » de ReservationsPlanning (A1) est-il utilisé ? A-t-il déjà soldé des réservations de stock par erreur ?
4. STO490 ne solde que les types de stock valorisés par lot (A2) : voulu ou anomalie ?
5. Les + 5 caisses de DOSREP (A5) et la suppression totale des réservations d'un dossier PET (A4) sont-elles des règles à garder ?
