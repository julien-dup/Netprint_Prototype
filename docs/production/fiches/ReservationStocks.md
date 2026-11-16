# Réservation des stocks pour un dossier de fabrication (AJ001 / AJ002)

> *Objet :* identifier ce que recouvre « réservation stocks » dans le périmètre du module ordres / dossiers de fabrication, et documenter ce qui est lisible.
> *Sources lues :* `D:\Mes Projets\ReservationsStocks` (projet WinDev de saisie, §9), `D:\dvp\sources AS400\NP11\STOREVNAV.clp`, `X:\NP11SRC\temp` (RPG, CLP, PF/LF), `D:\Mes Projets\ReservationsPlanning`, `D:\Mes Projets\GammeDP2`, `D:\Mes Projets\ComposantsExternes\FEN_RecReservation.wdw`, cartographie `D:\docs\Netprint\cartographie-db2\` (`carto_tables.csv`, `carto_windev_projets.csv`, `programmes_fichiers.csv`, `carto_programmes.csv`), fiches existantes `retrodoc-saas\fiches\STOCK03.md` et `Mouvements de stock\fiches\STO061.md`.
> *Date d'analyse :* 2026-11-13.

## 1. Conclusion : ce qui correspond à « réservation des stocks pour un dossier de fabrication »

C'est le couple de tables **AJ001 (en-tête) / AJ002 (détail) « Fichier des Réservations »**. Une réservation :
- bloque une quantité de **papier, de matière, de semi-fini ou d'article** d'un type de stock et d'un dépôt ;
- est **imputée sur un dossier** (`REDOS / REDCLE` en en-tête, `RDDOS / RDDCLE / RDDLIG` en détail) ;
- est consommée par les **sorties sur réservation** ;
- est cumulée dans la position de stock **AK00F.PRQRES** (quantité réservée), qui fait baisser le disponible.

Volumes (cartographie) : AJ001 124 147 lignes, AJ002 179 764 lignes, tables actives et journalisées. Domaine : DOS (9 programmes), STO (5-6), NEG (2).

**La saisie.** DOS510 appelle encore le programme 5250 **STO100S** par la touche **F15 « Gestion des réservations »**, pour les dossiers de type 1 et 2 (`DOS510.rpgle` l. 1239-1262). Le source de STO100S n'est pas dans NP11 (seuls `STO100C.clp` et `STO100CLP.clp` existent). D'après l'utilisateur, STO100S est **remplacé par le projet WinDev `ReservationsStocks`** (`D:\Mes Projets\ReservationsStocks`, 31 tables selon la cartographie). Ce projet est documenté au **§9**. Le lien entre la touche F15 et l'exécutable ne figure dans aucun des sources lus (RPG NP11, projets WinDev).

Les §4 à §6 décrivent les programmes **autour** de la saisie : création automatique (DOSREP), consommation (STO061), dates (DIR032), soldes (STO490, DOS700), suppression (DOS591), recalcul du réservé (STOCK03).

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
    A[Création<br/>WinDev ReservationsStocks<br/>remplace STO100S / DOS510 F15<br/>ou DOSREP automatique] --> B[AJ001 + AJ002<br/>RDQRES]
    B --> C[STOREVNAV : MAJPMP, STOCK04, STOCK03<br/>AK00F.PRQRES += reste à sortir]
    B --> S[Solde, suppression, réactivation<br/>WinDev ReservationsStocks]
    B --> D[DIR032<br/>date probable selon planning]
    B --> E[Sortie sur réservation SR<br/>STO061 : RDQSOR += qté]
    E -->|RDQRES ≤ RDQSOR| F[RDSOLD = S]
    B --> G[Solde : STO490, DOS700<br/>RESOLD / RDSOLD = S<br/>PRQRES -= reste]
    B --> H[Suppression : DOS591 dossier PET]
```

## 4. Règles métier relevées

