# DOSREP — Répartition des articles par planche d'un dossier de fabrication

> *Source :* `DOSREP.rpgle` (2 938 l.), DSPF `DOSREPFM` (625 l.) — *Type :* RPGLE (SQL embarqué), `bnddir('AXISRV')`
> *Compagnons :* `DOSREPP.rpgle` (917 l., édition), `DOSREPPR` (339 l., fichier d'impression), `DOSREPCLP.clp` (180 l., lanceur de l'édition)
> *Date d'analyse :* 2026-11-13 — *Module :* ordres / dossiers de fabrication (avec DOS510, DOS520, DOS591)
> *Titre dans le source :* « Dossier : repartition des articles par planche » (DL, oct. 2009) ; écran : « Répartition articles ».

## Synopsis

DOSREP sert à saisir **comment les articles d'un dossier de fabrication sont répartis sur les planches** (feuilles imprimées). Le cas type est un dossier qui imprime plusieurs articles (étuis, étiquettes) ensemble. L'écran est un tableau :
- **15 colonnes de planches au plus**, affichées par blocs de 5. Chaque colonne porte un nombre de poses, un code planche, une forme de découpe et un process.
- **Une ligne par article** stocké du dossier, avec sa quantité lancée, la matière d'emballage (« matière UC »), le nombre d'exemplaires par emballage et le **nombre de poses de l'article sur chaque planche**.

Le programme calcule, par planche, le nombre d'exemplaires et le nombre de feuilles, ainsi que le nombre de caisses par article. La répartition peut être reprise d'une **étude d'imposition** (ETU010E / ETU010D) ou d'une **table de travail importée** (TABREPE / TABREPD).

À la validation, DOSREP effectue les mises à jour suivantes :
- il réécrit l'en-tête de répartition **ABREPE** et toutes les lignes **ABREPD** ;
- il rattache l'étude au dossier ;
- il crée ou met à jour **une réservation de matière d'emballage** (AJ001 / AJ002), à raison d'une ligne par article, pour une quantité égale au **nombre de caisses** ;
- il appelle **STOCK03** pour recalculer le réservé ;
- avec F21, il soumet en plus l'édition (DOSREPCLP → DOSREPP).

**Compagnons :**
- **DOSREPP** est le **programme d'édition** de la répartition (« Edition de la répartition article par planche », Y. Buret, nov. 2009). Il n'a pas d'écran et est lancé par DOSREPCLP. Voir § *Édition*.
- **DOSREPFMYB** est une **ancienne version** de l'écran. Il lui manque les formats de choix du process (`DOSREP04`, `DOSREPC4`, `DOSREPW`, `DOSREP34`), la fenêtre `DOSREP05` et la zone cachée `APROC`. DOSREP l'ignore, puisqu'il déclare `DOSREPFM` (l. 113) et écrit `DOSREP04`, `DOSREPC4` et `DOSREP05` (l. 1246, 1268, 2398). La cartographie liste aussi les objets `DOSREPYB`, `DOSREPPYB` et `DOSREPCLPY` (inactif), qui sont des copies de la même époque.

## Appelants et contexte d'appel

| Appelant | Contexte | Lignes |
|---|---|---|
| **DOS510** (tableau de bord du dossier) | C'est un **chapitre** paramétré dans `DOS005` (`PDONnn`), appelé par `CALL EPGM` avec `PAR1` et `PAR2`, `APPEL = 'O'` et `TOPV = 'N'` (fiche DOS510, R1 et R7). | fiche DOS510 |
| **DOS510** (édition du dossier) | Le job d'édition `DOSREP` est proposé dans la fenêtre d'édition pour les types d'édition `DNOR` et `DKE2` (Nortier), ainsi que `ETUI` (hors `ETU2`). Il passe par `EDTPGM` (PRTBCH00), puis DOSREPCLP, puis DOSREPP. Ce chemin n'appelle **pas** DOSREP. | DOS510 l. 2217-2232, 2312-2328, 2332-2344 |
| **DOSREP lui-même** (F21) | DOSREP soumet son édition par `PRTBCH00` (job `DOSREP`, traitement `I`, type `E`, 1 copie). | DOSREP l. 2595-2606 |

La recherche de `DOSREP` dans `DOS510.rpgle` ne donne que le job d'édition (l. 2318) : l'appel du chapitre est dynamique. La recherche complète dans `x:\NP11SRC\temp` n'a pas abouti (lecteur réseau trop lent). D'après la cartographie, ABREPE et ABREPD sont aussi utilisées par les projets WinDev ControleOutillage, EtudeImposition, FormeDeDecoupe, Historiquedossiers et TexteProcess (ABPRC).

