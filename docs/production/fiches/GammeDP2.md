# GammeDP2 — Saisie de la gamme opératoire « Direct Planning » d'un dossier de fabrication

> *Source :* projet WinDev en mode texte `D:\Mes Projets\GammeDP2` (version 31 du format ; 6 fenêtres ; code WLangage extrait des blocs `code :`, environ 1 700 lignes utiles, dont l'essentiel dans `FEN_GammeDP2.wdw`).
> *Type :* exécutable WinDev `GammeDP2.exe` (icône `planning.ico`), lancé avec trois paramètres de ligne de commande : société, n° de dossier, clé du dossier (`FEN_GammeDP2.wdw` l. 3675-3677).
> *Lanceur :* **non identifié**. Aucun projet WinDev de `D:\Mes Projets` ni source RPG de `D:\dvp\sources AS400\NP11` ne cite `GammeDP2` (recherche du 2026-11-13). Le lanceur est probablement MenuNetprint ou une option PC du 5250.
> *Composants :* Connexion, RechercheDossiers (`FEN_RecDossiers`), RecherchePostesDeCharge (`FEN_Recpostedecharge`), RechercheAA00081 (`FEN_RecAA00081`).
> *Date d'analyse :* 2026-11-13. Les numéros de ligne renvoient au fichier `.wdw` cité.
> *Module SaaS :* Production (ordres / dossiers de fabrication).

## 1. Synopsis

GammeDP2 saisit la **gamme opératoire** d'un dossier de fabrication, c'est-à-dire la suite des opérations par poste de charge, dans le format attendu par le logiciel d'ordonnancement **Direct Planning** (DP). Pour chaque ligne de gamme, l'écran porte :
- un n° d'ordre, une branche, une séquence et un suffixe ;
- le poste de charge ;
- des temps (calage, roulage, après, chevauchement) et une quantité ;
- deux champs numériques libres ;
- jusqu'à 10 « éléments techniques » paramétrés ;
- une alerte (observation).

L'en-tête porte le statut d'urgence, la disponibilité du papier et jusqu'à 10 « marqueurs » de disponibilité (matière, outil…).

La gamme peut être :
- **reprise** telle qu'enregistrée (ABDIRP) ;
- **pré-remplie depuis le devis** (D60002, lignes de coût) ;
- **pré-remplie depuis une réservation de planning** (DIR020E / DIR020P, faite au stade devis par le projet ReservationsPlanning) ;
- **copiée depuis un autre dossier**.

À la validation, la gamme est réécrite dans ABDIRP, l'en-tête dans AB0017, puis le programme IBM i **DIRCALNAV** recalcule les dates et, sur demande, **exporte la gamme vers Direct Planning**.

GammeDP2 ne touche **pas au stock** : la « réservation » dont il parle est une réservation de capacité machine (Direct Planning), pas une réservation de papier ou de matière (voir `ReservationStocks.md`).

## 2. Configuration

| Source | Lu dans | Effet |
|---|---|---|
| AA0007 `SRS`, `SOP22` | InitVarGlobales l. 4081-4097 | Titre de la fenêtre « Gamme direct planning (Société n nom) » ; `SOP22 = 'O'` autorise le bouton Fiche produit |
| `GammeDP2.ini` [GENERAL] `AffProduit` | l. 4090, FEN_ValeursParDefaut | Affiche le bouton Fiche produit (si SOP22 = 'O') |
| `GammeDP2.ini` [GENERAL] `SUP` et une clé par code marqueur | l. 3836-3847 | Valeurs par défaut de « Papier » et des marqueurs, **seulement** si le dossier n'a pas encore d'en-tête AB0017 |
| DIR001 `DPMA1..10` / `DPLM1..10` | l. 3701-3727 | Codes et libellés des 10 marqueurs DP de la société |
| DIR005 `MPTYPM` (par marqueur `MPMARQ`) | l. 3708-3716 | Seuls les marqueurs de type `S` ou `M` sont affichés en liste (Disponible `O` / A commander `N` / Sans objet `S`) |
| DIR001 `DPETL1..10`, `DPETS1..10`, `DPETCT1..10` | l. 3745-3771 | Éléments techniques : libellé de colonne ; `DPETS = 'O'` → saisi par l'utilisateur, sinon calculé (colonne bleu clair) ; code de table AA00081 pour la recherche et le contrôle |
| DIR001 `DPGESAPP` | l. 3772-3776 | `'O'` → colonne « Sur appel » visible |
| DIR001 `DPIN3` | InitDevis l. 4958-4964 | `'CH3'` → le champ 2 reçoit la quantité commandée de l'élément |
| AA00081 table `CU` | l. 3689-3699 | Liste des statuts d'urgence |
| DIR004 (par poste `PESECT`) | Controle l. 4192-4198, BTN_EltsTech l. 2768 | `PEEL01..10 = 'O'` élément obligatoire ; `PECHAMP1/2`, `PEQTE`, `PETPS` = champ 1, champ 2, quantité, temps obligatoires |

## 3. Parcours des fenêtres

```mermaid
flowchart TD
    A[GammeDP2.exe société dossier clé] --> B[FEN_GammeDP2]
    B -->|Reprise gamme| C[FEN_RepriseGamme : choix d'un autre dossier]
    B -->|Charger d'après réservation| D[FEN_ResaPlanning : choix d'une réservation DP du client]
    B -->|Charger d'après devis| E[InitDevis]
    B -->|Éléments techniques| F[FEN_ElementsTechniques : valeurs par dossier ABDIRET]
    B -->|Global puis Suivant| G[FEN_ModifGlobale : modification en masse des lignes cochées]
    B -->|Menu Valeurs par défaut| H[FEN_ValeursParDefaut : GammeDP2.ini]
    B -->|Fiche produit| I[Produits.exe I modèle]
    B -->|Valider| J[ABDIRP + AB0017 puis DIRCALNAV sans export]
    B -->|Valider et exporter| K[Controle puis ABDIRP + AB0017 puis DIRCALNAV avec export]
```

## 4. Détail par fenêtre

### FEN_GammeDP2 (fenêtre principale)

**En-tête** (lecture seule sauf statut, papier et marqueurs) : dossier + clé, désignation `CCDES1`, modèle `CCMODL + CCMODC`, date de livraison demandée `CCDTLA/M/J`, devis `CCDEV/CCVERS/CCHYP`, client `RGEN RCLI` + mot directeur `CMODIR`, quantité commandée `CCQTEC`. Image « Déjà exportée » si `AB0017.CTAG = '*'` (l. 3735-3743).

**Table `TABLE_DirectPlanning`**, une ligne par opération, dans l'ordre des colonnes :

| Colonne | Zone ABDIRP | Remarque |
|---|---|---|
| COL_Choix | — | Case à cocher, visible en mode « Global » |
| COL_SurAppel | CSURAPP (`O`/`N`) | Coché et suffixe 0 → suffixe forcé à 99 (l. 356-365) |
| COL_NOrdre | CDNOL | N° d'ordre |
| COL_Branche | CBRANC | Branche (élément de papier ; `9` = façonnage, voir InitDevis) |
| COL_Sequence | CNSEQ | Séquence ; une ligne à séquence 0 n'est pas enregistrée |
| COL_Suffixe | CDSUFS | |
| COL_Tot | CDATP | Date au plus tôt (calendrier sur clic) |
| COL_DateFin | CDTFA | Date de fin (calendrier sur clic) |
| COL_PosteCharge (+ bouton recherche) | CSECT | Section réelle C800F ; libellé `RSLB6` affiché en COL_LibSection |
| COL_Operation | — | Affichée, jamais enregistrée |
| COL_TpsCalage | CTPSF | |
| COL_TpsRoulage | CTPSP | |
| COL_Quantite | CQTE | |
| COL_TpsApres | CTPSA | |
| COL_Chevauchement | CCHEP | |
| COL_Champ1 / COL_Champ2 | CCHAM1 / CCHAM2 | |
| COL_Elt1..10 (+ bouton recherche AA00081) | CELMT01..10 | Éléments techniques |
| COL_Observation | COBS | « Alerte » |
| colonnes cachées | CTPSE, CDATR, CHEUR, CPLAN, CVERRO, CQTESOLD | Valeurs relues et réécrites telles quelles (temps écoulé, fin réelle, planifié, verrouillé, quantité soldée) |

**Boutons**

| Bouton | Action | Réf. |
|---|---|---|
| Ajouter | Insère une ligne avec séquence = plus grande séquence + 10 | l. 2359-2471 |
| Supprimer | Supprime la ligne après `OuiNon` | l. 2494-2503 |
| Trier | Tri n° d'ordre, branche, séquence, suffixe | l. 3423-3427 |
| Contrôle | Lance la procédure `Controle` sans enregistrer | l. 274-277 |
| Reproduire la gamme | Duplique toutes les lignes du n° d'ordre de la ligne choisie sous un nouveau n° d'ordre (max + 1) | l. 2716-2737 |
| Reprise gamme | Ouvre FEN_RepriseGamme, vide la table et recharge la gamme ABDIRP d'un **autre dossier** ; les éléments calculés sont recalculés sur ce dossier-là | l. 2826-2970 |
| Charger d'après réservation | Voir §6 R3 | l. 2566-2611 |
| Charger d'après devis | Vide la table puis `InitDevis` (après `OuiNon`) | l. 2668-2673 |
| Éléments techniques | Ouvre FEN_ElementsTechniques ; au retour, recopie les valeurs ABDIRET sur chaque ligne dont le poste exige l'élément (DIR004) | l. 2759-2804 |
| Global / Suivant / Annuler la sélection / Pour tous | Sélection de lignes puis FEN_ModifGlobale | l. 3447-3593 |
| Fiche produit | `LanceAppli(Produits.exe I <modèle sur 6 chiffres>)` ; l'ancienne édition par `MOD510NAV` est en commentaire | l. 3377-3398 |
| Valider | `Validation(Faux)` puis DIRCALNAV sans export | l. 2527-2541 |
| Valider et exporter | `Validation(Vrai)` puis DIRCALNAV avec export | l. 222-251 |

### FEN_RepriseGamme

Saisie d'un n° de dossier + clé (recherche FEN_RecDossiers), proposés par défaut sur le **dossier père** `CCDOSP / CCCLEP` du dossier courant (l. 211-212). Contrôle d'existence dans AB001 (l. 131-141).

### FEN_ResaPlanning

Liste des réservations Direct Planning **non soldées** (`RPSOLD <> 'O'`) du client du dossier, que la réservation porte le client directement ou par son devis (l. 417-443) :
`DIR020E` ⟕ `AA0003` (client de la résa) ⟕ `D5000F` (devis `RPDEV/RPVERS/RPHYP`) ⟕ `AA0003` (client du devis). Colonnes : n°, date de création, mot directeur (de la résa sinon du devis), désignation, date de livraison prévue, quantité, devis, version, hypothèse. Double-clic ou Entrée renvoie le n°.

### FEN_ElementsTechniques

Saisie des **valeurs par défaut des éléments techniques du dossier** (table ABDIRET, une ligne par dossier) : 10 éléments, quantité, champ 1, champ 2. Les éléments non saisissables sont pré-calculés (format fini, format ouvert). Bouton Reprise : relit l'ABDIRET d'un autre dossier. Validation : contrôle des valeurs dans AA00081, puis UPDATE ou INSERT ABDIRET (l. 823-864).

### FEN_ModifGlobale

Saisie de n° d'ordre, branche, 10 éléments, quantité, champs 1/2, alerte ; chaque zone renseignée remplace la valeur des lignes cochées de FEN_GammeDP2 (l. 736-774). Aucune écriture en base.

### FEN_ValeursParDefaut

Écrit dans `GammeDP2.ini` la valeur par défaut de « Papier » (clé `SUP`), de chaque marqueur (clé = code marqueur) et `AffProduit` (l. 36-47).

## 5. Contrôles de saisie (procédure `Controle`, l. 4117-4382)

Lancés par « Contrôle » et par « Valider et exporter » ; **pas** par « Valider » (l. 4434-4444, contrôle en commentaire).

Avant contrôle, la table est triée par n° d'ordre, branche (la branche `9` est classée en dernier via une colonne cachée valant `Z`), séquence, suffixe (l. 4126-4134). Puis, pour chaque ligne, le premier message bloque :

1. Séquence à 0 alors que le temps écoulé caché `CTPSE` > 0 → « Le n° de séquence doit être renseigné. »
2. Clé n° d'ordre + branche + séquence + suffixe en double → « Séquence en double. »
3. Poste de charge vide → « Le poste de charge est obligatoire. » ; absent de C800F avec `RREEL = 'O'`, `RSTAG <> '*'` et `RSECTR = RSECT` (section réelle) → « Le poste de charge n'existe pas. »
4. Ligne **sur appel** : temps de calage, de roulage et temps après interdits ; date au plus tôt et date de fin interdites ; alerte interdite ; **une seule** séquence sur appel par branche.
5. Ligne normale : si le poste exige un temps (`PETPS = 'O'`), calage ou roulage obligatoire ; dans tous les cas, au moins un temps (calage, roulage) **ou** la quantité ; la séquence sur appel doit être la **dernière** de la branche.
6. Éléments exigés par le poste (`PEEL0n = 'O'`) et saisissables : obligatoires (« La zone est obligatoire. »).
7. Champ 1, champ 2, quantité obligatoires si `PECHAMP1`, `PECHAMP2`, `PEQTE = 'O'`.
8. Date de fin > date du dossier (`CCDATA/M/J`) et > date au plus tôt.
9. Temps après et chevauchement incompatibles.
10. Tout élément renseigné dont la colonne a une table de contrôle (`DPETCT`) doit exister dans AA00081 (`TTAG <> '*'`).

`Validation` exige en plus au moins une ligne avec un poste de charge (l. 4417-4427).

## 6. Règles de gestion

- **R1. Chargement à l'ouverture** (l. 3779-4008) : lecture de AB001 ⟕ AB0017 ⟕ ABDIRP ⟕ AA0003 ⟕ C800F ⟕ AA00081 (`TP`, type de produit `CCOPT6`).
  - Si le dossier a déjà une gamme ABDIRP, elle est affichée. Seuls les éléments **saisissables** reprennent la valeur enregistrée `CELMTnn` ; les éléments calculés sont **recalculés** à chaque ouverture depuis le dossier (R5).
  - Sinon, si le dossier vient d'un devis (`CCDEV > 0`) : recherche d'une réservation DIR020E sur **devis + version** (l'hypothèse est en commentaire, l. 3862). Si elle existe → `InitResa`, sinon → `InitDevis`.
  - Si le dossier n'a ni gamme ni devis, la table reste vide.
  - Marqueurs et papier : valeurs AB0017 (`CDPAPD`, `CDMAQ1..10`) si l'en-tête existe, sinon valeurs par défaut du `.ini`.
- **R2. Pré-remplissage depuis le devis (`InitDevis`, l. 4846-5048).** Une ligne de gamme par section réelle, opération « père » et branche, à partir des lignes de coût du devis :
  - Tables : D60002 (`RCOUT = 'C'`, `DDTYPL = 'O'`, `DDRSQT > 0`) ⟕ D60001 ; section de devis = `SUBSTR(DDREF, 1, 3)` → C800F → section réelle `RSECTR` ; opération = `SUBSTR(DDREF, 4, 3)` → D100F (`SOOPEP <> ''`) → opération père D100F (`SOSEQF`, `SOGGEL`) → D000F (`OTYPFR`) ; DIR004 (`PEQTE`) ; AB003 / AB003C de l'élément.
  - Séquence = `SOSEQF` de l'opération père, à défaut `DDSEQ` ; en cas de doublon dans la même branche, +1 jusqu'à trouver une séquence libre.
  - Branche : si l'opération père gère les éléments (`SOGGEL = 'O'`) : `DDSENS` ou le n° d'élément pour un élément < 32 ; `9` pour l'élément 32 (façonnage) ; sinon blanc.
  - Calage = somme de `DDRSQT` des opérations de type `F` ; roulage = somme de type `P` ; tous deux multipliés par le coefficient de la section réelle `RCOEFP` s'il est non nul.
  - Quantité, si la section a une cadence `RSCAHI` (≠ blanc, ≠ `N`) et que le poste exige la quantité : `1` → quantité de l'élément `F3QTEE`, à défaut quantité commandée `CCQTEC` ; `2` → `Σ F3QTNF × F3NBFT` ; `3` → `ArrondiSupérieur(F3NTR / ((F3GACV ou CCGACT) + 100) / 100) × F3HAFT / 1000` (mètres utiles hors gâche).
  - Si `DPIN3 = 'CH3'` : champ 2 = `F3QTEE`, à défaut `CCQTEC`.
- **R3. Pré-remplissage depuis une réservation (`InitResa`, l. 4658-4805 ; bouton l. 2566-2611).** Copie des lignes DIR020P de la réservation (mêmes zones que ABDIRP). Les colonnes n° d'ordre, branche, séquence et suffixe deviennent non modifiables. `NumResa` reçoit le n° de réservation sur 6 chiffres suivi de `1`.
  - Le bouton cherche d'abord une réservation sur le devis + version du dossier. S'il n'y en a pas, ou si le dossier n'a pas de devis, il ouvre FEN_ResaPlanning.
- **R4. Reprise d'un autre dossier** : voir bouton « Reprise gamme ». La quantité soldée est remise à 0 si elle égale la quantité (l. 2869-2873).
- **R5. Éléments techniques calculés** (non saisissables, `DPETS <> 'O'`), selon le libellé `DPETL` en majuscules (l. 3916-3992 et répétitions) :
  - `FORMAT FINI` = `CCLRFF x CCHAFF [x CC3CFF]` ;
  - `FORMAT OUVERT` = `CCLRFA x CCHAFA` ;
  - `N° D'OUTIL` = `F3NOUT` ;
  - `N° DE TIRAGE` = branche ;
  - `EPAISSEUR` = `F3EPAIS F3UNEPAI` ;
  - `SORTE` = `F3SORT` ;
  - `SORTE+SS-SORTE` et `SOUS-SORTE` = sorte complétée à 6 + sous-sorte complétée à 3 (même formule pour les deux) ;
  - `GRAMMAGE` = `F3GRAM` ;
  - `FORMAT TIRAGE` = `F3LRFP` si `F3HAFP = 0`, sinon `F3LRFT x F3HAFT` ;
  - `LAIZE TIRAGE` = `F3LRFT` ; `HAUTEUR TIRAGE` = `F3HAFT` ;
  - `REF IMPRIME` = `CCRFIM` ;
  - `FORMAT PAPIER` = `F3LRFP x F3HAFP` ;
  - `DES ELEMENT` = `F3DESI` ;
  - `TYPE_PROD` = libellé AA00081 `TP` du type de produit `CCOPT6`.
  - L'élément papier AB003 est celui de la branche : `F3SENS = branche` ou caractères 2-3 de `F3LIG` sur 3 chiffres = branche. En `InitResa` et `InitDevis`, il est en plus restreint aux éléments présents dans les lignes de coût du devis pour la section.
- **R6. Validation (`Validation`, l. 4408-4619)**, sans transaction :
  1. Si ABDIRSA (séquences sur appel déjà demandées) contient le dossier : message « Il existe des demandes de façonnage sur ce dossier. Si vous validez, elles risquent d'être supprimées. » et arrêt ; **un second clic passe** (indicateur global `MsgAlerte`).
  2. `DELETE` de toute la gamme ABDIRP du dossier.
  3. AB0017 : UPDATE de `CURG`, `CDPAPD`, `CDMATD = 'N'`, `CDOUTD = 'N'`, `CDMAQ1..10` si l'en-tête existe ; sinon INSERT avec les autres zones à 0 ou blanc. Les marqueurs sont rangés à l'indice du marqueur dans DIR001, pas à l'indice d'affichage.
  4. INSERT ABDIRP d'une ligne par ligne de table à séquence ≠ 0. Pour une ligne sur appel, `CQTESOLD` = quantité soldée cachée, à défaut la quantité ; sinon 0. Zones fixes : `CCHEH = 0`, `CDATC = 0`, `CHEUC = 0`, `CCOD1..5 = ' '`, `CDATDC = 0`, `COPEDP = ' '`.
  5. Si la gamme vient d'une réservation : `UPDATE DIR020E SET RPSOLD = 'O'` (la réservation de planning est soldée), **même sur « Valider » sans export**.
  - L'écriture DIR100 (historique des marqueurs) est entièrement en commentaire (l. 4583-4617) : DIR100 est écrit côté IBM i par DIRCALV2.
- **R7. Ré-export** : si `AB0017.CTAG = '*'` (gamme déjà exportée), « Valider et exporter » demande « Attention, cette gamme a déjà été exportée. Voulez-vous l'exporter à nouveau ? » ; Non → appel sans export (l. 237-245).

## 7. Tables lues et écrites

| Table | Lecture | Écriture | Zones écrites | Réf. |
|---|---|---|---|---|
| ABDIRP | gamme du dossier, d'un autre dossier | DELETE du dossier puis INSERT | toute la ligne (§6 R6) | l. 4461, 4559 |
| AB0017 | `CTAG`, en-tête | UPDATE ou INSERT | `CURG`, `CDPAPD`, `CDMATD`, `CDOUTD`, `CDMAQ1..10` (+ zones à 0 à la création) | l. 4503-4513 |
| ABDIRET | éléments par défaut | UPDATE ou INSERT (FEN_ElementsTechniques) | `CET01..10`, `CETQTE`, `CECHAM1/2` | FEN_ElementsTechniques l. 848-855 |
| DIR020E | réservations DP | UPDATE | `RPSOLD = 'O'` | l. 4576 |
| DIR020P | lignes de la réservation | — | | |
| ABDIRSA | existence de séquences sur appel | — | | l. 4447 |
| AB001, AB003, AB003C, AA0003, AA0007, AA00080 (`TT`), AA00081 (`CU`, `TP`, tables d'éléments), C800F, D5000F, D60001, D60002, D100F, D000F, DIR001, DIR004, DIR005 | lecture | — | | |

Tables citées par la cartographie mais non lues dans le code actif : DIR100 (écriture en commentaire), PARAMETRE (Connexion).

## 8. Appels IBM i

Tous par `SQLExec("call QSYS2.QCMDEXC('call <BibPgm>/DIRCALNAV parm(''…'')', longueur)")`.

**Paramètre** (`PAR2`, 256 c.) construit l. 238-243 et 2535 :

| Position | Contenu | Lu par |
|---|---|---|
| 1-4 | société | DIRCALNAV (`PAR1`) |
| 5-9 | n° de dossier | DIR100V2 `TDOSS` |
| 10 | clé | `TDCLE` |
| 11-13 | blancs | |
| 14 | `D` (dossier ; `R` = réservation, utilisé par ReservationsPlanning) | DIRCALNAV `&DOSRES`, DIR100V2 `TDOSRES` |
| 15-20 | n° de réservation | DIR100V2 `TNUMRES` |
| 21 | 7ᵉ caractère de `NumResa` (`1` si la gamme vient d'une réservation, sinon le caractère qui suit) | DIR100V2 `TVEROU` |
| 22 | export : `O` / `N` | DIRCALNAV `&EXPORT` |

**DIRCALNAV** (CLP, `X:\NP11SRC\temp\DIRCALNAV.clp`) :
1. ajoute AXICOM, NP11SPE et la bibliothèque programmes (DTAARA `DNP11P`) à la liste ;
2. appelle **DIRCALV2** (« Mise à jour des gammes opératoires ») ;
3. si export = `O` : **DIR100V2** pour un dossier (`D`), **DIR101V3** pour une réservation (`R`).

Toutes les erreurs sont ignorées (`MONMSG CPF0000`) ; l'écran ne reçoit que l'échec éventuel de l'instruction SQL.

Ce que font les programmes appelés (déclarations de fichiers, en-têtes et écritures relevés ; calcul détaillé non rétro-documenté) :

| Programme | Rôle | Écritures relevées |
|---|---|---|
| DIRCALV2 (1 440 l.) | « Mise à jour des gammes opératoires » : recalcul des dates de la gamme (calendrier D200F / D300F, capacités machine PLA010, commandes papier/matière A1001, sous-traitance CSTRE, types de stock AG00F, marqueurs DIR001 / DIR005) | DELETE DIR020L, ABDIRL, ABDIRSA (l. 493-516) ; UPDATE ABDIRP (l. 602) ou DIR020P (l. 709) ; écriture ABDIRL (l. 624) ou DIR020L (l. 729) ; historique DOS040 (l. 1065) et DIR100 (l. 1079-1196) ; appels DIR010 (marqueurs), DIR200 (marqueurs des dossiers de type 2), DIR012 (marqueurs matières et sous-traitance), PRTRTVUS |
| DIR100V2 (1 587 l.) | Export de la gamme d'un OF : fichier `import_<dossier><clé>_<AAAAMMJJ>_<HHMMSS>.csv` écrit dans l'IFS, dans le répertoire `DP2CHE` (paramètres Direct Planning), remplacé par `TCHEMX` de la catégorie client AA0009 s'il est renseigné (l. 440-466) | AB0017 `CTAG = '*'` et date de premier export `CD1EXP` si nulle (l. 1475-1482) ; DELETE ABDIRIND du dossier (l. 1484-1487) |
| DIR101V3 (1 020 l.) | Export de la gamme d'une réservation : fichier `import_R<n° résa>_<date>_<heure>.csv` dans le même répertoire (l. 447-452) | DIR020E `RPTAG = '*'` (l. 1006-1008) |

Le marquage `AB0017.CTAG = '*'` (« déjà exportée ») est donc posé par l'export DIR100V2.

Autre lancement : `Produits.exe I <modèle>` (exécutable WinDev local, l. 3384).

## 9. Notes pour la reprise

1. Le cœur métier réutilisable est : la **construction de la gamme depuis le devis** (R2), les **éléments techniques calculés** (R5) et les **contrôles** (§5). Le format ABDIRP est celui de Direct Planning : il reste à décider si le SaaS garde Direct Planning ou un autre ordonnanceur.
2. DIRCALV2 / DIR100V2 / DIR101V3 sont à rétro-documenter avant toute réécriture native (règle : pas d'appel IBM i pour les nouvelles fonctions). Le premier calcule les dates planifiées et met à jour les marqueurs ; les deux autres écrivent le fichier CSV d'échange Direct Planning dans l'IFS. Le format de ce CSV (colonnes de `SPCSV`) n'est pas décrit ici.
3. Le projet ReservationsPlanning (`FEN_SaisieResa`) est un **clone** de cette fenêtre (son `.wdw` garde `original_name : FEN_GammeDP2`). Une seule implémentation suffira pour la gamme d'un dossier et celle d'une réservation de planning.

## 10. Anomalies et risques (constats)

- **SQL concaténé** partout, y compris les éléments et l'alerte, dont seule l'apostrophe est doublée (l. 4533-4537).
- **Pas de transaction** : DELETE ABDIRP puis INSERT ligne à ligne ; une erreur au milieu laisse une gamme partielle (l'erreur est affichée, la boucle continue).
- **« Valider » sans contrôle** : la gamme peut être enregistrée avec des séquences en double, sans poste de charge (sauf la première ligne), etc. (l. 4434-4439).
- **Alerte ABDIRSA contournable** par un second clic (`MsgAlerte` jamais remis à Faux).
- **Indicateur d'export décalé quand la gamme vient d'une réservation** : `NumResa` fait alors 7 caractères, ce qui pousse `O` / `N` en position 23 au lieu de 22. Avec « Valider et exporter », DIRCALNAV lit un blanc en position 22 et **n'exporte pas** ; le `1` tombe en position 21 (`TVEROU`). Constat de construction de chaîne, **à confirmer par un essai**.
- **Réservation soldée même sans export** (R6.5).
- **Recherche de réservation sans l'hypothèse** du devis (filtre `RPHYP` en commentaire).
- `FORMAT PAPIER` : les deux branches du test `F3HAFP <> 0` donnent la même formule.
- `SOUS-SORTE` affiche sorte + sous-sorte.
- Contrôle des dates comparé sur des chaînes (`COL_DateFin[i] <= COL_Tot[i]`), format AAAAMMJJ.
- Colonne `COL_Operation` affichée mais jamais enregistrée.
- `SOP22` est relu à chaque ouverture du menu « Valeurs par défaut », mais n'est jamais remis à jour.