- **R1. Saisie depuis le dossier (DOS510 F15).** Disponible pour les dossiers de type `CCTYPC` 1 ou 2 (fabrication client, fabrication mise en stock). Autorisation par PRTAUTO sur le programme `STO100`, puis `CALL STO100S` avec `PAR1` et `PAR15` (société, n° de réservation 0, dossier, clé). *(DOS510.rpgle l. 760-763, 1239-1262)*
  - `STO100C.clp` (lanceur hors dossier) contrôle d'abord par `FRACCPRT` qu'aucun changement de période (`STO210`) n'est en cours ; sinon message « ATT: Changement de période en cours. » et sortie. *(STO100C.clp)*
  - Les autorisations PRT000P1 du programme `STO100` (AOPT01-04 : total, création, modification, suppression) sont lues par ReservationsStocks (§9.2) et aussi par ReservationsPlanning (`FEN_ResasPlanning` l. 1617-1628), ce qui montre que ReservationsPlanning est un clone du projet de réservations de stock.
  - La saisie elle-même est décrite au §9 (WinDev ReservationsStocks).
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
| AJ001 | **ReservationsStocks** (création, modification, solde, réactivation, suppression : §9.8), STO100S (source absent), DOSREP (création), DIR032 (dates), STO061 (solde), STO490, DOS700 (solde), DOS591 (suppression), STO110P / STO116P (bon imprimé), STO411 (report), **ReservationsPlanning (anomalie A1)** | DOS510, DOS500S, AJ001R2, STO046, STO091, STO135P, FEN_RecReservation… |
| AJ002 | mêmes programmes + NEG510 / NEG520 / NEG300 / PRO500S (négoce), EXP010S (BL) | STOCK03, STOCK01, STOCK02, STO046, STO255P, STO260P… |
| AK00F | STOCK03 (`PRQRES`, appelé par ReservationsStocks via STOREVNAV), STO490 et DOS700 (diminution directe), DOSREP (création de position) | ReservationsStocks (disponible `PRQENT − PRQRES`) |
| AB003 / AB002 | ReservationsStocks (`F3RES`, `F3AARE/MMRE/JJRE`, `F3WRES = 'N'` ; idem `F2…` pour les matières) | ReservationsStocks (lignes à réserver `F3WRES / F2WRES = 'O'`) |
| AA00082 (`RTABLE = 'RV'`) | ReservationsStocks (compteur `TNUM`), DOSREP via GETNUM | |
| PRTLCK (`PLFIC = 'RESA'`) | ReservationsStocks (verrou de modification) | |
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
2. Les règles de saisie (contrôles, choix du lot, édition du bon) sont celles du projet ReservationsStocks (§9). La saisie se fait en **unité de stock** sans conversion. La conversion en feuilles (`conversionur`) ne sert qu'à l'impression du bon. STO141B n'est pas appelé.
3. La date probable (R5) dépend du planning (ABDIRIMP, alimenté par Direct Planning). Elle se reprend telle quelle dès que la gamme planifiée existe dans le SaaS.
4. Solde : un seul service « solder les réservations d'un dossier », appelé par le solde du dossier et par l'écran de solde, **sans** la restriction `TSMETH = '2'` si l'utilisateur la confirme comme anomalie.

## 8. Questions pour l'utilisateur

1. « Réservation stocks » désigne-t-il bien les réservations AJ001 / AJ002 (papier, matière, emballage) d'un dossier, et non les réservations de capacité de ReservationsPlanning ?
2. ~~Où sont les sources de STO100S et de ReservationsStocks ?~~ Réponse : ReservationsStocks remplace STO100S. Ses sources sont dans `D:\Mes Projets\ReservationsStocks` (§9). Les questions sur la saisie sont au §9.12.
3. Le bouton « Solder réservation » de ReservationsPlanning (A1) est-il utilisé ? A-t-il déjà soldé des réservations de stock par erreur ?
4. STO490 ne solde que les types de stock valorisés par lot (A2) : voulu ou anomalie ?
5. Les + 5 caisses de DOSREP (A5) et la suppression totale des réservations d'un dossier PET (A4) sont-elles des règles à garder ?

## 9. Saisie des réservations : WinDev ReservationsStocks (remplace STO100S)

> *Source :* `D:\Mes Projets\ReservationsStocks` (WinDev 31, fichiers du 10/07/2026), lu en texte (blocs `code :`), sans base.
> Environ 1 500 lignes de WLangage utiles, dont `FEN_SaisieResa` (≈ 650), `FEN_ResasStocks` (≈ 500) et `FEN_CreationResa` (≈ 200).

### 9.1 Composition du projet