**Paramètres** (`*ENTRY`, l. 845-847) :
- `PAR1` (256 c.) : société `PSOC` (1-4), `JOB` (201-210), `APPEL` (211), `PENSEI`, `PCPGEN`, `RETLST`, `TYPGM` ;
- `PAR2` (256 c.) : société `TSOC`, dossier `TDOSS` (5-9), clé `TDCLE` (10), `TOPV` (13).
- **Mode consultation** (ind. 25) : `APPEL = 'O'` **et** `TOPV = 'O'` (l. 876-877). Toutes les zones sont alors protégées, et F9 et F21 sont masquées (DDS l. 127, 133).
- **Aucun code retour** n'est posé (pas de `PRET`).

## Écrans et enchaînement

| Format | Rôle |
|---|---|
| `DOSREPC1` / `DOSREP01` | Écran principal. **En-tête :** pour le bloc de 5 colonnes affiché (F17 : 1-5, F18 : 6-10, F19 : 11-15), nb de poses `WRPOSn`, code planche `WRCOnn`, forme de découpe `WRFDnn`, process `WPRCnn` ; n° d'étude rattachée `CTLETU`. **Sous-fichier** (5 lignes par page, 100 au plus) : article, indice, réf. imprimée, qté lancée, matière UC `EDMATU`, emballage par `EDEMBP`, poses sur les 5 planches affichées `WDPOSn`. F11 affiche une 2e ligne avec le nombre de caisses `NBUC` et le libellé de la matière. **Pied (`DOSREP31`) :** total caisses, exemplaires et feuilles par colonne, total général des exemplaires, poses « Vide » (ind. 11). |
| `DOSREP02` | Question posée à l'ouverture : « Des données importées existent pour ce dossier, voulez-vous les utiliser ? (O/N) (Si vous répondez oui, les données existantes seront écrasées) ». |
| `DOSREP03` | Fenêtre F13 « N° d'étude », avec F4 (ETU010R), F7 (forçage) et la confirmation « Les données existantes seront écrasées, voulez-vous continuer ? (O/N) ». |
| `DOSREPW` / `DOSREPC4` / `DOSREP04` | Fenêtre « Process possibles » pour une colonne (code planche, forme, n° de colonne), où l'option 1 choisit le process. |
| `DOSREP05` | Information à la validation : « Le texte du process X pour ce dossier va être supprimé ». |
| `PRTCONFI` | Format de confirmation déclaré, jamais utilisé dans le RPG. |

```mermaid
flowchart TD
    A([DOS510 : chapitre]) --> E[Environnement : STO005, DOS005, DOS006, DOS008, AG00F]
    E --> D{AB001 lu ; dossier soldé et pas en consultation ?}
    D -->|oui| Z([Fin silencieuse])
    D -->|non| T{TABREPE existe et pas en consultation ?}
    T -->|oui| Q[DOSREP02 : utiliser les données importées ?]
    Q -->|O| C2[Chargement TABREPD : SPCHA2]
    Q -->|N| C1[Chargement AB0020 + ABREPD : SPCHAR]
    T -->|non| C1
    C1 & C2 -->|aucun article| Z
    C1 & C2 --> S[DOSREPC1 : répartition]
    S -->|Entrée / F17-F19| K[Contrôles + calculs CalcDet / CalcTot] --> S
    K -->|process manquant, PPROCES=O| P[DOSREPC4 : process possibles] --> S
    S -->|F13| ET[DOSREP03 : étude] -->|chargement ETU010E/D ou remise à blanc| S
    S -->|F4| R[C000R1 / FDD010R / PRC100R / ETU010R] --> S
    S -->|F16| AK[AK00R : stock de la matière UC] --> S
    S -->|F9 / F21 sans erreur| V[SPVAL : ABPRC, ABREPE, ABREPD, ETU010E, AJ001/AJ002, AK00F, STOCK03]
    V -->|F21| B[PRTBCH00 → DOSREPCLP → DOSREPP]
    V --> F([Fin])
    B --> F
    S -->|F3 / F12| F2([Fin sans enregistrer])
```

## Règles métier

