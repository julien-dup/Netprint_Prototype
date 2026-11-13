# DOSDIR — Gamme opératoire « Direct Planning » d'un dossier (version 5250)

> *Source :* `X:\NP11SRC\temp\DOSDIR.rpgle` (2 059 l.), DSPF `DOSDIRFM.dds` — *Type :* RPGLE (pas de SQL), `BNDDIR('PLASRV')`.
> *En-tête :* « Mise à jour des gammes opératoires » (Yves Buret, décembre 2005 ; ajouts KMN, YBU). *Cartographie :* « Gammes opératoires (direct planning) », 416 jours d'usage, dernier usage 2026-10-23.
> *Date d'analyse :* 2026-11-13. *Appelé par :* DOS510 (chapitre `DOSDIR` de `DOS005`, contrôle de droit `PRTAUTO`, voir [DOS510](DOS510.md) R5).
> Les numéros de ligne renvoient au source RPG.

## 1. Synopsis

DOSDIR saisit, pour un dossier de fabrication, la **gamme opératoire envoyée à Direct Planning** : une ligne par opération
(n° d'ordre, branche, séquence, suffixe, poste de charge, date planifiée, temps fixe, date de fin au plus tard, temps après,
chevauchement, 3 codes outils, 2 champs libres). L'en-tête porte l'urgence et la disponibilité papier / matière / outil.

La gamme est :
- **relue** si le dossier a déjà un en-tête `AB0017` ;
- sinon **pré-remplie depuis une réservation de planning** `DIR020E/DIR020P` du devis du dossier, à défaut **depuis le devis** (`D60002`).

Validation : réécriture de `ABDIRP` et `AB0017`, historique `DOS040` et `DIR100` (marqueurs), appel de `DIR010` (marqueurs
des commandes fournisseurs). F18 : en plus, recalcul des dates (`DIRCAL`) et **export CSV vers Direct Planning** (`DIR100`).

C'est la **même fonction que le projet WinDev [GammeDP2](GammeDP2.md)**, mais branchée sur l'**ancienne chaîne** IBM i
(`DIRCAL` + `DIR100`, « DP version 1 »), alors que GammeDP2 appelle `DIRCALNAV` → `DIRCALV2` + `DIR100V2` (§ 9).

## 2. Paramètres et initialisation

- `PAR1` (256 c.) : société `PSOC` (1-4), job, `APPEL` (211), initiales `PINAT` (219-221, recalculées par `PRTRTVUS` + `AI00F`). *(l. 135-142, 524-526)*
- `PAR2` (256 c.) : `TSOC`, `TDOSS` (5-9), `TDCLE` (10), `TOPV` (13), puis zones remplies par DOSDIR pour `DIRCAL`/`DIR100` : `TDOSRES` (14), `TNUMRES` (15-20), `TVEROU` (21). *(l. 144-155)*
- Dossier lu dans `AB001` sans verrou ; **absent ou soldé (`CCTAGS ≠ ' '`) → fin immédiate sans message**. *(l. 537-539)*
- **Mode consultation** (`*IN25`) si `APPEL = 'O'` et `TOPV = 'O'` : toutes les zones protégées, touches F4/F6/F9/F17/F18/F19 inactives. *(l. 547-548 ; DDS l. 201-210)*
- `DIR001` lu (`DPTPAD` = temps après par défaut). *(l. 1911-1912)*
- Aucun verrou posé (`PRTLCK` non utilisé).

## 3. Écrans