| Élément | Rôle |
|---|---|
| `FEN_ResasStocks` | Fenêtre principale : critères, liste des réservations, barre d'outils et menu contextuel (ajouter, modifier, copier, supprimer, imprimer, solder, réactiver), menu Paramétrage / Valeurs par défaut |
| `FEN_CreationResa` | Première étape d'une création : type papier ou matière, type de stock, dépôt, dossier **ou** client, dates, case « éléments du dossier » |
| `FEN_SaisieResa` | Saisie d'une réservation (en-tête + lignes), en création (`Traitement = "1"`), modification (`"2"`) ou copie (`"3"`) |
| `FI_PapMat` | Fenêtre interne utilisée pour les lignes, papier ou matière selon son paramètre `Type` (zone répétée `ZR_DetailLigne`) |
| `FI_Papier`, `FI_Matière` | Anciennes versions des lignes. Seules les procédures `InitPapierSAV` / `InitMatiereSAV` (jamais appelées) et du code en commentaire les utilisent : **code mort** |
| `FI_CriteresPapier`, `FI_CriteresMatieres` | Critères complémentaires de la liste (papier : n°, désignation, norme ; matière : n°, désignation) |
| `FEN_Impression` | « Voulez-vous imprimer le bon de réservation ? » : nombre d'exemplaires, impression rapide |
| `FEN_ValeursParDefaut` | Préférences du poste (fichier INI, §9.10) |
| `ETAT_Reservation` (+ sous-état `ETAT_AB003`), `ETAT_Conditionnement` | Bon de réservation (papier / matière) et fiche de conditionnement |
| `ProcéduresGlobales.wdg` | Une seule procédure : `AppelSTOREVNAV` (§9.9) |
| Composants externes | `Connexion` (connexion, société, profil, `BibPgm`, `FEN_Paramétrage`), `RechercheDossiers`, `RechercheClient`, `RecherchePapier`, `RechercheMatiere`, `RechercheNormes`, `RechercheDepot`, `RechercheLot`, `RechercheCdeFrs`, `ConsStkPapier`, `ConsStkMatiere` |

Connexion : `COL_ProcéduresGlobales.Process_Connexion` du composant `Connexion` (code de `FEN_ResasStocks`). Les fenêtres et le projet ne contiennent **aucune** chaîne de connexion ni aucun mot de passe en clair. Ils sont gérés par ce composant.

### 9.2 Lancement et autorisations

- **Paramètres de la ligne de commande** (`FEN_ResasStocks`, ouverture) : `LigneCommande(1)` = société (remplace `CodeSoc` si non nul), `(2)` = n° de dossier, `(3)` = clé, `(4)` = type de réservation `P` / `M`, `(5)` = type de stock (papier).
  - Société seule : la liste s'ouvre vide (rien n'est chargé).
  - Société + dossier sans `(4)` : la liste s'ouvre filtrée sur le dossier et se charge (`BTN_Chargement`).
  - Avec `(4)` : la liste se ferme et `FEN_CreationResa` s'ouvre **en création directe** (§9.4).
- **Autorisations** (`InitVarGlobales`) : PRT000P1 `APGM = 'STO100'`, AOPT01-04 = total, création, modification, suppression. On lit la ligne du groupe (`AI00F.AGROUP` du profil) puis celle de l'utilisateur (`AUSR`). **La ligne de l'utilisateur prime** sur celle du groupe. `**` sur Total : « Vous n'êtes pas autorisé aux réservations de stocks. » et fermeture. `**` sur Création, Modification ou Suppression grise les boutons concernés. Les contrôles sont refaits au clic : « Vous n'êtes pas autorisé à la création / modification / suppression de réservation. ». AOPT05-08 ne sont pas lues. Le solde et la réactivation ne dépendent d'**aucune** autorisation.
- Titre de la fenêtre : « Réservations de stocks (Société n RS) » (`AA0007.SRS`). Données lues au démarrage : `STO005.PSTYPM` (type de stock matières) et `PSDEPP` (dépôt principal). `DOS005.PMJRESA` est lu mais jamais utilisé.
- **Pas** de contrôle du changement de période en cours, contrairement à `STO100C.clp` (FRACCPRT / STO210, R1).

### 9.3 Liste (`FEN_ResasStocks`)

**Critères :** `Sel_Type` (T = tous, P = papier, M = matière), `SAI_NResa`, `SAI_NOF` + `SAI_CleOF` (F4 : `FEN_RecDossiers`), `COMBO_TypeStock` (AG00F, `TSPOUM` selon le type), `COMBO_Depot` (B100F, `DTAG <> '*'`), `INT_Soldees` (avec les soldées). Il y a aussi la fenêtre interne `FI_Criteres` : `FI_CriteresPapier` (`SAI_Papier`, `SAI_Designation`, `SAI_Norme`) ou `FI_CriteresMatieres` (`SAI_Matiere`, `SAI_Designation`). `BTN_SansNom1` remet les critères à zéro.

**Contrôle** (`Controle`) : si un n° d'OF est saisi, il doit exister dans AB001. Sinon : « Le dossier n'existe pas. ».