- **R1. Paramètres d'environnement.** *(SPENV l. 2797-2820)*
  - `STO005` donne le dépôt principal `PSDEPP` et le type de stock matières `PSTYPM`.
  - `DOS005.PIGNOR` (« ignorer matière répart. ») : si `O`, la matière UC est protégée (ind. 20) et forcée à `999999` au chargement (l. 2098-2101, 2239-2241).
  - `DOS005.PPROCES` (« utilisation process ») active la saisie et le contrôle des process.
  - `DOS006.PUBOX` (« BOX sur FC ou art. ») active le contrôle forme / BOX (R9).
  - `DOS008.PSTYPS` donne le **type de stock des réservations**. S'il est à blanc, c'est `STO005.PSTYPM` qui est pris (l. 2813-2817).
  - `DOS008.PSAUTO` (« util. sortie caisse ») sert à la quantité réservée (R12).
  - `AG00F` donne la période courante du type de stock (création de position).
- **R2. Dossier.** Le dossier est lu dans AB001 (`CHAIN(N)`).
  - Hors consultation, un **dossier soldé** (`CCTAGS ≠ ' '`) fait sortir le programme sans message (l. 879-883).
  - Le paramétrage par type de produit vient de `AA0009` (catégorie du dossier `CCAT` → type de produit), puis de `AA0002` pour cette catégorie, et à défaut pour la catégorie à blanc (l. 898-911). Dans `TPOPT1`, le 8e caractère `TPOBLI = 'O'` rend la forme de découpe obligatoire, et le 9e caractère `TPGEST = '1'` active le contrôle des poses de la forme (DS l. 641-651).
  - Le devis du dossier (`D5000L1`, coût `C`) donne `DEETUD`, l'étude du devis, proposée par défaut à F13 (l. 891-894, 1019-1025).
- **R3. Étude rattachée.** Si une étude ETU010E est déjà rattachée au dossier (`ETU010EL1` par dossier), son n° est affiché et l'**ind. 21 protège les poses** de l'en-tête et des lignes, ainsi que les formes (l. 885-889 ; DDS l. 73-104, 336-373).
- **R4. Chargement des lignes (SPCHAR).** *(l. 2018-2167 ; curseur VUE1 l. 852-864)*
  - Les lignes AB0020 du dossier avec `LAQTEC > 0` sont lues, avec en jointure externe ABREPD sur le même n° de ligne `LALIG`.
  - Seuls les **articles gérés en stock** (`ASTK = 'O'`) et sans `AOPT6 = 'O'` sont retenus (l. 2065-2068).
  - Les **lignes d'un même article + indice sont regroupées** : seule la 1re ligne AB0020 est affichée, et sa quantité devient la **somme des quantités lancées** de l'article (tables `TART`/`TQTE` de 100 postes, l. 2071-2083, 2141-2164).
  - Sans ABREPD, ou si ses zones sont à 0, la matière UC et l'emballage par reprennent ceux de l'article (`SPF010.AMATUC`, `AEMBP`) (SPLIB l. 2368-2381).
  - Pour chaque ligne, le programme lit la ligne de réservation AJ002 (n° de réservation `ABREPE.LRRESM` + `LALIG`). Une ligne **déjà entamée** (`RDQSOR ≠ 0`) ou **soldée** (`RDSOLD = 'S'`) allume l'ind. 10, qui protège la matière et l'emballage (l. 2114-2119 ; DDS l. 58-71).
  - **S'il n'y a aucun article, le programme se termine sans message** (l. 933-937).
- **R5. Données importées (SPCHA2).** *(l. 918-932, 2171-2271)*
  - Si un en-tête **TABREPE** existe pour le dossier (et pas en consultation), la question DOSREP02 est posée.
  - Sur **O**, l'en-tête et les lignes sont repris de TABREPE / TABREPD, triés par `LALIGXL` (« n° ligne feuille XL »). Ce chargement **ne regroupe pas** les articles.
  - Après la validation, TABREPE et TABREPD sont supprimées pour le dossier (l. 2580-2593).
  - Aucun programme RPG cartographié n'écrit dans ces tables (voir Questions).