| Format | Rôle |
|---|---|
| `DOSDIRC1` / `DOSDIR01` | En-tête : société, dossier + clé, modèle, date de livraison demandée / prévue / réelle, **Urgence** (`' ' I U R S P`), libellé « Retard » en rouge, total des temps fixes `CTLFIX`, **Papier / Matière / Outil dispo** (O/N). Sous-fichier de 80 lignes, 8 par page : `Or` n° d'ordre, `Br` branche (1 c.), `Seq`, `Sf` suffixe, `Plan.` date planifiée, `Sect`, `Fixe` temps, `Fin` date de fin au plus tard, temps `après`, `Chev`, `Ordo` (couleur : `R` rouge = ligne protégée, `B` = temps écoulé > 0, `N` normal), codes outils 1-3, `Ch 1`, `Ch 2`. |
| `DOSDIR31` | Pied : F4, F6, F9, F17, F3, F12, F18, F19. |
| `DOSDIRW1` | « Ce dossier a déjà été traité. Voulez-vous l'importer de nouveau ? (O/N) » (F18). |
| `DOSDIRW2` | « Voulez-vous vraiment effectuer ce rechargement ? (O/N) » (F17, F19). |

Touches *(ECR01 l. 590-751)* :

| Touche | Action |
|---|---|
| F3 / F12 | Sortie sans enregistrer. |
| F4 | Invite : poste de charge → `C800R` ; codes outils → `AA0008R` tables `O1` / `O2` / `O3`. *(SPIMP l. 1918-1980)* |
| F5 | Remet les couleurs des lignes (pas de rechargement). *(l. 623-645)* |
| F6 | Ajoute une ligne vide (séquence = rang × 10, temps après = `DPTPAD`). *(SPBLAN l. 1149-1166)* |
| F9 | Contrôle puis enregistrement, **sans** recalcul ni export. **Interdit si la gamme vient d'être chargée depuis une réservation** (`*IN16`). *(l. 656-664)* |
| F17 | Après confirmation W2 : vide l'écran et recharge depuis le devis (SPCRE). *(l. 666-677)* |
| F18 | Contrôle, question W1 si déjà exportée, enregistrement, `DIRCAL`, puis `DIR100` sauf réponse `N`. *(l. 679-701)* |
| F19 | Après confirmation W2 : recharge depuis la réservation du devis (SpResa). *(l. 703-712)* |
| F20 | Déverrouille les zones après un chargement depuis réservation (`*IN16` à off) ; visible seulement dans ce cas. *(l. 714-725 ; DDS l. 210)* |
| Entrée | Contrôle (SPCTL) et repositionnement. *(l. 729-743)* |

## 4. Règles de gestion

### 4.1 Choix du chargement *(l. 551-563)*
- **R1.** En-tête `AB0017` présent → lecture de la gamme `ABDIRP` (SPMOD).
- **R2.** En-tête absent → recherche d'une réservation `DIR020E` par **devis + version + hypothèse** (`DIR20EL1`, clé `CCDEV/CCVERS/CCHYP`) ; si elle a des lignes `DIR020P` → chargement de la réservation ; sinon chargement depuis le devis. *(SpResa l. 1030-1145 ; clé l. 471-475)*
  Écart avec GammeDP2 : GammeDP2 ignore l'hypothèse (filtre en commentaire).

### 4.2 Lecture de la gamme existante (SPMOD, l. 932-1026)
- **R3.** Chaque ligne `ABDIRP` devient une ligne d'écran. **Temps fixe affiché = `CTPSF + CTPSP`** (calage + roulage additionnés : il n'y a qu'une colonne de temps). *(l. 961-966)*
- **R4.** Urgence et dispos papier / matière / outil reprises de `AB0017` (`CURG`, `CDPAPD`, `CDMATD`, `CDOUTD`).
- **R5.** « Retard » si la date de livraison demandée `CCDTL*` est antérieure à aujourd'hui. *(l. 1020-1023)*