**Requête** (`BTN_Chargement`) : `SELECT DISTINCT` sur AJ001 `a` ⟕ AJ002 `b` ⟕ B100F (dépôt) ⟕ AB001 (dossier) ⟕ AA0003 `e` (client du dossier) ⟕ AA0003 `i` (client de la réservation `REGEN/RECLI`), avec une jointure interne sur AG00F `TSPOUM IN ('P','M')`. Pour le papier, la requête joint en plus AE0004 (sous-sorte) et AA00081 `SP` (sorte). Pour la matière, elle joint C000F (`RDREF = DIGITS(RMATIE)`).
- Filtres : société ; puis **soit** `RERES` (n° saisi : `Sel_Type` passe à T et les autres critères sont ignorés), **soit** `REDOS`, `RETSTO`, `REDEP`, `RESOLD <> 'S'` (sans « avec soldées ») et les critères papier / matière. Papier : `RDREF` sur 6 chiffres. Chaque mot de la désignation est cherché par `LIKE` sur le libellé de sorte ou de sous-sorte, ou par égalité sur le code de sorte ou de sous-sorte. La norme filtre `TNORM`. Matière : `RDREF`, et chaque mot par `LIKE` sur `GNOM`.
- Tri `RERES DESC`, pas de limite de lignes.
- Colonnes : type de stock, n°, date de réservation, date d'utilisation (`REAAPR…`, vide si 0), dossier `nnnnnC`, désignation `CCDES1`, client (celui du dossier ou, sans dossier, celui de la réservation), dépôt. Colonnes cachées : `RESOLD`, `TSPOUM`, `REDEP`, `TSEDBR`. Une réservation soldée a son n° en rouge clair.
- À la sélection (`TABLE_Resas`) : une réservation soldée grise Solder, Modifier et Supprimer et active Réactiver ; une réservation ouverte fait l'inverse. Puis les autorisations s'appliquent.

### 9.4 Création (`BTN_Ajout` → `FEN_CreationResa` → `FEN_SaisieResa`)

- **N° provisoire** affiché : `AA00082.TNUM + 1` (`RTABLE = 'RV'`).
- Zones : `SEL_TypeResa` (P / M ; si la liste était sur T, P par défaut), `COMBO_TypeStock` (AG00F du type, valeur par défaut de l'INI ou de la liste), `COMBO_Depot` (dépôt par défaut de l'INI), `SAI_Dossier` + `SAI_CleDossier` (F4 : `FEN_RecDossiers`), `SAI_CptGen` (initialisé à `CpteGen` du composant) + `SAI_CptAux` (F4 : `FEN_RechercheClient`), `SAI_DateResa` (jour), `SAI_DateUtilisation`, `Int_EltsDossier` (« éléments du dossier »).
- À la saisie de la clé de dossier : libellé `CCDES1`. Si l'option `AlimDateUtil` est cochée, la date d'utilisation devient la date de livraison du dossier `CCDTLA/M/J`.
- **Contrôles** (`FEN_CreationResa.Controle`) :
  - type de stock obligatoire ;
  - en papier, si `AG00F.TSOPT6 = 'O'`, « éléments du dossier » est forcé ;
  - **dossier ou client, l'un des deux exactement** : « Vous devez renseigner le dossier ou le client. » ;
  - dossier : AB001 avec `CCTYPC IN ('1','2')`, sinon « Le dossier n'existe pas. ». S'il est soldé (`CCTAGS = 'D'`) : « Le dossier est soldé. » ;
  - éléments du dossier sans dossier : « Le n° de dossier doit être renseigné si chargement des éléments du dossier. » ;
  - client : AA0003 `CTAG <> '*'`, sinon « Le client n'existe pas. » ;
  - date de réservation obligatoire. Hors lancement par la ligne de commande : date d'utilisation obligatoire et ≥ date de réservation ;
  - dépôt obligatoire.
- **Création directe depuis un dossier** (ligne de commande avec `(4)`) : type `(4)`, type de stock `(5)` en papier ou `PSTYPM` en matière, dossier `(2)`/`(3)`, éléments du dossier forcés, dépôt `PSDEPP`. Si les contrôles passent, la validation est automatique et la fenêtre reste invisible.
- **Chargement des éléments du dossier** (`FEN_SaisieResa.InitPapier` / `InitMatiere`, création seulement) :
  - **Papier** : lignes papier du dossier **AB003** ⟕ AB001 ⟕ B7000F, avec `F3PAP <> 999999`, `F3WRES = 'O'` (à réserver), `F3FOUB = AG00F.TSFOUB` (feuille / bobine du type de stock) et `F3TSTO` vide ou égal au type de stock. Quantité proposée = `F3QTE × (100 + CCTOLP) / 100` **si l'unité de stock du papier `FSUS` diffère de l'unité de la ligne `F3US`**, sinon `F3QTE`, **sans conversion d'unité**. N° de ligne du dossier = `F3LIG`.
  - **Matière** : lignes matière du dossier **AB002** ⟕ C000F, avec `F2WRES = 'O'`, `F2TSTO` vide ou égal au type, `GSTK = 'O'` (matière gérée en stock). Quantité = `F2QTE`. Ligne = `F2LIG`.
  - Sans éléments du dossier, une ligne vide est ajoutée.