- **R6. Reprise d'une étude (F13, DOSREP03).** *(l. 1018-1138)*
  - Si l'étude actuelle est **exportée** (`ETEXP = 'O'`), elle ne peut être remplacée que **par forçage F7** (ind. 66, ETU0006).
  - La nouvelle étude doit exister (61, ETU0001) et ne pas être soldée (`ETSOLD = 'O'` : 62, ETU0002). Elle ne doit pas être rattachée à un autre dossier (`ETDOSS ≠ 0` et `≠` dossier : 63, ETU0003).
  - Elle doit concorder avec les articles (64, ETU0004, SPART l. 1973-2014) : les articles stockés du dossier (`ASTK = 'O'`, `AOPT6 ≠ 'O'`) et les articles de l'étude ETU010D doivent être les mêmes, dans les deux sens.
  - Aucun article de l'étude ne doit avoir `EDAINEX = 'O'` (« article inexistant ») (65, ETU0005).
  - Si des poses sont déjà saisies sur le bloc affiché, ou si l'on change d'étude, la confirmation (ind. 13) est demandée. Sur N, rien ne change.
  - **Chargement (SPCHGETU l. 2275-2334) :** les poses, codes planche et formes de l'en-tête sont pris dans ETU010E (`ETPOSn`, `ETCOnn`, `ETFDnn`), **pas les process**. Les poses de chaque article sont prises dans ETU010D (`EDPOSn`, article + indice), puis l'ind. 21 est allumé.
  - **N° d'étude saisi à 0 :** l'étude est détachée. Les poses, codes et formes de l'en-tête, ainsi que toutes les poses des lignes, sont remis à zéro ; les process sont conservés (SPRAB l. 2338-2364).
- **R7. Poses vides.** Quand une étude est rattachée, la ligne « Vide » du pied affiche, pour chaque colonne du bloc, la différence entre les poses de l'en-tête et la somme des poses des lignes (SpVide l. 1793-1866).
- **R8. Calculs par ligne (CalcDet).** *(l. 1633-1717)*
  - **Poses de l'article :** `TPOSEL` = somme des poses des colonnes **1 à 10** (l. 1640-1641 ; voir anomalie 1).
  - **Exemplaires de l'article sur la planche n :** `LAQTEC / TPOSEL × poses n`, arrondi (`EVAL(H)`). Ils sont cumulés par colonne dans `EEXn`.
  - **Poses par colonne :** `TOTPOSCOL(n)` = somme des poses des lignes.
  - **Caisses :** `NBUC = LAQTEC / EDEMBP`, **arrondi à l'unité supérieure**, si `EDEMBP > 0` et matière `≠ 999999`. Ces caisses sont cumulées dans `TOTUC`.
- **R9. Totaux (CalcTot).** *(l. 1721-1789)*
  - **Feuilles de la planche n :** `EEXn / poses en-tête n`, **tronqué** (voir anomalie 2).
  - **Total des exemplaires :** somme des 15 colonnes.
- **R10. Process (si `PPROCES = 'O'`).** *(l. 1220-1304)*
  - **Colonne avec poses mais sans process :** le programme cherche à proposer les process des lignes (zone `APROC`) dans la fenêtre DOSREPC4. Si un seul process est trouvé, il est pris d'office.
  - `APROC` est toujours à 0 (l. 2062, 2219), si bien que **la fenêtre s'ouvre toujours vide** (anomalie 6).
  - Le process est ensuite obligatoire et doit exister dans PRC100.
  - **À la validation :** pour chaque process retiré de l'en-tête, la fenêtre DOSREP05 s'affiche, puis le **texte du process pour le dossier (ABPRC) est supprimé** (l. 2387-2403).