### 4.3 Pré-remplissage depuis le devis (SPCRE, l. 755-928)
- **R6.** Lignes de coût `D60002L2` du devis (`RCOUT = 'C'`, `CCDEV/CCVERS/CCHYP`) avec `DDTYPL = 'O'` et `DDRSQT ≠ 0`. *(l. 781-789)*
- **R7.** Section = 3 premiers caractères de `DDREF` → `C800F` ; si la section a une **section de regroupement** `RSECTR`, c'est elle qui est retenue. *(l. 791-798)*
- **R8.** Opération = caractères 4-6 de `DDREF` → `D100F` ; si l'opération a une **opération planning** `SOOPEP`, la ligne est regroupée sous cette opération ; si l'opération planning gère les éléments (`SOGGEL = 'O'`) : branche = code `DDSENS` de l'élément du devis (`D60001L1`) pour un élément < 32, **`9` pour l'élément 32** (façonnage). *(l. 800-824)*
- **R9.** Regroupement par clé branche + section + opération planning (160 au plus) ; temps = **somme des `DDRSQT`** (fixes et proportionnels confondus ; la distinction est en commentaire), multipliés par `RCOEFP` de la section s'il est > 0. *(l. 826-847)*
- **R10.** Séquence = `SOSEQF` de l'opération planning, à défaut `DDSEQ` ; si la séquence est déjà prise, séquence précédente + 1 ; sans séquence, rang × 10. *(l. 849-864, 893-897)*
- **R11.** Seules les lignes dont le temps est > 0 sont affichées ; tri ordre / branche / séquence / suffixe (SPTRI) ; temps après = `DPTPAD`. *(l. 877-912)*
- **R12.** Un coefficient `(CCQTEC + CCQTOL) / DEQTED` est calculé mais **plus utilisé** (application en commentaire). *(l. 775-779, 881-885)*

### 4.4 Pré-remplissage depuis une réservation (SpResa, l. 1030-1145)
- **R13.** Copie des lignes `DIR020P` (mêmes zones que `ABDIRP`) ; urgence = `RPURG` ; date prévue = `RPDLP*` ; la gamme courante est vidée à la première ligne trouvée. *(l. 1053-1115)*
- **R14.** Après ce chargement, les zones sont **protégées** (`*IN16`) et F9 est refusé : seul F18 (enregistrer + exporter) est possible, ou F20 pour déverrouiller. *(l. 1068-1072, 658)*
- **R15.** Le n° de réservation `RPRES` est mémorisé (`ERESA`) : il sera écrit dans `AB0017.CDLRES` et la réservation sera **soldée** (`DIR020E.RPSOLD = 'O'`) à l'enregistrement, **par F9 comme par F18**. *(l. 1141, 1552-1556, 1673-1675)*

### 4.5 Contrôles (SPCTL, l. 1241-1538)
Avant contrôle, tri du sous-fichier. Une ligne à séquence 0 et section vide ou `000` est vidée et ignorée. Pour chaque autre ligne,
la première erreur bloque (message de `PRTMSG`) :

| # | Contrôle | Ind. / message | Lignes |
|---|---|---|---|
| C1 | Branche : blanc, `9` ou lettre de `A` à `O` ; **un chiffre 1-8 est refusé** | 60 `GEN0046` | 1299-1308 |
| C2 | Section saisie → séquence obligatoire | 62 `GEN0001` | 1310-1317 |
| C3 | Séquence saisie → section obligatoire (≠ `000`) | 66 `GEN0001` | 1319-1326 |
| C4 | Clé ordre + séquence + branche + suffixe unique | 61 `GEN0065` | 1328-1347 |
| C5 | Section existante dans `C800F` | 68 `SEC0001` | 1349-1354 |
| C6 | Section = sa propre section de regroupement (`RSECTR = RSECT`) | 67 `SEC0014` | 1357-1361 |
| C7 | Machine réelle (`RREEL = 'O'`) | 78 `SEC0013` | 1363-1367 |
| C8 | Date planifiée valide (`PRTDAT`) | 65 `DAT0001` | 1371-1380 |
| C9 | Temps fixe obligatoire | 69 `GEN0029` | 1395-1400 |
| C10 | Date de fin au plus tard valide | 76 `DAT0001` | 1403-1412 |
| C11 | Date de fin au plus tard > date du dossier `CCDATA/M/J` | 77 `DAT0032` | 1422-1426 |
| C12 | Date de fin au plus tard > date planifiée de la ligne | 79 `DAT0033` | 1428-1432 |
| C13 | Date de fin au plus tard > plus haute date planifiée des lignes précédentes | 83 `DAT0034` | 1435-1439 |
| C14 | Temps après et chevauchement incompatibles | 63 `PLA0008` | 1444-1449 |
| C15 | Codes outils 1, 2, 3 existants dans les tables `O1`, `O2`, `O3` (`AA0008L1`) | 70-72 `PLA0009-11` | 1452-1478 |