### 9.5 Lignes (`FI_PapMat.ZR_DetailLigne`)

| Zone | Contenu |
|---|---|
| `SAI_Reference` | N° papier (B7000F) ou matière (C000F). F4 / `BTN_RecPapier` : `FEN_RecPapier` ou `FEN_RecMatiere` |
| `LIB_Designation` | Papier : réf. gamme `TRFGAT`, `PMOT`, sorte (si `TSOPT1 = 'O'`), sous-sorte (+ `TLIB2`), couleur, grammage (sauf `TAPFRD = 'O'`), épaisseur, « Fmt L x H mm » (feuille) ou « Lze L mm » (bobine), norme. Matière : `GNOM`, `GDES2`, `GOPT04` (si `TSOPT1 = 'O'`), texte `C000T.MTTXT` |
| `SAI_Qte` | Quantité réservée, **en unité de stock** (`LIB_US` = `FSUS` papier ou `GUS` matière) |
| `SAI_Depot` | Dépôt de la ligne (facultatif ; vide = dépôt de l'en-tête). F4 : `FEN_RecDepot` |
| `SAI_Lot` | Visible si `AG00F.TSLOT = 'O'` ou (`TSMETH = '2'` et `TSOPT5 = 'C'`). `BTN_RecLot` : `FEN_Lots` (lot AL00F) si `TSOPT5 = 'C'`, `TSLOT = 'O'`, `TSMETH <> '2'` ; `FEN_RecCdeFrs` (**n° de commande fournisseur** dans la zone lot) si `TSMETH = '2'` et `TSOPT5 = 'C'` |
| `SAI_Observation` | Observation (`RDOBS`) |
| Cachées | `LIB_NLigne`, `LIB_NLigneDossier`, `LIB_Ajout`, `LIB_Qte` (qté d'origine), `LIB_DejaUtlisee` (`RDQSOR`), `LIB_Solde` (`RDQRES − RDQSOR`), `LIB_SoldeOrigine`, `LIB_RefOrigine`, `LIB_DepotOrigine`, caractéristiques papier (`LIB_Sorte`, `LIB_SousSorte`, `LIB_FOUB`, `LIB_BCK`, `LIB_Grammage`, `LIB_Couleur`, `LIB_Largeur`, `LIB_Hauteur`), `LIB_Famille`, `LIB_SousFamille` |

Contrôles à la sortie de la référence (`FI_PapMat.SAI_Reference`) :
- papier inexistant : « La référence papier n'existe pas. » ;
- `B7000F.FTSTO` renseigné et différent du type de stock : « Le type de stock du papier doit être identique au type de stock de la réservation. » ;
- `FEUBOB` différent de `TSFOUB` : « Le papier doit être du même type que le type de stock. (feuille ou bobine) » ;
- matière : contrôles équivalents sur C000F / `GTSTO`.

Boutons de `FEN_SaisieResa` :
- `BTN_Ajouter` : nouvelle ligne, n° = dernier + 1 ;
- `BTN_Supprimer` : marque « Ligne Supprimée », refusé si la ligne est soldée ou déjà utilisée (« Suppression impossible. La ligne est soldée ou des quantités ont déjà été utilisées. ») ;
- `BTN_Solder` (modification seulement) / `BTN_Reactiver` : marquent la ligne soldée ou la réactivent ;
- `BTN_Stock` : consultation de stock `FEN_ConsStockPapiers` / `FEN_ConsStkMatieresNew`.

En modification, une ligne déjà utilisée (`RDQSOR > 0`) a sa référence grisée. Une ligne soldée a toutes ses zones grisées.

### 9.6 Contrôles à la validation (`FEN_SaisieResa.Controle`)

1. Date de réservation et date d'utilisation obligatoires. Date d'utilisation ≥ date de réservation.
2. Dossier **ou** client (exclusif). Dossier de type 1 / 2, existant, non soldé (`CCTAGS = 'D'`). Client existant.
3. Pour chaque ligne ni supprimée ni soldée :
   - référence obligatoire, existante, du même type de stock (`FTSTO` / `GTSTO`) ;
   - dépôt de ligne existant ;
   - quantité non nulle (« La quantité doit être renseignée. ») et ≥ quantité déjà utilisée (« La quantité ne doit pas être inférieure à la quantité utilisée. ») ;
   - lot : si `TSOPT5 = 'C'`, `TSLOT = 'O'`, `TSMETH <> '2'`, le lot doit exister dans **AL00F** (`PLTSTO`, `PLREF`, `PLLOT`, `PLDEP` = dépôt de ligne ou d'en-tête). Sinon : « Le lot n'existe pas. » ;
   - commande : si `TSMETH = '2'` et `TSOPT5 = 'C'`, le lot est un n° de commande fournisseur **A1001** (`CECDE`, `CETSTO`). Sinon : « La commande n'existe pas pour le type de stock … » ;
   - **disponible** (première ligne de chaque référence seulement) : si le dépôt de l'en-tête est de type `B100F.DTYD = 'C'`, le disponible est `AK00F.PRQENT − PRQRES` du dépôt. Sinon, c'est la somme sur les dépôts papier / matière non `C`, filtrée sur le dépôt de la ligne ou de l'en-tête. Si disponible − quantité + quantité d'origine < 0 : message « Plus de disponibilité en stock pour la référence … (Quantité disponible : …) ». **Simple avertissement, la validation continue.**

### 9.7 Modification, copie, solde, réactivation, suppression

- **Modification** (`DoubleClicResa`, `BTN_Modifier`, `OPT_Modifier`) :
  - refusée si la réservation est soldée (« La réservation est soldée. ») ;
  - **verrou** : si une ligne `PRTLCK` (`PLFIC = 'RESA'`, `PLCLE` = société 4 + n° 5) existe, message « La réservation est en cours de modification par <profil>. ». Sinon, le verrou est inséré avec le profil ;
  - type de stock et dépôt de l'en-tête sont grisés ; dossier, client et dates restent modifiables ;
  - à la fermeture de `FEN_SaisieResa`, le verrou est supprimé (`DELETE PRTLCK` sur le n° reçu). Une fermeture sans valider propose « Voulez-vous sauvegarder ? ».
- **Copie** (`BTN_Copie`, autorisation création) : `FEN_SaisieResa` en `Traitement = "3"`. Elle recharge l'en-tête (dossier, client, dates) et les lignes de la réservation d'origine **sans** quantité utilisée ni état soldé. Le n° provisoire est `TNUM + 1`. Elle est enregistrée comme une création (`AjoutResa`).
- **Solder la réservation** (`BTN_Solder` de la liste, verrou contrôlé, « Voulez-vous solder la réservation n définitivement ? ») : `AJ001.RESOLD = 'S'`, puis `AJ002.RDSOLD = 'S'` pour **toutes** les lignes, puis `AppelSTOREVNAV` pour chaque ligne (dépôt de la ligne, sinon de l'en-tête). Aucune condition sur `TSMETH`, contrairement à STO490 (R8).
- **Réactiver** (`BTN_Reactiver` de la liste, « Confirmez-vous la réactivation de la réservation ? ») : `AJ001.RESOLD = ' '` seulement.
- **Supprimer** (`BTN_Supprimer`) : refusée si :
  - la réservation est verrouillée ;
  - l'utilisateur n'a pas l'autorisation ;
  - `RESOLD` vaut `S` ou `O` (« Suppression impossible, la réservation est soldée. ») ;
  - une ligne a `RDQSOR > 0` (« Suppression impossible, des quantités ont été utilisées. »).

  Après « Confirmez-vous la suppression de la réservation n ? » : `DELETE AJ001`, `DELETE AJ002`, puis `AppelSTOREVNAV` par ligne.
- **Solder / réactiver une ligne** : dans `FEN_SaisieResa`, enregistré par `ModifResa` (§9.8).

### 9.8 Écritures

| Action (procédure) | Table | Écriture |
|---|---|---|
| N° (`AjoutResa`) | AA00082 | `SELECT TNUM … RTABLE = 'RV'`, +1, `UPDATE AA00082 SET TNUM` (même compteur que le `GETNUM 'RV'` de DOSREP) |
| Création (`AjoutResa`) | AJ001 | `INSERT` : `RSOC`, `RERES`, `RETSTO`, `REDEP`, `REEDIT = ''`, `REAA/REMM/REJJ` (réservation), `REAAPR/REMMPR/REJJPR` (utilisation), `REDOS`, `REDCLE`, `RESOLD = ''`, `REGEN`, `RECLI` |
| | AJ002 | `INSERT` par ligne non supprimée, **renumérotée 1..n** : `RDTSTO` (type de l'en-tête), `RDDEP` (dépôt de ligne, sinon d'en-tête), date probable = date d'utilisation, `RDEDIT = ''`, `RDDOS/RDDCLE`, `RDDLIG` (ligne du dossier, 0 sinon), `RDREF` (6 chiffres), `RDLOT`, `RDFAM/RDSFAM`, `RDSORT/RDSSOR/RDFB/RDBCK/RDGRAM/RDCOLO/RDLARG/RDHAUT`, `RDQRES`, `RDQSOR = 0`, **`RDQRML = 0`, `RDQRUN = 0`**, `RDUS`, `RDSOLD = ''`, `RDIND = ''`, `RDOBS` |
| | AB003 (papier) / AB002 (matière) | Si éléments du dossier : `F3RES` / `F2RES` = n° de réservation, `F3AARE/MMRE/JJRE` (`F2…`) = date d'utilisation, **`F3WRES` / `F2WRES = 'N'`** (ligne du dossier réservée), sur la ligne `F3LIG` / `F2LIG` |
| | IBM i | `AppelSTOREVNAV(référence, dépôt, type)` par ligne |
| Modification (`ModifResa`) | AJ001 | `UPDATE` des dates, `REDOS/REDCLE`, `REGEN/RECLI` |
| | AJ002 | Ligne supprimée : `DELETE` (`RDRES`, `RDLIG`). Ligne existante : `UPDATE` des dates, du dossier, de la référence, du lot, des caractéristiques, de `RDQRES`, `RDUS`, `RDDEP`, de `RDOBS` et de **`RDSOLD = ''`**. Nouvelle ligne : `INSERT` avec son n° affiché. Ligne soldée dans l'écran (et non soldée à l'origine) : `RDSOLD = 'S'` |
| | AJ001 | `RESOLD = 'S'` si toutes les lignes restantes sont soldées |
| | IBM i | `AppelSTOREVNAV` pour chaque ligne touchée, et aussi pour l'ancienne référence ou l'ancien dépôt quand ils changent |
| Solde / réactivation / suppression (liste) | AJ001 / AJ002 | Voir §9.7 |
| Verrou | PRTLCK | `INSERT` à l'ouverture en modification, `DELETE` à la fermeture de la saisie |

Toutes les requêtes sont **concaténées**, sans paramètre et sans transaction (une erreur SQL affiche « Erreur SQL : … » et le traitement continue).

### 9.9 Appel IBM i : STOREVNAV

`AppelSTOREVNAV(Ref, Depot, TypeStock)` (`ProcéduresGlobales.wdg`) exécute `CALL QSYS2.QCMDEXC('call <BibPgm>/STOREVNAV parm(''<soc 4><type 2><dépôt 3><réf 6><11 blancs>'')')`. `BibPgm` vient du composant Connexion. Une ancienne version, en commentaire, codait `np11p` en dur.

`STOREVNAV.clp` (NP11, « Appel des revalo de stocks depuis WinDev », avril 2014) ajoute AXICOM, NP11SPE et la bibliothèque de `DNP11P`. Il appelle ensuite **MAJPMP**, **STOCK04** puis **STOCK03** avec ce paramètre, et ignore les erreurs (`MONMSG CPF0000`). Le réservé `AK00F.PRQRES` est donc recalculé par STOCK03 (R7), **un appel par ligne** (jusqu'à 3 par ligne modifiée).

Pas de GETNUM : le n° vient du compteur AA00082 lu et réécrit par l'écran. Pas d'appel à STO141B.

### 9.10 Impression et valeurs par défaut

- Après une validation, `FEN_Impression` demande « Voulez-vous imprimer le bon de réservation ? » (nombre d'exemplaires, `INT_ImprRapide`). Depuis la liste, c'est `BTN_Imprimer`.
  - Si `AG00F.TSEDBR = '1'` : **`ETAT_Reservation`**. Une page par ligne, avec le dossier (code-barres `nnnnnC`), le client, `CCDES1/2`, le n° de réservation, la référence (code-barres), la quantité et l'unité, la désignation papier ou matière, le grammage, le format, le coloris, la norme, l'épaisseur et l'observation. Papier en feuilles : la quantité est convertie en feuilles (`conversionur`, unité « Fles ») si `RDUS ≠ 'UN'`, et le sous-état `ETAT_AB003` affiche les lignes papier du dossier (`F3SECP`, `F3LRFT`, `F3HAFT`, `F3QTE`, `F3NTR`, `F3NTRG`).
  - Sinon : **`ETAT_Conditionnement`** (fiche de conditionnement) : répartition AB0020 du dossier, articles SPF010 (matières UC / `AMATBA` / `AMATPA`), `SUM(RDQRES)` de la matière UC, `SUM(NEG100.DNQTEC)`.
  - L'impression **ne met pas** `REEDIT` / `RDEDIT` à jour.
- **Valeurs par défaut** (`FEN_ValeursParDefaut`, `InitValeursDefaut`) : fichier **`ResasStocks.Ini`** dans le répertoire de l'exécutable (`fRepExe()`), section `GENERAL`. Elles valent donc par poste, ou pour tout le monde si l'exécutable est partagé. Clés : `TypeResaDefaut` (T / P / M), `DepotDefaut`, `TypeStockPapierDefaut`, `TypeStockMatiereDefaut`, `AvecSoldeesDefaut`, `AlimDateUtil` (date d'utilisation = date de livraison du dossier), `EditionRapide`, `NomImprimante`.

### 9.11 Anomalies relevées (à ne pas reproduire)

- **B1. Filtre de clé d'OF perdu** (`BTN_Chargement`) : la condition `redcle` est ajoutée à la variable `SqlAchatP` et non à `MonSql`. La liste par OF ignore donc la clé.
- **B2. Numérotation non protégée** (`AjoutResa`) : lecture puis mise à jour de `AA00082.TNUM 'RV'` sans verrou ni contrôle d'erreur. Deux créations simultanées, ou une création WinDev en même temps qu'un `GETNUM` de DOSREP, peuvent obtenir le même n°.
- **B3. Pas de transaction** : en-tête, lignes, AB003/AB002 et appels STOREVNAV sont indépendants. Une erreur en cours de route laisse une réservation partielle.
- **B4. Réactivation incomplète** (`BTN_Reactiver` de la liste) : seul `RESOLD` revient à blanc. Les lignes restent `RDSOLD = 'S'` et STOREVNAV n'est pas appelé. La réservation apparaît ouverte mais ne réserve rien tant que les lignes ne sont pas réactivées une à une.
- **B5. Verrou fragile** : il est posé seulement en modification, mais supprimé à la fermeture de toute saisie. En **copie**, la fermeture supprime le verrou de la réservation d'**origine**, éventuellement posé par un autre utilisateur. Le verrou reste en place après un arrêt brutal.
- **B6. Disponible : avertissement seulement**, calculé sur la première ligne de chaque référence, avec le type du dépôt de l'en-tête.
- **B7. Quantité proposée depuis le dossier** : la tolérance `CCTOLP` est appliquée seulement quand les unités diffèrent, et sans conversion d'unité (§9.4). À confirmer.
- **B8. Lien au dossier non défait** : la suppression, le solde ou la suppression d'une ligne ne remettent pas `F3WRES / F2WRES = 'O'` ni `F3RES / F2RES` à zéro. En copie, `RDDLIG` vaut 0 : la ligne de dossier d'origine n'est pas recopiée.
- **B9. N° de ligne en modification** : les lignes sont lues sans `ORDER BY`, et le prochain n° est le `RDLIG` de la dernière ligne lue. Si l'ordre n'est pas celui des n°, une nouvelle ligne peut reprendre un n° existant (clé unique AJ002).
- **B10. `RDQRML` / `RDQRUN` toujours à 0**, alors que le PF les destine au bon de réservation. `REEDIT` / `RDEDIT` sont laissés à blanc (DOSREP met `N`).
- **B11. Autorisations** : le solde, la réactivation et la saisie ouverte en copie ne contrôlent pas les droits de modification. La ligne utilisateur remplace entièrement celle du groupe.
- **B12. INI** : quand l'imprimante enregistrée n'existe plus, la nouvelle est écrite sous la clé `Imprimante`, qui n'est jamais relue (au lieu de `NomImprimante`). `FEN_ValeursParDefaut` écrit les types de stock par défaut avec `NumériqueVersChaîne` alors que ce sont des codes alphanumériques.
- **B13. SQL concaténé** partout. Seules les apostrophes de l'observation et des mots de la désignation sont doublées.
- **B14. Code mort** : `FI_Papier`, `FI_Matière`, `InitPapierSAV`, `InitMatiereSAV`, `SuppressionA1002` (vide), lecture de `PMJRESA`.

### 9.12 Questions pour l'utilisateur

1. Comment DOS510 F15 lance-t-il aujourd'hui l'exécutable, et avec quels paramètres (`P`/`M` et type de stock en 4e et 5e position) ? STO100S est-il encore appelé quelque part ?
2. Une réservation **sur client sans dossier** est-elle encore utilisée ?
3. Le disponible doit-il **bloquer** la réservation ou seulement avertir (B6) ?
4. Quantité proposée depuis AB003 : faut-il convertir dans l'unité de stock, et quand appliquer la tolérance `CCTOLP` (B7) ?
5. Solde d'une réservation : faut-il remettre la ligne du dossier « à réserver » (B8) ? Le solde doit-il dépendre de `TSMETH` comme dans STO490 ?
6. Lot = n° de commande fournisseur quand `TSMETH = '2'` et `TSOPT5 = 'C'` : règle à conserver ?
7. Valeurs par défaut : par utilisateur dans le SaaS (aujourd'hui par poste ou par exécutable) ?