- **R11. Validation (F9, ou F21 = valider et imprimer).** *(ECR01 l. 1497-1503 ; SPVAL l. 2385-2609)*
  - F9 et F21 ne sont pas des touches de commande (ind. 94 éteint, l. 966-970). Les **contrôles de l'Entrée** sont donc exécutés d'abord, et la moindre erreur bloque. La validation est refusée en consultation.
  1. Suppression des textes ABPRC des process retirés (R10).
  2. **En-tête ABREPE**, créé ou mis à jour : 15 × poses, codes, formes et process ; **exemplaires `LRNEXn`** et **feuilles `LRNFLn`** par colonne. Si `LRRESM = 0`, le **n° de réservation** est attribué par `GETNUM(soc : 'RV' : ' ' : 'D')` en mode définitif.
  3. **Suppression de toutes les lignes ABREPD du dossier** (SQL), puis réécriture d'une ligne par ligne d'écran (n° = `LALIG` de la 1re ligne AB0020 de l'article ; matière UC, emballage, 15 poses) (l. 2447-2451, 2526-2529).
  4. **Étude :** si l'étude a changé, l'ancienne est détachée (`ETDOSS = 0`, `ETDCLE = ' '`) et la nouvelle reçoit le dossier et sa clé (l. 2453-2480).
  5. **Réservation** (R12), puis **STOCK03**.
  6. Si les données venaient de TABREPE / TABREPD, celles-ci sont supprimées (R5).
  7. F21 : soumission de l'édition (§ *Édition*).
- **R12. Réservation de la matière d'emballage (AJ001 / AJ002).** *(l. 2438-2443, 2486-2578)* Cette règle confirme la fiche ReservationStocks (R4), avec les précisions ci-dessous.
  - **Quand :** à chaque validation F9 / F21 de DOSREP, et jamais ailleurs dans ce programme.
  - **Numéro :** **une seule réservation par dossier**, de n° `ABREPE.LRRESM`. Il est attribué à la 1re validation (compteur `RV`, mode `D`) puis réutilisé.
  - **En-tête AJ001** (seulement si `PIGNOR ≠ 'O'`) :
    - type de stock `DOS008.PSTYPS`, ou à défaut `STO005.PSTYPM` ; dépôt `PSDEPP` ; dossier et clé ;
    - `REEDIT = 'N'` ;
    - à la **création seulement**, la date de réservation est la date du jour (`*YEAR/*MONTH/*DAY`).
    - Les dates « probables » sont posées dans les zones `RDAAPR/RDMMPR/RDJJPR` (zones AJ002), et **pas dans `REAAPR`**.
  - **Lignes AJ002**, une par ligne d'écran :
    - Si la ligne n'est **ni entamée ni soldée** (`RDQSOR = 0`, `RDSOLD = ' '`), l'ancienne ligne de réservation `RDLIG = LALIG` est **supprimée** (SQL).
    - Puis, si la matière UC `≠ 999999`, une ligne est **écrite** (même condition) avec :
      - `RDLIG = LALIG` ;
      - **référence** = matière UC `LDMATU` (code C000F) ;
      - **quantité** `RDQRES = NBUC` (caisses arrondies au supérieur, R8) si `DOS008.PSAUTO = 'O'`, **sinon `NBUC + 5`** ;
      - **date probable** = date de livraison demandée du dossier (`CCDTLA/M/J`) ;
      - `RDUS` = zone `GUS` de l'écran (jamais alimentée).
    - Une ligne entamée ou soldée **n'est ni supprimée ni réécrite** : sa quantité n'est plus mise à jour.
  - **Position de stock AK00F** (clé société, type de stock, dépôt, référence) : si elle n'existe pas, elle est **créée** avec la période courante du type de stock (`AG00F.TSAA/TSMM`), toutes les quantités à 0 sauf `PRQRES = RDQRES` (l. 2547-2569).
  - **STOCK03** est appelé **une fois** à la fin, sur le type de stock et le dépôt, **sans référence** : toutes les positions du type sur le dépôt sont recalculées (l. 2572-2578).
  - **Aucune suppression globale.** Le `DELETE FROM AJ002 WHERE RDRES = …` est en commentaire (l. 2482-2485). Une ligne de réservation dont l'article a disparu de la répartition reste en place.
- **R13. Touches.**
  - F3 / F12 : sortie sans enregistrer.
  - F1 : aide (PRTAID).
  - F4 : recherche selon le curseur : matière (C000R1, interdit si ind. 10 ou 20), forme (FDD010R), process (PRC100R), étude (ETU010R).
  - F11 : ligne de détail.
  - F13 : étude.
  - F16 : stock de la matière UC de la ligne (AK00R, type `M`, type de stock et dépôt principal).
  - F17 / F18 / F19 : blocs de colonnes.
  - F9 / F21 : validation.

  *(ECR01 l. 964-1516 ; SPIMP l. 2643-2772 ; SPSTK l. 2613-2639)*

## Contrôles et validations

Les contrôles d'en-tête et de cohérence des poses portent **sur le bloc de 5 colonnes affiché** (l. 1167, 1430-1455). Les messages sont dans PRTMSG ; leurs textes ne figurent pas dans les sources lues.

| Zone | Contrôle | Ind. / message | Lignes |
|---|---|---|---|
| En-tête, colonne n | Poses ≤ 0 avec un code planche, ou poses > 0 sans code | 66-70 / GEN0013 | 1168-1177 |
| En-tête, forme | Obligatoire si poses > 0 et `TPOBLI = 'O'` | 53-57 / GEN0001 | 1179-1183 |
| En-tête, forme | Elle doit exister (FDD010) et ne pas être détruite (`FDDATD > 0`), sauf `999999` | 73-77 / DOS0069 | 1185-1194 |
| En-tête, forme | Si `TPGEST = '1'`, les poses de la colonne doivent être ≤ `FDPOSES` | 61-65 (41) / DOS0070 | 1196-1200 |
| En-tête, code planche | Si `TPOBLI = 'O'`, un même code planche ne peut pas avoir deux formes différentes | 56-60 (41) / DOS0072 | 1204-1219 |
| En-tête, process | Obligatoire si poses > 0 (`PPROCES = 'O'`) ; doit exister (PRC100) | 51-55 / GEN0001 ; 56-60 / DOS0074 (42) | 1287-1302 |
| Ligne, emballage par | Il doit être > 1 si la matière `≠ 999999` | 52 / GEN0001 | 1312-1322 |
| Ligne, matière UC | Obligatoire (> 1) sauf `999999`, et elle doit exister dans C000F | 50 / GEN0001 ; 51 / MAI0001 | 1327-1349 |
| Ligne, forme / BOX | Si `TPOBLI = 'O'`, `TPGEST = '1'` et `PUBOX = '1'`, la forme de chaque planche où l'article a des poses doit être liée (FDD020L1) au BOX de la fiche de composition de la ligne (AFC020L4) | 51-55 (41) / DOS0071 | 1395-1419 |
| Cohérence des poses | Sans étude, poses en-tête = somme des poses des lignes ; avec étude, poses en-tête ≥ somme | 61-65 / DOS0054 | 1428-1455 |
| Codes planche | Pas deux fois le même code sur les 15 colonnes | 71 / DOS0055 | 1456-1471 |
| DOSREP03 | Étude exportée (sans F7), inexistante, soldée, rattachée à un autre dossier, articles non concordants, article inexistant | 66, 61-65 / ETU0006, ETU0001 à ETU0005 | 1048-1099 |

## Tables

| Table | Accès | Usage |
|---|---|---|
| AA0007 | Lecture | Société (sortie si absente) |
| STO005, DOS005, DOS006, DOS008, AG00F | Lecture | Paramètres (R1) |
| AB001 | Lecture | Dossier : solde, catégorie, devis, date de livraison, clé |
| AA0009L1, AA0002 | Lecture | Type de produit → `TPOPT1` (`TPOBLI`, `TPGEST`) |
| D5000L1 | Lecture | Étude du devis (`DEETUD`) |
| AB0020 (SQL) | Lecture | Articles du dossier et quantités lancées |
| SPF010L2 | Lecture | `ASTK`, `AOPT6`, `AMATUC`, `AEMBP`, réf. imprimée |
| C000F | Lecture | Matière UC (libellé, existence) |
| FDD010, FDD020L1, AFC020L4 | Lecture | Forme de découpe, lien forme / BOX, BOX de la fiche de composition |
| PRC100 | Lecture | Process |
| ETU010EL1, ETU010D (SQL) | Lecture | Étude rattachée ; poses et articles de l'étude |
| **ABREPE** | **Écriture / mise à jour** | En-tête de répartition : poses, codes, formes, process, exemplaires, feuilles, n° de réservation `LRRESM` |
| **ABREPD** | **Suppression (SQL) + écriture** | Lignes de répartition (matière UC, emballage, 15 poses) |
| **ABPRC** | **Suppression** | Texte d'un process retiré de l'en-tête |
| **ETU010E** | **Mise à jour** | Rattachement de l'étude au dossier (`ETDOSS`, `ETDCLE`) |
| **AJ001** | **Écriture / mise à jour** | En-tête de la réservation de matière UC |
| **AJ002** | **Suppression (SQL) + écriture** ; lecture | Lignes de la réservation (une par article) |
| **AK00F** | **Écriture** | Position de stock créée si absente |
| **TABREPE, TABREPD** | Lecture + **suppression (SQL)** | Répartition importée (table de travail) |

Écritures indirectes :
- **AK00F** (`PRQRES`) par STOCK03 ;
- le compteur **`RV`** (AA0008) par GETNUM.

## Appels IBM i

| Programme / fonction | Rôle (à réécrire en natif) | Lignes |
|---|---|---|
| **GETNUM** (AXISRV) | Prochain n° du compteur `RV` en mode définitif (lecture avec verrou + mise à jour immédiate, sans transaction : un trou est possible). Cible : séquence de la base, ou compteur de la table de numérotation dans la transaction de validation. | 2440 |
| **STOCK03** | Recalcule `AK00F.PRQRES` = Σ (`RDQRES − RDQSOR`) positifs des lignes AJ002 non soldées par type de stock, dépôt, référence et indice. Ici, il est appelé sur **tout** le type et le dépôt. Cible : recalcul limité aux références touchées, dans la même transaction, ou réservé calculé par une vue (fiche STOCK03, notes 1-2). | 2578 |
| **PRTBCH00** | Routeur d'éditions : lance le job `DOSREP` (traitement immédiat `I`), puis DOSREPCLP (OVRPRTF de DOSREPPR : file, format, copies), puis DOSREPP. Cible : document PDF du Socle Documents (QuestPDF). | 2605 |
| **AK00R** | Consultation des positions de stock (2 052 l.) de la matière UC. Cible : lien vers l'écran de stock du prototype. | 2637 |
| C000R1 | Recherche des matières par fournisseur (F4 matière) | 2656 |
| FDD010R | Recherche des formes de découpe | 2680 |
| PRC100R | Recherche des process de fabrication | 2721 |
| ETU010R | Recherche d'étude (titre du source : « Recherche des normes ») | 2759 |
| PRTAID | Aide | 993 |

### Édition (DOSREPCLP → DOSREPP)

- **DOSREPCLP** reçoit `PAR1` à `PAR4` de PRTBCH00. Il substitue `DOSREPPR` (file, type d'unité, format de page, LPI / CPI, police, tiroir, surimpression, copies, suspension) puis appelle `DOSREPP PAR1` (l. 151-164).
- **DOSREPP** (société, dossier et clé dans `PAR1` 1-10) :
  - **Lecture :** ABREPE (sortie si absente), puis les lignes ABREPD jointes à AB0020. La quantité est la **somme des `LAQTEC` de l'article** sur le dossier (sous-requête). Le tri se fait par poses décroissantes, de la colonne 1 à la colonne 15 (l. 523-553).
  - **Une ligne par article :** article, désignation, réf. imprimée, matière UC et son libellé, emballage, quantité, caisses (`LAQTEC / LDEMBP` arrondi au supérieur), poses par colonne (l. 581-639, 647-692).
  - **Ligne « Vide »** si une étude est rattachée. **Totaux :** poses, feuilles (`LRNFLn`) et formes de l'en-tête (l. 694-741).
  - **Deux passages :** colonnes 1 à 8, puis 9 à 15 si un code planche 9 à 14 est renseigné (l. 509-521, 842-850).
  - **Bloc « Conditionnement »** (si `PIGNOR ≠ 'O'`) : total des caisses par couple emballage + matière (l. 606-626, 749-773).
  - **Bloc « Dorure »** si le dossier a un devis : lignes matière du devis (D60002, type `M`) dont la rubrique E300 porte un code `D`. Il affiche les m², la laize (`DDRES2 / 1000`) et le nombre de bobines, calculé comme ⌈ (m² / laize) / `GHAUT` ⌉ (l. 775-838).

## Anomalies relevées

1. **`TPOSEL` ne compte que les colonnes 1 à 10** (l. 1640-1641), alors que la règle de trois porte sur 15 colonnes. Si un article a des poses en colonnes 11 à 15, ses exemplaires par planche dépassent sa quantité ; si ses poses ne sont **que** sur 11 à 15, aucun exemplaire n'est calculé.
2. **Feuilles tronquées.** `EFLn = EEXn / poses` est tronqué (zone 8,0, l. 1739-1783) : le nombre de feuilles est sous-estimé dès que la division ne tombe pas juste.
3. **Caisses tronquées au chargement.** À l'ouverture, `NBUC = LAQTEC / EDEMBP` n'est pas arrondi (l. 2107-2110, 2247-2250), alors que `CalcDet` arrondit au supérieur (l. 1709-1713). Le total affiché à l'ouverture diffère donc de celui affiché après Entrée. La réservation, elle, utilise la valeur arrondie, puisque la validation repasse par CalcDet.
4. **Contrôles limités au bloc affiché.** Les contrôles d'en-tête et la cohérence des poses ne portent que sur les 5 colonnes visibles (l. 1167, 1430-1455). Un bloc jamais affiché, par exemple chargé depuis une étude, n'est pas contrôlé.
5. **Réservations orphelines.** Il n'y a pas de purge globale des lignes AJ002 (l. 2482-2485 en commentaire). Une ligne de réservation reste en place dans plusieurs cas : article retiré du dossier, changement de la 1re ligne AB0020 de l'article, ou ligne supprimée par DOS591 (qui ne supprime que ABREPD, hors PET).
6. **Proposition de process inopérante.** `APROC` n'est jamais alimentée (l. 2062, 2219) : la fenêtre « Process possibles » s'affiche toujours vide et le choix automatique (l. 1257-1258) n'arrive jamais.
7. **Sur-réservation forfaitaire** de **+ 5 caisses par ligne** si `PSAUTO ≠ 'O'` (l. 2535-2539).
8. **Zones de réservation mal alimentées :**
   - la date probable de l'en-tête `REAAPR` n'est pas posée (l. 2504-2506 alimentent les zones AJ002) ;
   - `RDUS` (unité de stock) reçoit `GUS`, jamais alimentée (l. 2543) ;
   - `RDDLIG` et `RDIND` ne sont pas posés ;
   - `PRIND` n'est pas posé à la création de la position AK00F (l. 2549-2568).
9. **Traitements inutiles avec `PIGNOR = 'O'`.** GETNUM consomme un n° `RV` et STOCK03 tourne alors qu'aucune réservation n'est créée (l. 2439-2441, 2572-2578).
10. **STOCK03 appelé sans référence.** Il recalcule toutes les positions du type de stock sur le dépôt à chaque validation (l. 2576).
11. **Réécriture non transactionnelle.** ABREPD est entièrement supprimée puis réécrite, et AJ002 ligne par ligne, sans contrôle de validation (l. 2447-2571). Un arrêt au milieu laisse la répartition incomplète.
12. **Répartition attachée à la 1re ligne AB0020 de l'article.** ABREPD et AJ002 utilisent son `LALIG`. Si DOS591 supprime cette ligne, la répartition de l'article est perdue (DOS591 supprime ABREPD par n° de ligne) alors que d'autres lignes du même article subsistent.
13. **Indicateur 52 partagé.** Il sert à la fois à « forme obligatoire » de la colonne 1 (l. 1180, avec 40) et au contrôle de l'emballage (l. 1314). Le message est le même, mais le curseur se place sur les deux zones.
14. **Écarts entre l'écran et l'édition :**
    - DOSREPP compte des caisses même pour la matière `999999` (test en commentaire, l. 605-606), contrairement à DOSREP (l. 1709) ;
    - DOSREPP ne teste que les codes planche 9 à 14 pour imprimer la 2e page (l. 512-521).
15. **Code mort :** format `PRTCONFI`, sous-routine `Spctl` vide (l. 1520-1523), tables `tart`/`tqte` limitées à 100 articles sans contrôle, contrôle `TPOSEL = 0` en commentaire (l. 1389-1393).

## Questions

1. **Qui alimente TABREPE / TABREPD** (répartition importée, `LALIGXL` = n° de ligne de feuille Excel) ? Aucun programme RPG cartographié ne les écrit, et elles sont vides en test. L'import est-il à reprendre ?
2. **Réservation d'emballage :** faut-il garder les + 5 caisses quand `PSAUTO ≠ 'O'`, le n° de réservation unique par dossier (`LRRESM`, compteur `RV`) et le gel des lignes entamées ? Faut-il purger les lignes orphelines (anomalie 5) ?
3. **Calculs :**
   - les feuilles doivent-elles être arrondies au supérieur, et `TPOSEL` porter sur les 15 colonnes (anomalies 1-2) ?
   - DEV100 ou DOS520 ont-ils une règle de référence pour le nombre de feuilles par planche ?
4. Qui appelle DOSREP en **mode consultation** (`TOPV = 'O'`) ? Le chapitre DOS510 passe `TOPV = 'N'`.
5. D'où devait venir le **process proposé** (`APROC`) : process de l'article, de l'étude ?
6. Que signifie la matière **`999999`** (pas d'emballage à réserver) ? Est-ce une convention partagée avec d'autres programmes (DOSREPP, DOS520) ?
7. Les blocs **« Dorure »** (devis D60002 / E300) et **« Conditionnement »** de l'édition sont-ils encore utilisés, et pour quelles sociétés (types d'édition `DNOR`, `DKE2`, `ETUI`) ?
8. Quels sont les textes PRTMSG de DOS0054, DOS0055, DOS0069 à DOS0074, ETU0001 à ETU0006, MAI0001 et GEN0013 ?
9. **Réutilisation :**
   - le lien avec l'étude d'imposition (ETU010, projet WinDev EtudeImposition) est-il dans le périmètre du prototype ?
   - la répartition reste-t-elle saisie par chapitre, ou est-elle produite par le calcul d'imposition (DOS520 alimente déjà ABREPE / ABREPD dans le cas « un élément, un article ») ?