Le siècle des dates saisies sur 6 chiffres est déduit : année < 50 → 20xx, sinon 19xx. *(l. 1385-1389)*

### 4.6 Enregistrement (SPVAL, l. 1542-1898)
- **R16.** Si l'en-tête existait : **suppression de toute la gamme `ABDIRP`** du dossier, puis écriture d'une ligne par ligne d'écran à séquence ≠ 0. *(l. 1547-1550, 1558-1644)*
  Zones écrites : `CNSEQ`, `CDNOL`, `CSECT`, `CBRANC`, `CDSUFS`, `CTPSA`, **`CTPSF` = temps fixe** (`CTPSP` non alimenté), `CCHEP`, `CCHAM1/2`, `CDATP` (date planifiée, `99999999` si saisie `999999`), `CDATDC` (date de début calculée = date planifiée), `CDTFA`, `CCOD1-3` (outils) ; `CDATC`, `CHEUC`, `CDATR`, `CHEUR` remis à 0.
- **R17.** `AB0017` créé ou mis à jour : `CURG`, `CDPAPD`, `CDMATD`, `CDOUTD`, `CDLRES` (si réservation), `CDLCAL` (date de livraison calculée, cf. anomalie A5), `CDATF/CDATD/CHEUF` à 0. *(l. 1646-1679)*
- **R18.** Historique `DOS040` type **`GO`** (initiales, heure) **seulement si la date du dossier est antérieure à aujourd'hui**. *(l. 1683-1692)*
- **R19. Marqueurs Direct Planning** (`DIR100`, une ligne par marqueur, date / heure du jour) *(l. 1695-1896)* :
  - `SUP` (papier) : dispo `O` → statut `1`. Dispo `N` → recherche de la commande papier du dossier : par le lien `DOSAN2.DACDEP` → `A1001`, à défaut première commande `A1001L5` du dossier dont le type de stock `AG00F.TSPOUM = 'P'` ; si trouvée → **appel `DIR010`** (§ 7) ; sinon ligne `SUP` statut `2`.
  - `MAT` (matière) : idem avec `DOSAN3.DACDEM`, type `M`.
  - `OUT` (outil) : idem avec `DOSAN6.DACDEO` → commande de sous-traitance `CSTRE`, à défaut première `CSTREL3` du dossier avec `CEOUTI = 'O'`.
  - `ETA` (état / urgence) : `U`→`1`, `R`→`2`, `I`→`3`, `S`→`4`, `P`→`5`, blanc→`0`.

### 4.7 Validation et export (F18, l. 679-701)
- **R20.** Si `AB0017.CTAG = '*'` (gamme déjà exportée) : fenêtre W1 ; réponse `N` → pas d'export.
- **R21.** `PAR2` complété : `TDOSRES = 'D'`, `TNUMRES` = n° de réservation, `TVEROU = '1'` si la gamme vient d'une réservation. Puis SPVAL, **`CALL DIRCAL`** (`PAR1`, `PAR2`), puis **`CALL DIR100`** sauf `OUINON = 'N'`. Les erreurs d'appel sont ignorées (indicateur 80 non testé).

## 5. Tables

| Accès | Tables |
|---|---|
| **Écrites** | `ABDIRP` (DELETE + WRITE), `AB0017` (WRITE / UPDATE), `DIR020E` (`RPSOLD = 'O'`), `DOS040` (type `GO`), `DIR100` (marqueurs `SUP`, `MAT`, `OUT`, `ETA`) |
| Lues | `AA0007`, `AA0008L1` (tables `O1/O2/O3`), `AB001`, `DOSAN2`, `DOSAN3`, `DOSAN6` (liens dossier → commande papier / matière / outil), `A1001`, `A1001L5`, `CSTRE`, `CSTREL3`, `AG00F`, `C800F`, `D000F`, `D100F`, `D5000L1`, `D60001L1`, `D60002L2`, `DIR001`, `DIR20EL1`, `DIR020P`, `AI00F` |
| Déclarées non utilisées | `PLA010` (capacités machines) |

## 6. Échanges avec Direct Planning (par les programmes appelés)

DOSDIR n'écrit aucun fichier lui-même. Sur F18 :
- **`DIRCAL`** (RPGLE, « dl jan 2010 », carto : « Direct Planning : calcul dates gammes », 374 jours d'usage) : recalcule les dates de la gamme à partir du calendrier `D200F` / `D300F` et des capacités `PLA010` ; met à jour `ABDIRP` (`ABDIRPL1`) ou `DIR020P` (`DIR20PL1`) et écrit les liens `ABDIRL` / `DIR020L`. Calcul non rétro-documenté.
- **`DIR100`** (RPGLE, Yves Buret janvier 2010, carto : « Exportation dans Direct planning », 60 jours d'usage) : écrit dans l'IFS le fichier **`import_<dossier><clé>.csv`** (supprimé puis recréé, **sans horodatage**) dans le répertoire **`DIR001.DPCHEM`**, remplacé par `AA0009.TCHEMX` de la catégorie du dossier s'il est renseigné *(DIR100 l. 351-373)*. Format : texte séparé par `;` ; une première ligne recopiée du fichier `DIRIMP`, des lignes d'en-tête `ENT1` à `ENT5`, des lignes `CM` (champs personnalisés : client, initiales, représentant, catégorie, sous-catégorie, dossier, référence client, statut, format, devis…), puis des lignes **`TASK`** par opération *(DIR100 l. 397-844)*. Met à jour `AB0017` : `CTAG = '*'` et date de premier export `CD1EXP` si nulle *(DIR100 l. 1049-1053)*. Le détail des colonnes reste à rétro-documenter.
- **`DIR010`** (RPGLE, carto : « Màj des marqueurs (support et DP version 1) ») : reçoit `PAR12` = société, n° de commande fournisseur, `A`, type `P`/`M`/`O`, dossier + clé, date et semaine de livraison de la commande ; met à jour les marqueurs. Non rétro-documenté.

## 7. Appels IBM i (à réécrire en natif)

| Programme | Rôle dans DOSDIR |
|---|---|
| `PRTRTVUS` | Profil et écran de l'utilisateur → initiales (`AI00F.ACINI`). |
| `PRTDAT` (CLP) | Contrôle / comparaison de deux dates. Codes retour : 0 égales, 1 date 1 incorrecte, 2 date 2 incorrecte, 3 date 1 > date 2, 4-7 par rapport à aujourd'hui, 8 égales. Utilisé pour valider les dates et pour « Retard » (code 3). |
| `C800R` | Recherche des sections (postes de charge). |
| `AA0008R` | Recherche dans la table `AA0008` (codes outils `O1/O2/O3`). |
| `DIRCAL` | Recalcul des dates de la gamme (§ 6). |
| `DIR100` | Export CSV Direct Planning V1 (§ 6). |
| `DIR010` | Mise à jour des marqueurs selon les commandes fournisseurs (§ 6). |

## 8. Anomalies et constats

- **A1. Zones non alimentées à l'écriture `ABDIRP`** : `CTPSP` (roulage), `CQTE`, `CELMT01-10`, `COBS`, `CSURAPP`, `CQTESOLD`, `CTPSE`, `CVERRO`, `CPLAN` ne sont pas affectés dans SPVAL ; ils gardent la valeur du tampon d'enregistrement (dernière ligne lue ou supprimée). Comme la lecture additionne `CTPSF + CTPSP` dans le temps fixe, une ligne relue puis réenregistrée peut voir son temps compté deux fois si `CTPSP` reste renseigné. **Constat de lecture du code, à confirmer par un essai.**
- **A2. Incompatibilité avec GammeDP2** : enregistrer dans DOSDIR une gamme saisie dans GammeDP2 écrase les zones propres à DP2 (éléments techniques, alerte, sur appel, quantité) par les valeurs du tampon (A1). La branche est saisie sur **1 caractère** alors que `ABDIRP.CBRANC` en fait 2.
- **A3. Branche des lignes issues du devis** : la clé de regroupement est `branche (2 c.) + section (3) + opération (3)`, mais la branche est relue en position 1 et la section en positions 2 à 4 (l. 827, 878-879) : avec une branche sur 2 caractères (`DDSENS`, ou `9` cadré à droite), la section affichée semble décalée d'un caractère. **À confirmer par un essai.**
- **A4.** La branche issue du devis vaut `DDSENS` (souvent un chiffre) ou `9`, alors que le contrôle C1 refuse les chiffres 1-8.
- **A5.** `DATFIN` n'est jamais calculé dans DOSDIR : la date de livraison calculée écrite dans `AB0017.CDLCAL` et le message « Retard » reposent sur une valeur à 0 (l. 1509, 1652-1666). DIRCAL recalcule ensuite les dates (sur F18 seulement).
- **A6.** `OUINON` n'est pas réinitialisé avant F18 : s'il vaut `N` depuis un F17/F19 abandonné, un premier export n'a pas lieu (l. 668, 695).
- **A7.** Réservation soldée même sur F9 (sans export) après F20.
- **A8.** Aucune transaction : suppression puis réécriture ligne à ligne ; pas de verrou dossier.
- **A9.** Dossier soldé ou introuvable : sortie sans message.
- **A10.** Coefficient quantité calculé puis ignoré (R12).

## 9. DOSDIR et GammeDP2 : lequel sert aujourd'hui ?

| | DOSDIR (5250) | GammeDP2 (WinDev) |
|---|---|---|
| Lancement | chapitre de DOS510 (`DOS005`) | exécutable lancé avec société / dossier / clé ; lanceur non identifié |
| Recalcul | `DIRCAL` (2010) | `DIRCALNAV` → `DIRCALV2` (« Direct Planning V2 ») |
| Export | `DIR100` → `import_<dossier><clé>.csv` dans `DIR001.DPCHEM` | `DIR100V2` → `import_<dossier><clé>_<date>_<heure>.csv` dans `DIR001.DP2CHE` |
| Zones | temps fixe unique, 3 outils, 2 champs | calage / roulage, quantité, 10 éléments techniques, alerte, sur appel |

Ce que le code montre : DOS510 affiche « DP2 » à l'écran quand `DIR001.DP2CHE` est renseigné *(DOS510 l. 899-904)*,
mais **n'oriente pas** vers GammeDP2 : l'option DOSDIR appelle toujours la chaîne V1. Les deux chaînes ont un usage
récent (DOSDIR 416 j, DIRCAL 374 j, DIR100 60 j ; DIRCALNAV 645 j, DIR100V2 86 j, dernier usage 2026-10 pour toutes).
Le code ne permet donc pas de dire laquelle sert : vraisemblablement **selon la société** (V1 si seul `DPCHEM` est
renseigné, DP2 si `DP2CHE` l'est), **à confirmer en lisant `DIR001` par société et `DOS005.PDONnn`**.

## 10. Questions

1. `DIR001` : quelles sociétés ont `DPCHEM` et/ou `DP2CHE` renseignés ? `DOS005` : quelles sociétés proposent le chapitre DOSDIR ?
2. Le SaaS reprend-il une seule gamme (modèle GammeDP2, plus riche) et abandonne-t-il le format V1 (`DIR100`, fichier sans horodatage) ?
3. Les anomalies A1 / A3 sont-elles observées en production (temps doublés, sections décalées) ?
4. `DIRCAL`, `DIR100`, `DIR010` : à rétro-documenter (calcul des dates, colonnes du CSV, marqueurs) avant toute réécriture native.
5. Messages `PRTMSG` (`GEN0046`, `DAT0032`…) : texte exact à récupérer pour les reprendre.
