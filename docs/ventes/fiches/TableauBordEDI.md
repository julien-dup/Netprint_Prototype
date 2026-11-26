# TableauBordEDI — fiche de reprise (appels de livraison EDI)

> Projet WinDev `D:\Mes Projets\TableauBordEDI` (relu sur des copies texte des fenêtres `.wdw` ; les numéros de ligne
> cités, `FEN_….txt:123`, sont ceux de ces copies). Relu le 24/11/2026.
> Fiches déjà écrites, que celle-ci complète sans les recopier : `retrodoc-saas\module-devis-ventes\fiches\TableauBordEDI.md`
> (vue d'ensemble, R1 à R14), `retrodoc-saas\fiches\NEG300NAV.md` (modes C/V/S/A, codes ANOCTRL, Message.ini),
> `D:\docs\Netprint\TableauBordEDI\TableauBordEDI_RetroDoc.md` (détail par écran, 13/05/2026).
> Ce qui est **nouveau ici** : le détail colonne par colonne de ce qui est écrit pour chaque action sur les appels
> (§3), le rôle exact de chaque mode d'ouverture, et une dizaine d'anomalies que les fiches précédentes n'avaient pas vues
> (§5, marquées **[nouveau]**).

---

## 1. Rôle du tableau de bord

### Qui, pour quoi
Les **assistantes commerciales** (code assistante = `AI00F.ACINI` avec `ACFAB = 'O'`, porté par `EDI100.EDINIT`) traitent
les lignes de commandes reçues par EDI (ORDERS / ORDCHG) :

- **ligne avec n° de contrat** (`EDCONTRAT <> ''`) = **appel** sur un contrat : il faut créer un ou plusieurs **appels de
  livraison** (lignes NEG100 statut 1, `DNLORI` = ligne « à la demande ») sur la commande ouverte Netprint qui porte la
  ligne « à la demande » (statut 3) de l'article ;
- **ligne sans contrat** = **commande ferme** : seulement suivie, rattachée et confirmée (pas de création automatique) ;
- puis **réponse au client** : fichier EDIFACT **ORDRSP** déposé sur l'IFS (`FEN_Confirmation`).

Deux façons de travailler, choisies **par poste** par la case « Utilisation Analyse » (`TableauBordEDI.ini [GENERAL]
UtilAnalyse`, `FEN_TableauBordEDI.txt:3265-3271`) :

| Mode | Création des appels | Fenêtre au double-clic |
|---|---|---|
| **Analyse** (UtilAnalyse = 1) | par le tableau de bord : bouton Analyse (automatique) ou `FEN_TraitementNonCouvert` (manuel) via TNEG100N + **NEG300NAV** | `FEN_TraitementNonCouvert` (modes 1, 2, 4) |
| **Sans Analyse** (UtilAnalyse = 0) | **hors du tableau de bord** (saisie de commande / navigateur logistique, avec n° d'appel = `<commande EDI>-<poste>`) ; le tableau de bord ne fait que **rattacher** les lignes NEG100 portant ce n° d'appel à la ligne EDI (EDI105) et valider | `FEN_TraitementsCdeFerme` mode « A » |

Les commandes fermes passent toujours par `FEN_TraitementsCdeFerme` mode « C » (`FEN_TableauBordEDI.txt:1490-1497`).

### D'où viennent les données
- **EDI100** (44 colonnes, une ligne par poste de message EDI) est **alimentée hors de ce projet** (programme de réception
  non trouvé : bibliothèque NP11PEDI d'après Parametre.ini ; la cartographie dit « Sans programme RPG »). Les colonnes
  client/adresse/article (`EDGEN`, `EDCLI`, `EDNUMA`, `EDART`, `EDIND`) arrivent soit déjà résolues, soit sont résolues par
  « Rafraîchir » (§2.1.4).
- **EDI105** = lien ligne EDI (`ID`) ↔ ligne NEG100 (`LEDOSS`, `LEDCLE`, `LELIGC`) + ligne « à la demande » (`LELIGAD`,
  0 pour un rattachement sans appel créé ici). Pas de colonne de date ni de quantité.
- **EDI005** (paramètres EDI de la société) : dépôts PEDEP1..10 (+ type de dépôt `B100F.DSTYPE`, 'S' = surplus), chemin
  `PECHEM400` du dépôt ORDRSP (`FEN_TableauBordEDI.txt:3113-3153`). `STO005.PSTSP1` = type de stock (`:3155`).

### Critères de l'écran (`FEN_TableauBordEDI`)
| Zone | Filtre SQL (BTN_Chargement, `:2093-2296`) |
|---|---|
| Client (SAI_CptGen / SAI_CptAux, F4 = FEN_RechercheClient) | `edgen = ? and edcli = ?` si compte auxiliaire ≠ 0 (`:2114`) ; contrôlé dans AA0003 (`:3184-3197`) |
| Code assistante (F4 = FEN_RecFabricant) | `edinit = ?` (`:2117`) ; contrôlé dans AI00F (`:3199-3212`) |
| Commande, Poste | `edcommande = ?`, `edposte = ?` (`:2121`, `:2159`) |
| Réception du / au | `eddatr between` (horodatage, `:2125-2141`) |
| Confirmation du / au | `eddatc between` (`:2142-2158`) |
| Article, Référence imprimé | `edart = ?`, `edrfimp = ?` (`:2273-2278`) |
| Type commande : Appels / Cde ferme | `edcontrat <> ''` / `= ''` (les deux cochés = pas de filtre, `:2163-2170`) |
| Type message : Nouveau / Modification / Suppression | `edtypm` 1 / 2 / 3 (`:2181-2216`) ; le type 4 « Complément » n'a pas de case |
| Statut : En attente, Validé, Confirmé, Anomalie, Nouvelle réf., Non couvert, Supprimé | `edstat` AT / VA+VM / CO+CM / AN / NR / NC / SU (`:2217-2272`) |
| Livré | n'est pas un filtre SQL : les lignes entièrement livrées sont **retirées de la grille après lecture** sauf si coché (`:2386-2392`) |

Valeurs par défaut des cases et de l'assistante : `TableauBordEDI.ini` du poste (`InitValeursDefaut`, `:3248-3271`,
fenêtre `FEN_ValeursDefaut`). Bouton RAZ (`BTN_RAB`, `:2490-2513`) : vide les critères sauf l'assistante.

**Union « lignes non attribuées »** (`:2279-2295`) : si la case En attente est cochée et qu'aucun article / réf. imprimé /
commande n'est saisi, la requête ajoute **toutes** les lignes `edinit = ''` de la société, **sans aucun autre filtre**
(ni statut, ni dates, ni client) — voir §5.

### Grille principale `TABLE_TableauBordEDI` (ordre de `TableAjouteLigne`, `:2356-2367`)
Requête : `EDI100 a` + `SPF010 b` (article, sur `edart/edind`) + `AA0003 c` (client, `ctag <> '*'`) + `A500F d` (adresse
`ednuma`) + sous-requête `liv` = EDI105 ⋈ NEG100 agrégée **par (edidentc, edcommande, edposte)**, toutes versions de la
ligne EDI confondues (`:2103-2112`). Tri `order by eddato`.

| Colonne | Source | Remarque |
|---|---|---|
| COL_Choix | — | case visible seulement en mode sélection (changement d'assistante, confirmation, suppression, réémission) |
| COL_Client | `EDIDENTC` si `EDCLI = 0`, sinon `AA0003.CMODIR` (bulle `CPARTE`) | |
| COL_CodeAssistante | `EDINIT` | |
| COL_Message | `EDTYPM` : 1 Nouvelle commande, 2 Modification, 3 Suppression, 4 Complément | `:2301-2312` |
| COL_DateReception | `EDDATR` (AAAAMMJJHHMMSS) | |
| COL_Commande / COL_Poste | `EDCOMMANDE` / `EDPOSTE` | n° d'appel Netprint = `<commande>-<poste numérique>` |
| COL_TypeCde | « Appel » si `EDCONTRAT` renseigné, sinon « Cde ferme » | |
| COL_Date | `EDDTCDE` (date de commande) | |
| COL_Appro | `EDAPPROV` (bulle idem) | |
| COL_RefImprime | `EDRFIMP` | |
| COL_Article | `EDART + EDIND` (bulle `SPF010.ADES`) | |
| COL_Quantite | `EDQTEC` | |
| COL_DateLivraison | `EDDTLIV` | modifiée en mémoire par l'Analyse si passée (§3.1) |
| COL_LieuLivraison | `EDIDENTL` (EAN du lieu) | |
| COL_PrixUnitaire | `EDPU + EDUP` | rouge si `EDERRPX = 'O'` |
| COL_RefContrat | `EDCONTRAT` | |
| COL_Reponse | `EDREPONSE` | hauteur de ligne = 19 px × nb de lignes |
| COL_DateStatut | `EDDATCS` | |
| COL_Statut | `EDSTAT` : AT Attente, VA Validée, VM Validée avec modification, CO Confirmée, CM Confirmée avec modification, AN Anomalie, NR Nouvelle référence, NC Non couvert, SU Supprimé | `:2313-2334` |
| COL_Anomalie | `EDANOMALIE` | texte rouge |
| COL_DateEmissionMsg | `EDDATO` | |
| COL_ObsAppro | `EDOBSA` | |
| COL_NProduit | `SPF010.AMODEL` | |
| COL_EmballagePar | `SPF010.AEMBP` | |
| Col_Total / Col_NonLivres / Col_Livre | nb de lignes NEG100 liées (EDI105), non soldées, soldées | |
| Col_Famille | `SPF010.AFAM` | famille « 01 » : le surplus compte dans la couverture |
| Colonnes cachées | ID, EDSTAT, EDTYPM, CPARTE, EDIDENTC, EDIDENTF, EDIDMSG, adresse (EDRS… ou ALRS… si `EDNUMA ≠ 0`), EDGLNC, EDGLNF, EDDTLIVR, EDQTER, EDART, EDIND, EDNUMA, EDPU, EDUP, EDDATR, EDECART | |

Couleurs : ligne rouge clair = SU (`:2381`) ; **orange foncé = entièrement livrée** (Σ DNQTEL ≥ Σ DNQTEC des lignes liées,
`:2386`) — non modifiable ; bleu clair = partiellement livrée (`:2394`).

---

## 2. Les fenêtres

### 2.1 FEN_TableauBordEDI (fenêtre principale)
Ouverture : fenêtre de lancement. `Process_Connexion`, compte général par défaut, `InitVarGlobales` (titre avec la
société `AA0007.SRS`, dépôts EDI005, type de stock STO005), `InitValeursDefaut` (`:3067-3072`). Rien n'est chargé à
l'ouverture (il faut cliquer sur le bouton de chargement).

Boutons et menus :

| Action | Code | Effet |
|---|---|---|
| Chargement | `BTN_Chargement :2077-2415` | `Controle()` puis requête §1 |
| **Analyse** | `BTN_Analyse :1603-1995` | création automatique des appels — §3.1. Grisé si UtilAnalyse = 0 ; exige l'assistante (`:1622`) |
| Double-clic sur une ligne | `TABLE_TableauBordEDI :1483-1561` | ouvre la fenêtre de traitement (tableau ci-dessous) |
| Changement d'assistante | `BTN_ChgtAssist :1575` → sélection → `BTN_Suivant` cas ASS → `FEN_ChangementAssistante` | |
| Confirmation | `BTN_Confirmation :2044-2059` : seules VA/VM cochables → `FEN_Confirmation("C")` | |
| Réémission | `BTN_Reemission :2819-2838` : CO/CM hors type 3 et hors livrées → `FEN_Confirmation("R")` | |
| Suppression | `BTN_Suppression :2789-2804` : seules AN/AT/NC/NR cochables → `BTN_Suivant` cas SUPPR (`:2728-2751`) | `UPDATE edi100 SET edstat = 'SU'` (pas de DELETE, aucun appel touché) |
| Éditions | `BTN_EdAFab` → FEN_AFabriquer ; `BTN_EdCdeFerme` → FEN_CommandesFermes | |
| Menu Paramétrage / Valeurs par défaut / Quitter | `:2942-2981` | FEN_Paramétrage (non fourni), FEN_ValeursDefaut |
| Clic droit **Rafraîchir** | `Rafraichir() :3289-3637` | actif pour AN/NR/AT/NC — §2.1.4 |
| Clic droit **Transformer** | `OPT_Transformer :3013-3050` | actif pour type 2 en AT/AN — §4 |

Aiguillage du double-clic (`:1483-1561`, jamais sur une ligne orange) :

| Ligne | Mode | Fenêtre ouverte |
|---|---|---|
| Cde ferme en AT/VA/VM/CO/CM | — | `FEN_TraitementsCdeFerme(ID, n° ligne grille, "C")` |
| Appel en AT/VA/VM/CO/CM | sans Analyse | `FEN_TraitementsCdeFerme(ID, n°, "A")` |
| Appel type 2 (modification) en AT | Analyse | `FEN_TraitementNonCouvert(ID, n°, "2")` |
| Appel en VA/VM/CO/CM | Analyse | `FEN_TraitementNonCouvert(…, "2")` (modification) |
| Appel type 3 (suppression) en AT | Analyse | `FEN_TraitementNonCouvert(…, "4")` (suppression) |
| Appel type 1 en AT **et article `SPF010.AOPT8 = 'O'`** | Analyse | `FEN_TraitementNonCouvert(…, "1")` (création manuelle) |
| Appel en NC | Analyse | `FEN_TraitementNonCouvert(…, "1")` |
| Appel type 1 en AT sans AOPT8 | Analyse | **rien** : il faut passer par le bouton Analyse |

#### 2.1.4 Rafraîchir (recontrôle d'une ligne, `:3289-3637`)
Écrit uniquement **EDI100** de la ligne :
1. `UPDATE edi100 SET edanomalie = ''` (`:3301`) ;
2. contrôles, chacun ajoutant un texte à l'anomalie :
   - date de livraison non travaillée (`D200F.CATYPJ <> 'T'`) → « Jour non travaillé » (sans changer le statut) ;
   - client par EAN `AA0003.CPARTE = EDIDENTC` → sinon « Client non trouvé », statut AN ;
   - adresse `A500F.ALPARTE = EDIDENTL` du client → sinon « Erreur adresse », AN ;
   - jours de livraison `PRT053F` (adresse, sinon adresse 0) → « Jour non autorisé » (sans AN) ;
   - fournisseur `AA0003.CREFFO = EDIDENTF` → sinon « Erreur ref fournisseur », AN ;
   - article par **référence imprimée seule** (`SPF010.ARFIMP`, `ASTK = 'O'`) : actif (`AREMPL = 'N'`) → OK ; remplacé
     (`'O'`) → « Réf remplacée » ; clôturé (`'C'`) → « Réf clôturée », AN ; inconnu → **NR** ;
   - appel (non ferme) : `NEG100.DNAPPE = <commande>-<poste>` sur l'article → type 2 sans appel = « Appel non trouvé » (AN) ;
     type 1 hors AT avec appel = « Ligne de commande déjà créée » (AN) ;
   - doublon commande/poste type 1 dans EDI100 → requête invalide, jamais détecté (§5) ;
3. statut final : NR reste NR sauf autre anomalie que « Réf remplacée » (→ AN) ; vide → AT ;
4. `UPDATE edi100 SET edanomalie, edstat, eddatcs [, edgen, edcli] [, ednuma] [, edart, edind] WHERE id` (`:3593-3606`).

### 2.2 FEN_TraitementNonCouvert (mode Analyse : création / modification / suppression manuelle d'appels)
Ouverture : `Ouvre(FEN_TraitementNonCouvert, ID, n° ligne grille, Traitement)` ; titre « Création appel » (1),
« Modification appel » (2), « Suppression appel » (4) (`FEN_TraitementNonCouvert.txt:2203-2210`).

Zones d'en-tête (lecture `EDI100 + SPF010 + A500F`, `:2212-2263`) : article, réf. imprimé, désignation, contrat,
commande, poste, quantité, prix unitaire (rouge si écart), reçue le, pour le (`EDDTLIV`), statut, lieu (n° + RS + CP +
ville), emballage par (`AEMBP`, rouge si 0 ou si la quantité n'en est pas un multiple, `:2809-2817`), quantité déjà
livrée (`LIB_QttLivreTT`), total des réponses (`LIB_Total`), **prix modifiable** (`SAI_PrixEnSaisie` + unité), réponse
(texte libre + textes types personnels RTF), case **Avec écart**.

Grille `TABLE_StockEcheance` (`:2273-2550`) : un **bloc par dossier de fabrication** (AB0020 non `LATYPE = 'S'`) dont la
commande cliente a une ligne « à la demande » (statut 3) de l'article :
- ligne d'en-tête « Stock - cde » : OF, commande, client, stock du lot (`AL00F.PLQENT` sur les dépôts EDI005), surplus
  (dépôts surplus), cumul ; c'est sur cette ligne que se saisissent **jusqu'à 5 réponses (quantité + date)** ;
- lignes « N » : appels / lignes de commande statut 1 ouvertes rattachées au dossier (`-reste`), « F » : reste à
  fabriquer ; pour les appels déjà liés à la ligne EDI (`EDI105.LELIGC`), la quantité et la date pré-remplissent les
  colonnes Réponse1..5 / Date1..5 du bloc (`:2413-2420`) ;
- en tête de grille, les lignes **« LIVREE »** (BL de l'appel, `A700F ⋈ EXP015 ⋈ NEG100`, `:2822-2848`) ;
- articles `AOPT8 = 'O'` : lignes « Affectation » des affectations `LATYPE = 'S'` et recalcul des cumuls (`:2553-2757`).

Une réponse est **non modifiable** si l'appel est déjà (partiellement) livré (`DNQTEL ≠ 0`) ou pris dans un **OPR non
livré** (`OPR015.ODLIVR <> 'O'`) (`:2421-2445`), ou en mode 4.

Boutons : **Valider** (§3.2 à §3.4), Annuler, Événement PREP (→ `FEN_ConsEvtPREP(article, indice, commande, clé, nb, n°
ligne)`, `:2091-2108`), Insérer / Modifier un texte type (→ `FEN_TexteType`). Clic sur l'OF ou la commande →
`Historiquedossiers.exe` (`:1075-1084`).

Contrôles (`ControleCreation :2888-3277` en mode 1, `ControleModification :3295-3671` en mode 2) :

| Contrôle | Message | Bloquant |
|---|---|---|
| `AEMBP = 0` | « L emballage de l article est égal à 0. » | oui (même pour une ligne sans réponse) |
| réponse non multiple de AEMBP | « Attention la quantité n'est pas un multiple de l'emballage de l'article, voulez vous continuer ? » | non (une seule fois) |
| quantité sans date (mode 1) | « La date doit être renseignée. » | oui |
| date sans quantité (mode 1) | « La réponse doit être renseignée. » | oui |
| date n sans date n-1 / dates égales / non croissantes | « La date doit être renseignée. » / « Les dates ne doivent pas être identiques. » / « Les dates doivent être dans l'ordre croissant. » | oui |
| date changée et antérieure au jour | « La date saisie est inférieure à la date du jour. » | oui |
| jour hors PRT053F (adresse puis adresse 0) | « Le jour de livraison n'est pas autorisé. Voulez-vous continuer ? » | non |
| réponse sur un bloc sans ligne à la demande | « Il n'y a pas de ligne à la demande pour cette commande. » | oui |
| aucune réponse (mode 1) | « Au moins une réponse doit être saisie. » | oui |
| cumul chronologique du bloc < 0 (`ControleStock :3799-3875`) | « Quantité impossible, cela provoquerait un stock négatif au <date> » | oui |
| réponse remise à 0 sur un appel existant (mode 2) | « Confirmez-vous la suppression ? » | confirmation |
| mode 4 | « Confirmez-vous la suppression ? » | confirmation |

Le jour non travaillé (D200F) n'est **pas** contrôlé ici : NEG300NAV est appelé avec tous les forçages (§3).

### 2.3 FEN_TraitementsCdeFerme (commande ferme, ou appel sans mode Analyse)
Ouverture : `(ID, n° ligne grille, TypeLigne)` « C » = « Traitements commande ferme », « A » = « Traitements appel »
(`FEN_TraitementsCdeFerme.txt:856-884`).
Affiche l'en-tête EDI (comme §2.2) et la grille stock/échéance de l'article (`InitStockEcheance`,
`ProcéduresGlobales.txt:32-185` : stock AK00F hors surplus, surplus, lignes statut 1 ouvertes, fabrications AB0020, achats
fournisseur A1001/A1002), + les BL de l'appel en tête (`:1076-1105`). Les lignes NEG100 dont `DNAPPE = <commande>-<poste>`
sont en gras ; la quantité « réponse » = **somme des lignes de cet appel à la première date de livraison**
(`CumulQteNEG100`, `ProcéduresGlobales.txt:96-105`).

- **Réponse** → `FEN_Reponse` (§2.6).
- **Valider** (`:655-743`), sans transaction :
  1. `DELETE FROM edi105 WHERE rsoc AND id` ;
  2. pour chaque ligne de la grille dont le mouvement = n° d'appel : `INSERT INTO edi105 (id, ledoss, ledcle, leligc,
     leligad = 0, rsoc)` ;
  3. `UPDATE edi100 SET edstat = 'VM'` si FEN_Reponse a vu un écart quantité/date, sinon `'VA'`, `edreponse`, `edafab`
     (« A » seulement : case À fabriquer), `eddatcs`, `eddtlivr` = 1re date des lignes, `edqter` = `CumulQteNEG100`,
     `ederrpx` (prix rouge), `edecart` (case Avec écart).
- Valider grisé si : aucune ligne trouvée pour l'appel (`CumulQteNEG100 = 0`), cumul de stock négatif, réponse vide en AT
  avec écart, appel « A » sans ligne trouvée (`:950-956`, `:1110-1122`).

Aucun appel n'est créé ni modifié ici : seulement des liens EDI105 et le statut EDI100.

### 2.4 FEN_Confirmation (ORDRSP)
Ouverture : `FEN_Confirmation("C")` confirmation des VA/VM cochées, `("R")` réémission des CO/CM cochées
(`FEN_Confirmation.txt:1028-1085`). Grille = copie des lignes cochées.
Valider (`:791-996`), pour **chaque ligne** :
- compteur d'échange `AA00082` table `ED` : lecture `tnum`, puis `UPDATE … tnum = tnum + 1` ou `INSERT (rsoc, 'ED', '', 1, '')`
  (`:819-840`) ;
- fichier `\\<host><PECHEM400>\ordrsp\ordrsp-<client>-<date>-<heure>.edi` : UNA, UNB (GLN fournisseur → client, n°
  d'échange), UNH (`EDIDMSG`, ORDRSP D96A), BGM+231+commande, DTM+137 jour, RFF+ON, NAD+BY (EDIDENTC), NAD+ST (lieu +
  adresse découpée en 35 car.), NAD+SU, puis pour chaque **date de livraison** des lignes NEG100 liées (EDI105 ⋈ NEG100,
  quantité = `DNQTEL` si soldée et livrée, sinon `DNQTEC`) : LIN+poste+**5** (sans écart) ou **6** (avec écart)+réf.
  imprimé, QTY+21, DTM+55, FTX+PUR (réponse, 70 car. par élément), RFF+BC (contrat) ; UNS, UNT, UNZ ;
- en confirmation seulement : `UPDATE edi100 SET edstat = 'CO' | 'CM', eddatc, eddatcs` (`:980-989`).

### 2.5 FEN_Reponse (réponse texte pour FEN_TraitementsCdeFerme)
Ouverture sans paramètre ; lit et écrit les variables de `FEN_TraitementsCdeFerme` (`FEN_Reponse.txt:223-232`,
`:422-477`). Affiche quantité appelée vs quantité trouvée et dates ; rouge + `Modif = vrai` si écart ; pré-remplit
« Prix incorrect » si écart de prix ; case **À fabriquer** (appels seulement, forcée si aucun appel trouvé). Textes types
personnels (`TexteType\TableauBordEDI\*.rtf` du poste). N'écrit rien en base.

### 2.6 FEN_TexteType
Gestion des textes types **fichiers RTF** dans `<exe>\TexteType\TableauBordEDI\` (création, renommage, suppression),
`FEN_TexteType.txt:108-296`. Rien en base pour le type « P ».

### 2.7 FEN_ConsEvtPREP / FEN_AjoutEvtPREP (événements de préparation)
Ouverture depuis `FEN_TraitementNonCouvert` (bouton PREP actif si la ligne a un appel). Liste `EVE100` de l'article,
`evmod = 0, evdoss = 0, evcds = 0, evcdpa = 0, evcdma = 0, evcdc = <commande>` (`FEN_ConsEvtPREP.txt:370`).
- Ajout (`FEN_AjoutEvtPREP.txt:362-410`) : `EVLIG = MAX(EVLIG) + 1`, type d'événement lu dans `DOS030` (`teaart = 'O'`,
  type > '90') mais **`EVTYPE = 'PREP'` en dur** ; `INSERT eve100 (…, evtype 'PREP', evdate, evtxt1..4 (4 × 50 car.),
  evprof, evdatp, evhrep, evauto 'N', evart, evind, evcdc, evcdcc, evcdcl = n° de ligne de l'appel, evdtra/evhrra
  (rappel), evagen (agenda), evnavi = DOS030.TEAAUT)` ; si `TEAAUT = 'O'` : `UPDATE spf010 SET actcom = actcom + 1`.
- Modification (`:421-453`) : `UPDATE eve100 …` puis `DELETE eve105`.
- Destinataires : `INSERT eve105 (evlig, elpprf, 'N', 'N')` pour le profil et jusqu'à 5 profils `AI00F.ACUT1 = 'O'`.
- Suppression (`FEN_ConsEvtPREP.txt:282-320`) : `DELETE eve100` (même filtre + evlig), `DELETE eve105` (deux fois), et
  `actcom - 1` si TEAAUT = 'O'.

### 2.8 FEN_AFabriquer / FEN_CommandesFermes (éditions tableur → Excel)
Lecture seule ; ouvertes avec client et assistante de l'écran principal ; dates de réception obligatoires, assistante
obligatoire.
- **À fabriquer** (`FEN_AFabriquer.txt:98-261`) : appels (contrat renseigné) sans aucune ligne liée livrée, avec
  `edafab = 'O'` et statut NC/CM/VM **ou** statut NR (mode Analyse), sinon `edafab = 'O'` et VA/VM/CO/CM ; regroupés par
  n° produit (`AMODEL`) avec total ; colonnes réf. client, article, date et quantité demandées, prix, quantité répondue,
  **quantité à fabriquer = EDQTEC − EDQTER**, date répondue, désignation, n° EDI, réf. colorimétrie, statut article,
  1er événement article, adresse, observation appro., contrat, approvisionneur.
- **Commandes fermes** (`FEN_CommandesFermes.txt:98-204`) : lignes sans contrat en AT/AN, par n° produit, total.

### 2.9 FEN_ChangementAssistante
`UPDATE edi100 SET edinit = '<nouveau code>' WHERE rsoc AND id` pour chaque ligne cochée
(`FEN_ChangementAssistante.txt:77-87`), code contrôlé dans AI00F.

### 2.10 FEN_ValeursDefaut
Écrit `TableauBordEDI.ini [GENERAL]` (assistante, cases de filtre, UtilAnalyse, Supprimé, Livré) — `FEN_ValeursDefaut.txt:207-225`.

---

## 3. Actions sur les appels de livraison

Toutes les écritures d'appels passent par la table de travail **TNEG100N** (clé société, dossier, clé, ligne, `DATHEU`) et
la procédure **`<gsDataLib>.NEG300NAV(soc 4, dossier 5, clé 1, ligne 4, dateheure 17, action 1)`**. Le mode **C (contrôle)
n'est jamais utilisé** : on appelle directement **V** (création) ou **S** (suppression). Le mode **A (solde) n'est pas
utilisé**. Il n'y a **pas de modification en place** : une modification = S de l'ancien appel + V d'un nouveau.

### 3.0 Ligne TNEG100N écrite pour une création (mode V)
Requête positionnelle `insert into tneg100n values (%1 … %56)` (`FEN_TableauBordEDI.txt:1783`, `:1865-1872` ;
`FEN_TraitementNonCouvert.txt:1521`, `:1566-1573`). Valeurs, la « ligne à la demande » (`dem`) étant relue dans NEG100
(`:1829-1838` / `:1522-1534`) :

| # | Colonne | Valeur |
|---|---|---|
| 1-3 | RSOC, RDOSS, DNDCLE | société, commande de la ligne à la demande (`AB0020.LADOSC/LACLDC`) |
| 4 | DNNLIG | **0** (création) |
| 5 | DATHEU | `DateHeureSys()` (17 car.) |
| 6-9 | DNCLIG, DNART, DNIND, DNDESA | de `dem` |
| 10 | DNQTEC | quantité de l'appel |
| 11-13 | DNQTUC, DNQTEL, DNQTEF | 0 |
| 14-16 | DNPUS, DNUV, DNTXCO | de `dem` (prix **de la ligne à la demande**, jamais celui de l'EDI) |
| 17 | DNMTHT | `(quantité / TNUM) × DNPUS`, ou DNPUS si TNUM = 0 |
| 18 | DNPXCE | de `dem` |
| 19 | DNLIGA | **`EDI100.EDNUMA`** (adresse de livraison EDI, pas celle de `dem`) |
| 20 | DNADRDO | 'N' |
| 21-26 | DNFJ, DNRS, DNRUE1, DNRUE2, DNPOST, DNVILL | de `dem` ; en saisie manuelle, ceux du client (AA0003) si `dem` n'a ni n° d'adresse ni adresse (`TraitementNonCouvert:1536-1550`) |
| 27-29 | DNCOMM, DNCOM2, DNCOM3 | de `dem` |
| 30 | DNDLIV | date de livraison (EDI, ou date de la réponse en manuel) |
| 31 | DNDATB | 0 |
| 32 | DNSTAT | '1' |
| 33 | DNAPPE | `<EDCOMMANDE>-<EDPOSTE numérique>` |
| 34 | DNDTAC | **= la date de livraison** (pas la date de commande EDI) |
| 35-37 | DNDEV, DNVERS, DNHYPO | de `dem` |
| 38 | DNLORI | **`dem.DNLORI`** : repose sur la convention « une ligne à la demande pointe sur elle-même » (`DNLORI = DNNLIG`, cf. `LignesCommandeDb2.Appels.cs:174`) |
| 39 | DNQTEO | 0 |
| 40-42 | DNGENF, DNCLIF, DNQMAX | de `dem` (maxi = celui de la ligne à la demande) |
| 43-44 | DNGEN, DNCLI | 0 |
| 45 | DNNORM | de `dem` |
| 46 | ANOCTRL | 0 |
| 47, 50 | DNOPT1, DNOPT4 | '' |
| 48, 49, 51 | DNOPT2, DNOPT3, DNOPT5 | de `dem` |
| 52 | DEMP | de `dem` |
| 53 | DNQTEA | 0 |
| 54 | **FRCCTR** | **'OOOOO'** : les 5 forçages de NEG300NAV sont activés (jour non travaillé 9, jour client 10, confirmation 13/14, date passée 23) |
| 55, 56 | DNPAY, DNPUNR | de `dem` |

Retour : `select dnnlig, anoctrl from tneg100n where … and datheu = ?` ; DNNLIG = n° de l'appel créé ; anomalie si
`DNNLIG = 0` ou `ANOCTRL ∉ {0, 1}` (libellé lu dans `Message.ini`). Puis `DELETE FROM tneg100n` de cette ligne.
Les variables `gsCodeErreur9/10/13/14/23` sont remplies mais jamais relues (code mort, la ligne est déjà forcée).

### 3.1 Créer automatiquement (bouton Analyse, `FEN_TableauBordEDI.txt:1603-1995`)
Périmètre : lignes de la grille (triée par `EDDATR`) en **AT ou NC**, **avec contrat**, **type 1**, de l'assistante saisie
(`:1639`), article **sans** `AOPT8 = 'O'` (`:1641-1655`, ces articles restent en NC pour traitement manuel).
Avant : toute date de livraison passée est remplacée **dans la grille** par demain (`:1633-1638`), sans contrôle de
calendrier ; c'est cette date qui part dans DNDLIV et EDDTLIVR.

1. **Couverture globale** (`InitStockEcheance` puis cumul chronologique, `:1664-1691`) : stock (+ surplus si famille
   01) − commandes + fabrications/achats. Si le cumul devient négatif **avant** d'ajouter l'appel :
   `UPDATE edi100 SET edstat = 'NC', edafab = 'O'` + message « Non couvert ».
2. **Couverture avec l'appel** inséré à sa date (`:1692-1778`) : si négatif → `UPDATE edi100 SET edstat = 'NC',
   edanomalie = 'Couvert partiellement' | 'A fabriquer', edafab = 'O' | ''` selon les OF disponibles (`InitStockOF`).
3. **Répartition par dossier** (`:1799-1814`) : dossiers AB0020 de l'article (`latype <> 'S'`) avec une ligne à la demande
   (`dem.dnstat = '3'`), disponibles = `min(stock + en-cours total − commandes total, stock + en-cours à date − commandes à
   date)` ; aucun dossier → `UPDATE edi100 SET edstat = 'NC', edafab = 'O'` + « Non couvert ou ligne à la demande non créée ».
4. Pour chaque dossier tant qu'il reste à appeler : quantité = min(disponible, reste) ; si > 0 :
   - `INSERT tneg100n` (§3.0) → `CALL NEG300NAV(…, '0000', DATHEU, 'V')` → lecture DNNLIG/ANOCTRL → `DELETE tneg100n` ;
   - `INSERT INTO edi105 (id, ledoss, ledcle, leligc = n° de l'appel, leligad = n° de la ligne à la demande, rsoc)`
     (`:1933-1938`) ;
   - `UPDATE edi100 SET edstat = 'VA', edqter = EDQTEC (quantité demandée), eddtlivr = date, eddatcs = maintenant,
     edanomalie = '', edafab = 'N', ederrpx = 'O' + edreponse = 'Prix incorrect'` si le prix EDI ≠ prix de `dem`
     (`ComparePrix` avec conversion TNUM), sinon `ederrpx = 'N', edreponse = ''` (`:1943-1954`).
5. Fin : rechargement de la grille et message récapitulatif (« Article : … Appel : … n ligne(s) de commande créée(s) »,
   « Non couvert »…).

Anomalie NEG300NAV : message « Problème pendant la création de l'appel » / libellé Message.ini + « L'analyse est
interrompue. » — mais le `SORTIR` ne sort que de la boucle des dossiers : l'analyse **continue** sur les lignes EDI
suivantes, la ligne TNEG100N n'est pas supprimée, les appels déjà créés pour cette ligne EDI restent (avec leurs EDI105) et
EDI100 reste en AT/NC.

### 3.2 Créer manuellement (`FEN_TraitementNonCouvert` mode 1, `:1519-1652`)
Pour chaque bloc et chaque réponse `j` (1 à 5) **changée** par rapport à l'ancienne valeur et active :
- quantité ≠ 0 : `INSERT tneg100n` (§3.0, quantité et date de la réponse, adresse du client si `dem` sans adresse) →
  `NEG300NAV 'V'` → lecture → `DELETE tneg100n` → `DELETE edi105 … leligc = n° créé` puis `INSERT edi105 (id, dossier,
  clé, n° créé, leligad = n° de la ligne à la demande)` ;
- puis (`:1699-1747`) `UPDATE edi100 SET edstat = 'VM'` (case Avec écart) ou `'VA'`, **`'AT'` si total des réponses = 0**,
  `edqter = total des réponses`, `eddatcs`, `edanomalie = ''`, `edreponse = <réponse>` (+ « Prix incorrect » si écart
  de prix), `ederrpx`, `edecart`, `edafab = 'N'` si VA/VM.
- Prix saisi différent : `Update_neg100` / `Update_AB001` (§4).
- Message : « n ligne(s) de commande créée(s) / modifiée(s) / supprimée(s) ».

### 3.3 Modifier (`FEN_TraitementNonCouvert` mode 2, `:1457-1690`)
Pour chaque réponse changée (quantité ou date) sur un appel existant (`COL_CacheDNNLIGj ≠ 0`) :
1. si la nouvelle quantité ≠ 0 : lecture des événements **PREP** de l'ancien appel (`EVE100 evcdc/evcdcc/evcdcl,
   evtype = 'PREP'`) puis `UPDATE eve100 SET evcdcl = 0 WHERE evlig IN (…)` pour les soustraire à la purge (`:1473-1506`) ;
2. `INSERT tneg100n` « de suppression » (presque vide) — inutile, NEG300NAV 'S' ne lit pas TNEG100N — puis
   **`CALL NEG300NAV(…, <n° appel>, DATHEU, 'S')`** (`:1507-1510`) : suppression de la ligne NEG100 et de ses textes,
   recrédit de la ligne à la demande, purge EVE100/EVE105 de la ligne, STOCK03 soumis. **Résultat non lu.**
3. `DELETE edi105 WHERE id AND ledoss AND ledcle AND leligc = <ancien n°>` (`:1511-1516`) ;
4. si la nouvelle quantité ≠ 0 : **création d'un nouvel appel** comme §3.2 (nouveau n° de ligne) ;
5. les événements PREP mis de côté devaient être rattachés au nouvel appel (`UPDATE eve100 SET evcdcl = <nouveau n°>`)
   — mais ce code est **dans la mauvaise branche** (§5, A3) : ils restent à `EVCDCL = 0` ;
6. pour les lignes « LIVREE » : `DELETE` puis `INSERT edi105 (…, leligc = n° de la ligne livrée, leligad = 0)` pour garder
   le lien des appels déjà livrés (`:1659-1673`) ;
7. `UPDATE edi100` comme §3.2 ; une ligne en AT validée sans changement passe aussi en VA/VM (`:1691-1697`).

Une réponse remise à 0 = suppression de cet appel (confirmation « Confirmez-vous la suppression ? »).

### 3.4 Supprimer (`FEN_TraitementNonCouvert` mode 4, message EDI de type 3)
Après « Confirmez-vous la suppression ? » (`:1407-1417`) :
1. `DELETE FROM edi105 WHERE rsoc AND id` (tous les liens) ;
2. pour chaque appel lié non livré : `NEG300NAV 'S'` (comme §3.3-2) ; les liens des lignes LIVREE sont réécrits (§3.3-6) ;
3. `UPDATE edi100 SET edstat = 'CM', edqter = 0, eddtlivr = 0, eddatcs, edanomalie = '', edreponse = 'Appel(s) NetPrint
   supprimé(s)', ederrpx` (`:1748-1775`).

### 3.5 Rattacher sans créer (`FEN_TraitementsCdeFerme`, §2.3)
Pas d'appel créé ni supprimé : EDI105 réécrit (`leligad = 0`) à partir des lignes NEG100 dont `DNAPPE = <commande>-<poste>`,
EDI100 passé en VA/VM.

### 3.6 Solder
**Aucune action de solde** dans TableauBordEDI (pas de mode 'A'). Le solde d'un appel EDI se fait ailleurs (navigateur).

### 3.7 Tableau récapitulatif

| Action | Où | NEG300NAV | TNEG100N | EDI105 | EDI100 | Autres |
|---|---|---|---|---|---|---|
| Création auto | BTN_Analyse | V, ligne 0000, FRCCTR 'OOOOO' | insert §3.0 / delete | insert (leligad = ligne à la demande) | VA (ou NC + edafab, edanomalie) ; edqter = qté demandée ; ederrpx/edreponse | — |
| Création manuelle | TraitementNonCouvert 1 | V | idem | delete + insert | VA/VM/AT ; edqter = Σ réponses | prix NEG100/AB001 si changé |
| Modification | TraitementNonCouvert 2 | S (ancien) puis V (nouveau) | insert « S » inutile + insert/delete V | delete ancien, insert nouveau ; LIVREE réécrits | VA/VM/AT | EVE100 PREP evcdcl → 0 (rattachement raté) |
| Suppression | TraitementNonCouvert 4 | S pour chaque appel | insert « S » inutile | delete tous ; LIVREE réécrits | CM, edqter 0, « Appel(s) NetPrint supprimé(s) » | — |
| Rattachement | TraitementsCdeFerme | — | — | delete tous + insert (leligad 0) | VA/VM, edqter = qté 1re date | — |
| Transformer ORDCHG → ORDER | menu | — | — | copie des liens de la version validée (cassé, §5) | edtypm 1, AT | — |
| Supprimer la ligne EDI | BTN_Suppression | — | — | — | SU | appels **non** touchés |

---

## 4. Autres traitements (hors appels)

| Traitement | Écritures |
|---|---|
| **Changement de prix** (`FEN_TraitementNonCouvert`, prix saisi ≠ prix affiché, `:1791-1797`) | `Update_neg100 :3881-3899` : `UPDATE neg100 SET dnpunr = P, dnpus = P × (100 − dntxre)/100, dnmtht = dnqtec × P / (1000 si DNUV = 'LM', 100 si 'LC', sinon 1)` sur **toutes** les lignes liées à la ligne EDI par EDI105 (livrées et facturées comprises) ; `Update_AB001 :3906-3923` : `UPDATE ab001 SET ccpxve = Σ dnmtht` des commandes concernées |
| **Transformer** (`FEN_TableauBordEDI.txt:3013-3050`) | `UPDATE edi100 SET edtypm = '1', edstat = 'AT'` puis copie des EDI105 de la dernière version VA/VM/CO/CM de la même commande/poste (requête cassée, §5) |
| **Rafraîchir** | EDI100 seulement (§2.1.4) |
| **Supprimer** une ligne EDI | `edstat = 'SU'` |
| **Changement d'assistante** | `edinit` |
| **Confirmation / réémission** | AA00082 'ED' (compteur), fichier ORDRSP sur l'IFS, EDI100 CO/CM + eddatc/eddatcs (confirmation seulement) |
| **Commande ferme / appel sans Analyse** | EDI105 (delete/insert), EDI100 VA/VM, edreponse, edafab, edqter, eddtlivr, ederrpx, edecart |
| **Événements PREP** | EVE100 (insert/update/delete), EVE105 (delete/insert), SPF010.ACTCOM (±1) |
| **Textes types** | fichiers RTF sur le poste |
| **Valeurs par défaut** | `TableauBordEDI.ini` du poste |
| **Éditions** | aucune (export .xlsx local) |

---

## 5. Anomalies et fragilités

Les points déjà listés dans la fiche `module-devis-ventes\fiches\TableauBordEDI.md` (compteur ORDRSP, modification sans
transaction, prix avec LM/LC en dur, mot de passe en clair, ANOCTRL 1…) ne sont que rappelés.

**Appels**
- **A1 [nouveau]** Fausse interruption de l'Analyse : « L'analyse est interrompue » mais `SORTIR` ne quitte que la boucle
  des dossiers (`FEN_TableauBordEDI.txt:1894`, `:1922`) ; la boucle des lignes EDI continue. La ligne TNEG100N en erreur
  n'est pas supprimée (le `DELETE` est après, `:1926`).
- **A2 [nouveau]** Variables non remises à zéro : `DNNLIGTNEG100N` et `NumLigne` gardent la valeur de l'appel précédent si
  la relecture TNEG100N ne rend rien (`:1878-1888` ; `FEN_TraitementNonCouvert.txt:1589-1599`) → contrôle « DNNLIG = 0 »
  trompé et lien EDI105 vers **le mauvais appel**.
- **A3 [nouveau]** Événements PREP perdus en modification : le rattachement `UPDATE eve100 SET evcdcl = <nouveau n°>` est
  dans la branche « réponse inchangée / ligne LIVREE » (`FEN_TraitementNonCouvert.txt:1674-1683`, indentation vérifiée)
  au lieu de suivre la création du nouvel appel ; `sEvtPREP` est remis à "" à chaque tour (`:1478`). Les PREP restent à
  `EVCDCL = 0`, invisibles de l'OPR. De plus `UPDATE eve100 SET evcdcl = 0 WHERE evlig IN (…)` sans `rsoc` (`:1499`).
- **A4 [nouveau]** Ligne TNEG100N « de suppression » écrite avec `ChaineSql` encore vide au premier passage (affectée
  `:1521`, utilisée `:1464`) et `DateHeure` non encore calculée (affectée `:1520`) : l'INSERT échoue ou réutilise le DATHEU
  précédent ; résultat ignoré (`:1470-1472`), jamais supprimée. Sans effet sur NEG300NAV 'S' (qui ne lit pas TNEG100N) mais
  laisse des lignes orphelines.
- **A5** Résultat de `NEG300NAV 'S'` non lu (`:1508-1510`) ; NEG300NAV refuse **silencieusement** la suppression d'une ligne
  soldée/livrée/facturée (SpSup) alors que l'écran supprime le lien EDI105 et crée le nouvel appel → **doublon** possible
  (atténué : l'écran bloque les appels livrés ou en OPR, `:2421-2445`, mais pas une ligne soldée à la main).
- **A6** Aucune transaction : S, DELETE EDI105, V, INSERT EDI105, UPDATE EDI100 sont indépendants (création auto
  `:1873-1954`, manuelle `:1464-1650`). Un échec au milieu laisse appel sans lien, lien sans appel ou EDI100 incohérent.
- **A7 [nouveau]** Couverture partielle silencieuse : si la somme des disponibles des dossiers < quantité demandée, le reste
  n'est pas créé mais EDI100 passe **VA avec `edqter` = quantité demandée** (`:1943`, exécuté à chaque dossier).
- **A8 [nouveau]** Tous les forçages NEG300NAV sont activés (`FRCCTR = 'OOOOO'`, `:1872`, `TraitementNonCouvert:1573`) :
  en Analyse, aucun contrôle de jour non travaillé, de jour de livraison client ni de date passée ; et la date passée est
  remplacée par J+1 sans regarder le calendrier (`:1633-1638`).
- **A9 [nouveau]** `DNDTAC` (date d'appel client) = date de livraison au lieu de `EDDTCDE` ; `DNLIGA` = `EDNUMA` alors que
  l'adresse texte vient de la ligne à la demande (ou du client) — adresse n° et adresse texte peuvent diverger.
- **A10 [nouveau]** Montant envoyé `(qté / TNUM) × prix` : pour une unité « Le tout » (TNUM = 999999999) le montant de
  l'appel est ≈ 0 ; pour TNUM = 0 il vaut le prix unitaire.
- **A11** `DNLORI` copié de la ligne à la demande : correct seulement si la ligne à la demande a `DNLORI = DNNLIG`.

**Autres écritures**
- **B1** Prix forcé sur **toutes** les lignes liées par EDI105, y compris livrées/facturées, sans historique NEG100E,
  `DNMTHT` sur le prix non remisé et diviseur LM/LC en dur au lieu de TNUM (`FEN_TraitementNonCouvert.txt:3889-3893`).
- **B2 [nouveau]** « Transformer » : guillemet manquant après `edind` (`FEN_TableauBordEDI.txt:3033`) → requête toujours
  invalide, erreur avalée : les liens EDI105 ne sont **jamais** hérités, alors que EDI100 a déjà été passé en type 1 / AT.
- **B3 [nouveau]** Doublon commande/poste jamais détecté : `select from edi100` sans colonne (`:3555`).
- **B4 [nouveau]** Rafraîchir cherche l'article par la **référence imprimée seule** (`:3456`, `:3464`, `:3470`), sans
  le client : une même réf. chez deux clients donne le premier trouvé.
- **B5 [nouveau]** Union « non attribuées » sans aucun filtre (`:2282-2294`) : toutes les lignes `edinit = ''` de tous
  statuts et toutes dates.
- **B6 [nouveau]** `EDQTER` / `EDDTLIVR` de `FEN_TraitementsCdeFerme` = quantité des seules lignes à la **première** date
  (`ProcéduresGlobales.txt:96-105`) : réponse sous-estimée quand l'appel est livré en plusieurs fois.
- **B7 [nouveau]** `FEN_TraitementsCdeFerme` supprime tous les EDI105 puis réinsère une ligne par ligne de grille : un appel
  livré en plusieurs BL produit plusieurs liens identiques (`:663-674`, `:1076-1104`) ; hauteur de ligne appliquée à la
  dernière ligne de la grille au lieu de la ligne traitée (`:732`).
- **B8** Compteur ORDRSP lu puis incrémenté sans verrou (`FEN_Confirmation.txt:819-840`) ; `EVLIG = MAX + 1`
  (`FEN_AjoutEvtPREP.txt:363-372`) : collisions possibles à deux postes.
- **B9 [nouveau]** `FEN_ConsEvtPREP` filtre sur `evcdc` seul (`:370`) : affiche les PREP de toutes les lignes et clés de la
  commande pour l'article ; `EVTYPE` mis en dur à 'PREP' alors que le type est lu dans DOS030 (`FEN_AjoutEvtPREP.txt:374`).

**Transverse**
- SQL construit par concaténation partout ; plusieurs saisies non échappées (article, réf. imprimé `:2274-2277`, code
  assistante `FEN_ChangementAssistante.txt:79`, `FEN_ConsEvtPREP`).
- Erreurs SQL affichées puis ignorées (`Info("Erreur SQL…")` et on continue).
- Paramètres par poste (fichiers .ini, textes types RTF locaux, Message.ini à côté de l'exe).
- Les liens EDI105 de la grille sont agrégés par commande/poste (toutes versions), mais écrits par ID : deux versions
  d'une même ligne EDI comptent les mêmes appels.

---

## 6. Proposition de découpage en lots

Principe : **aucun appel IBM i** (pas de TNEG100N ni de NEG300NAV) ; tout ce qui crée, modifie ou supprime un appel passe
par `IAppelsLivraison` avec `CanalAppel.Edi` (`NouvelAsync`, `EnregistrerAsync`, `SupprimerAsync`), qui fait déjà les
contrôles CTL520, le recrédit de l'origine, le montant AB001 et refuse les autres canaux sur un appel EDI
(`AppelEdiAsync` sur EDI105). Il faut seulement que l'écriture **EDI105 + EDI100** se fasse dans la **même transaction**
que l'appel (à prévoir : un point d'extension « après écriture » ou un paramètre de transaction partagée dans le moteur,
plutôt qu'un second appel non transactionnel). La **modification se fait en place** (même n° de ligne) : plus de
suppression/recréation, donc plus de souci de PREP (A3) ni de doublon (A5).

| Lot | Contenu | Appuis existants | Écrit |
|---|---|---|---|
| **1. Tableau de bord (lecture)** | page `/ventes/edi` : critères (§1), grille EDI100 avec compteurs livrés, couleurs, fiche d'une ligne EDI avec ses appels liés (EDI105 ⋈ NEG100) et ses BL ; filtres mémorisés par utilisateur (pas par poste) | requêtes de PageDisponibilite pour les livraisons | rien |
| **2. Traiter un appel à la main** (FEN_TraitementNonCouvert) | grille stock/échéance par dossier (réutiliser `IDisponibiliteArticles`), réponses quantité + date par bloc (sans limite à 5), création / modification en place / suppression par `IAppelsLivraison` canal Edi ; EDI105 et EDI100 (VA/VM/AT/CM, edqter, edreponse, edecart, ederrpx) dans la transaction ; contrôles bloquants (stock négatif, dates croissantes, date passée) et avertissements forçables (emballage, jour client, jour non travaillé) au lieu de `FRCCTR = 'OOOOO'` | `IAppelsLivraison`, `SaisieInvalideException` (Forcable) | NEG100 (moteur), EDI105, EDI100 |
| **3. Analyse automatique** | même calcul de couverture et répartition par dossier, en service testable ; une transaction par ligne EDI (tout ou rien) ; rapport ligne par ligne au lieu d'un `Info` ; couverture partielle = NC « Couvert partiellement » (à valider, Q7) | lot 2 | idem + EDI100 NC/edafab/edanomalie |
| **4. Confirmation ORDRSP** | génération du fichier EDIFACT (service Socle Documents ou dépôt fichier), compteur par le service Compteurs du Noyau, CO/CM | Noyau compteurs | AA00082 'ED' (ou compteur Noyau), EDI100 |
| **5. Rafraîchir / Transformer / Supprimer / Changer d'assistante** | recontrôle d'une ligne (avec article par réf. imprimée **et client**), transformation ORDCHG → ORDER avec héritage EDI105 corrigé, statut SU, réaffectation | — | EDI100, EDI105 |
| **6. Rattachement sans Analyse** (FEN_TraitementsCdeFerme + FEN_Reponse) | rattacher les lignes NEG100 `DNAPPE = commande-poste` à la ligne EDI, réponse, À fabriquer, écart ; réponse = toutes les dates (corrige B6) ; textes types en base | lot 1 | EDI105, EDI100 |
| **7. Changement de prix** | si gardé (Q6) : par `ReporterPrixAsync` (prix de l'origine reporté sur les appels ni soldés ni facturés) et non plus en écrivant toutes les lignes liées | `IAppelsLivraison.ReporterPrixAsync` | NEG100 (moteur), AB001 |
| **8. Éditions** | « À fabriquer » et « Commandes fermes » en grille + export Excel | — | rien |
| **9. Événements PREP** | consultation / ajout / suppression des PREP d'un appel par les événements du Noyau (déjà utilisés par PageDisponibilite) | `NetPrint.Noyau.Evenements` | EVE100, EVE105, SPF010.ACTCOM |

Ordre conseillé : 1 → 2 → 3 (le cœur : créer/modifier les appels) → 4 (sans confirmation, le client n'a pas de réponse)
→ 5 → 6 → 7 → 8 → 9. Les lots 1 et 2 font une seule demande de fusion s'ils touchent les mêmes fichiers.

Points du moteur à vérifier avant le lot 2 :
- `EnregistrerAsync` canal Edi doit accepter l'adresse `EDNUMA` (ou faut-il garder celle de l'origine ? Q9) et un n°
  d'appel imposé `commande-poste` ;
- la suppression d'un appel par le moteur purge EVE100/EVE105 de la ligne (`LignesCommandeDb2.Saisie.cs:601-605`) : sans
  objet si la modification est en place, à garder pour la suppression (comme NEG300NAV) ;
- l'arrondi au conditionnement du moteur doit rester un avertissement (comme ici) et non une correction silencieuse.

---

### Écarts retenus au lot 1 (lecture)
- Lignes non attribuées (`EDINIT` vide) ajoutées à celles de l'assistante **avec les mêmes critères** (B5).
- Versions d'une même commande / poste regroupées par **client NetPrint** (identifiant EDI si le client n'est pas trouvé)
  et non par `EDIDENTC` : Dior envoie sous deux identifiants (552065187 et 3013489010009), 16 commandes / postes en société 8.
- Lignes livrées écartées dans la requête, avant le garde-fou de 10 000 lignes, qui garde les **plus récentes**.
- « Confirmée au » sans date de début : les lignes jamais confirmées (`EDDATC` = 0001-01-01) n'en font plus partie.
- Lignes « au n° d'appel non rattachées » : celles du même client, présentes dans aucun EDI105.
- Représentant imposé : seulement les lignes de ses clients.
- À vérifier au lot 6 : `DNAPPE` fait 15 caractères et `EDCOMMANDE` 20 ; un n° d'appel `commande-poste` plus long que
  15 caractères ne peut pas être retrouvé (aucun cas sur NP11F, commandes de 10 caractères). Voir comment le RPG le tronque.

### Écarts retenus au lot 2 (répondre à un appel, FEN_TraitementNonCouvert)
- Modification **en place** (même n° de ligne, événements PREP gardés) au lieu de « supprimer puis recréer » (A3, A5).
- Contrôles de NEG300NAV (jour non travaillé, jours de livraison du client, date passée) : **avertissements** à accepter
  (ceux du moteur des appels), plus de forçage `FRCCTR = 'OOOOO'` (A8).
- Adresse de l'appel = **n° d'adresse EDI** (EDNUMA, adresse texte vidée) ; sans n° EDI, celle de la ligne à la demande (A9).
  Date d'appel client (DNDTAC) = date de la commande EDI, et non la date de livraison.
- Toutes les réponses sont contrôlées par le moteur **avant** d'écrire la première ; chaque appel est écrit **avec son lien
  EDI105 dans sa transaction** (plus d'appel sans lien ni de lien sans appel, A2, A6) ; EDI100 (statut, quantité et date
  répondues, réponse, écart) écrit à la fin, recalculé sur les appels rattachés.
- Suppression d'un appel (réponse vidée, appel retiré, message de suppression) : **toujours confirmée** (décision 10).
- Blocs limités aux commandes **du client** de la ligne EDI, indice de l'article comparé.
- Dates d'un bloc : distinctes, l'ordre de saisie n'importe plus (réponses triées).
- Stock négatif (ControleStock) : bloquant seulement si la réponse crée ou aggrave le déficit (un déficit déjà présent ne
  bloque plus une réponse qui ne l'aggrave pas). Confirmé par David le 25/11 : reste un refus, jamais un avertissement.
- Tables EDI100 et EDI105 journalisées (`db/db2/20261124-1900_journalisation_edi.sql`).

### Écarts retenus au lot 3 (Analyse automatique, BTN_Analyse)
- Date de livraison passée : **prochain jour travaillé** du calendrier D200F (le WinDev mettait demain, sans calendrier).
- **Aucun forçage** : un avertissement du moteur ou de l'écran (jour de livraison du client, emballage, dépassement du reste à
  appeler…) ou un refus laisse la ligne **à traiter à la main** ; rien n'est écrit pour elle, le rapport dit pourquoi.
- Même chemin d'écriture que le lot 2 : toutes les réponses d'une ligne contrôlées avant la première écriture, un appel et
  son lien EDI105 par transaction (A1, A2, A6 corrigés : plus d'« analyse interrompue » qui continue, plus de lien vers le
  mauvais appel).
- Couverture partielle (Q7, à valider par David) : la partie couverte est créée, la ligne reste **NC « Couvert
  partiellement »**, à fabriquer, avec la quantité répondue = quantité créée (le WinDev passait en VA avec la quantité
  demandée, A7).
- Répartition dans l'ordre des OF, au disponible **du lot** (toutes les commandes servies par l'OF) : stock du lot
  (dépôts surplus seulement pour la famille 01, comme le WinDev), lignes ouvertes, reste à fabriquer ; disponible = **plus bas
  cumul à partir de la date de livraison** (le WinDev prenait min(cumul total, cumul à la date) et ne voyait pas un creux
  avant la prochaine fabrication). Parts arrondies au multiple inférieur de l'emballage quand la demande en est un. Une ligne
  de commande servie par deux OF compte dans les deux lots (prudent). La couverture « globale » du WinDev
  (InitStockEcheance, achats fournisseur) n'est pas reprise à part ; la distinction « À fabriquer » / « Couvert
  partiellement » (InitStockOF) non plus : à valider avec David.
- Sans disponible : NC « Non couvert », à fabriquer ; la ligne n'est pas réécrite si elle l'est déjà.
- Pas de doublon : lignes qui ont déjà des appels rattachés (à n'importe quelle version du message) ou des lignes de
  commande au n° d'appel non rattachées, articles AOPT8 = 'O' : laissés au traitement à la main. Appels rattachés entre la
  préparation et l'écriture (autre poste) : ligne ignorée.
- Date passée sans calendrier D200F : à traiter à la main (pas de repli sur demain).
- Erreur technique sur une ligne : signalée dans le rapport, l'analyse continue.
- « Prix incorrect » (EDERRPX) : calculé depuis le lot 7 (voir ses écarts).

### Écarts retenus au lot 4 (Confirmation / réémission ORDRSP, FEN_Confirmation)
- Message ORDRSP **identique** à celui du WinDev, segment pour segment (test sur le fichier Dior
  `ordrsp-DIOR-20251118-13481676.edi` de l'AS400 de test), y compris l'indicateur d'essai « 1 » de l'UNB, le n° de message
  reçu (EDIDMSG) repris dans UNH, l'adresse découpée en éléments de 35 caractères et la réponse en éléments de 70.
- Caractères réservés (`? ' + :`) **échappés partout** ; le WinDev ne le faisait pas dans RFF+ON, NAD et pour « : » dans la
  réponse, et remplaçait l'apostrophe des adresses par « ? » (qui mange la lettre suivante chez le client).
- Fichier en ISO 8859-1 (UNOC), fins de segment CR LF, dans `<PECHEM400>/ordrsp` par le partage de l'AS400
  (`\\<hôte>\home\EDI-PPG\ordrsp`, hôte = `Edi:HoteIfs`, sinon celui de la chaîne Db2 ; `Edi:DossierOrdrsp` le remplace
  pour les essais). Écrit sous un nom provisoire `.part` puis renommé : le script PHP (`EDIFTP_connect.php`, qui prend les
  `.edi` / `.txt` du dossier et les range dans `envoyes`) ne voit jamais un fichier partiel.
- Nom du WinDev `ordrsp-<client>-<AAAAMMJJ>-<HHMMSScc>.edi` (le script l'envoie tel quel au client ; client = mot
  directeur, sinon identifiant EDI) ; s'il est déjà pris (en attente, provisoire ou dans `envoyes`), centième suivante (le
  WinDev supprimait puis réécrivait le fichier). Un fichier n'est jamais écrasé.
- Texte remis au jeu UNOC avant l'échappement (apostrophes et guillemets typographiques, tirets, œ, €, tabulations…) :
  aucun caractère ne devient « ? » à l'écriture. Morceaux de 35 / 70 caractères non rognés, comme le WinDev.
- Compteur AA00082 « ED », statut CO/CM + EDDATC/EDDATCS et fichier provisoire dans **une transaction** (B8 corrigé) : un
  échec du dépôt annule le statut et le n° ; une ligne déjà confirmée par un autre poste est refusée sans consommer de n°.
  Dossier de dépôt vérifié avant la transaction (un partage injoignable ne bloque pas le compteur).
- Erreur au retour du commit (validation incertaine) ou arrêt entre la validation et le renommage : le fichier provisoire
  est gardé et signalé dans le rapport (fichiers `.part` de plus de 5 minutes), à vérifier.
- Ligne sans ligne NetPrint rattachée : pas proposée, et refusée (le WinDev envoyait un ORDRSP sans LIN).
- Lignes proposées comme le WinDev : confirmation des VA/VM, réémission des CO/CM hors type 3 et hors livrées ; aucune
  cochée au départ (« Tout cocher ») ; rapport ligne par ligne. Droit : modification des commandes (DOS500C), comme le lot 2.

### Écarts retenus au lot 5 (Rafraîchir, Transformer, Supprimer, Changer d'assistante)
- **Rafraîchir** : mêmes contrôles et même ordre que `Rafraichir()`, sur des lignes cochées (plusieurs à la fois) ou depuis la
  fiche. Corrigés : article par la référence imprimée **du client d'abord** (B4 : `SPF010.AGEN/ACLI`), puis actif, remplacé,
  clôturé ; doublon de commande / poste recherché pour de vrai (B3), comme le décodeur PHP : une « nouvelle commande »
  **reçue avant** pour le même client (la plus ancienne n'est pas en doublon), hors lignes supprimées et hors version dont
  la ligne a repris les liens (ORDCHG transformé) ; « Ligne de commande déjà créée » seulement pour un appel au n° « commande-poste » **rattaché à aucune
  ligne EDI** non supprimée (sinon une ligne non couverte qui a déjà ses appels passait en anomalie) ; « Jour non travaillé » seulement si
  le calendrier D200F a le jour (le WinDev le signalait aussi sans calendrier). Écriture refusée si la ligne a changé de
  statut entre-temps.
- **Transformer** (fiche de la ligne, ORDCHG en attente ou en anomalie) : type 1, en attente, et liens EDI105 de la dernière
  version validée (VA/VM/CO/CM) de la même commande / poste / article **du même client** recopiés **sur cette ligne**, anomalie vidée (B2 :
  le WinDev avait une requête invalide, et dans le mauvais sens), sans doublon de lien, dans une transaction.
- **Supprimer** (AN/AT/NC/NR) : statut SU d'abord (à condition que la ligne n'ait pas changé entre-temps), date de statut
  mise à jour. Décision 10 : si des appels NetPrint ont été créés pour ces lignes, question « Supprimer aussi ces appels ? »
  (oui : avec ; non : seconde question « sans les appels ? », dont l'abandon annule tout). Ne sont supprimés (moteur des
  appels, canal EDI, lien EDI105 retiré dans la même transaction) que les appels ni soldés, ni livrés, ni en OPR, et
  **rattachés à cette seule ligne EDI** : les liens d'une version validée sont recopiés sur les ORDCHG (décodeur PHP) et
  par Transformer, ces appels-là appartiennent aussi à la commande validée et restent (le rapport les compte). Un simple
  rattachement de commande ferme (sans ligne « à la demande ») n'est jamais supprimé. Un échec au milieu est signalé.- **Changer d'assistante** : code contrôlé dans AI00F (`ACFAB = 'O'`) comme le WinDev, puis EDINIT des lignes cochées.
- Droit : modification des commandes (DOS500C), comme les lots 2 à 4.
### Écarts retenus au lot 6 (rattachement sans Analyse, FEN_TraitementsCdeFerme + FEN_Reponse)
- Dans la fiche de la ligne EDI : pour une **commande ferme** toujours, pour un **appel** seulement s'il reste des lignes au
  n° d'appel non rattachées (appels saisis hors du tableau de bord) ; lignes en attente, validées ou confirmées, hors
  message de suppression (comme le double-clic du WinDev). Pas de mode « Utilisation Analyse » par poste : la réponse aux
  appels (lot 2) et le rattachement coexistent.
- Lignes proposées : déjà rattachées à cette ligne EDI, puis lignes **de l'article** du client portant le n° d'appel et
  rattachées à aucune ligne EDI ; toutes cochées au départ (le WinDev les prenait toutes). N° d'appel coupé aux 15
  caractères de DNAPPE (la fiche ne trouvait rien pour une commande longue).
- Liens réécrits **ligne à ligne** dans une transaction (le WinDev effaçait tout puis réinsérait une ligne par ligne de
  grille : B7) ; les liens gardés conservent leur ligne « à la demande » ; une ligne prise entre-temps par une autre ligne
  EDI est refusée ; statut écrit sous condition du statut lu.
- Quantité et date répondues = **toutes** les lignes rattachées (livrée si soldée, sinon commandée) et la première date
  (B6 : le WinDev ne comptait que la première date). Écart = total ou première date différents de la demande : « Avec
  écart » proposé, modifiable, et alors la réponse est exigée ; statut VM avec écart, sinon VA (comme lots 2 et 4).
- Non repris : la grille stock / échéance de l'article (la fiche montre les lignes et leurs BL), les textes types RTF du
  poste (FEN_TexteType). « Prix incorrect » : ajouté au lot 7.
- Revue du lot 6 (corrigé après fusion) :
  - « appel créé par l'EDI » = lien EDI105 **avec** ligne « à la demande » (LELIGAD <> 0) : une ligne saisie dans le
    navigateur puis seulement rattachée reste modifiable hors EDI (moteur des appels), n'est jamais supprimée par
    « Supprimer » (lot 5) ni modifiée par la réponse aux appels (lot 2) ;
  - les appels créés par l'EDI sont affichés mais jamais détachés d'ici ; seules les lignes affichées peuvent être
    détachées, et une ligne cochée qui a disparu entre-temps fait relire ;
  - **écart imposé** : si le total ou la première date diffèrent de la demande, la ligne part en VM avec écart et la
    réponse est exigée (le WinDev passait en VM dès que FEN_Reponse voyait l'écart) ;
  - les liens d'une ligne EDI supprimée (SU) ne bloquent plus les lignes (rattachement, lignes « non rattachées » de la
    fiche) ; l'ORDRSP compte une seule fois une ligne liée deux fois ;
  - refusé : ligne livrée (le double-clic du WinDev l'ignorait), n° d'appel de plus de 15 caractères (il ne distingue plus
    les postes) ; sur une ligne confirmée, « Rattacher et valider » attend une modification (elle repasse en VA/VM) ;
  - **stock négatif** (`CumulNeg` grisait Valider) : repris (David, 26/11 : « comme le programme WinDev »), voir les
    décisions du 26/11.

### Écarts retenus au lot 7 (changement de prix, « Prix incorrect »)
- **« Prix incorrect »** (EDERRPX) calculé comme ComparePrix : même prix et même unité, sinon prix EDI ramené à l'unité
  NetPrint par les TNUM (AA00083 « UV ») et **arrondi aux 2 décimales** des prix (le WinDev comparait des réels : 12,35 le
  mille contre 1,24 le cent restait signalé à jamais) ; une unité EDI sans TNUM (« PC » sur NP11F) ou un prix EDI absent
  donnent un prix différent, comme le WinDev.
- Prix comparé : prix net (DNPUS) des **lignes rattachées** à la ligne EDI (EDI105) après l'écriture, c'est-à-dire le prix
  réellement commandé. Un appel porte le prix de sa ligne « à la demande » ; un appel resté à l'ancien prix (facturé, soldé,
  report refusé) garde la ligne signalée. Le WinDev comparait le prix de la ligne « à la demande » au moment de créer un
  appel. Pas d'appel ou message de suppression : EDERRPX = N, comme le WinDev. Le bloc affiche en rouge le prix « à la
  demande » différent avant toute réponse.
- Commande ferme (rattachement sans Analyse) : **nouveau**, EDERRPX et la mention sont écrits ; FEN_TraitementsCdeFerme ne
  faisait que colorer le prix en rouge.
- Mention « Prix incorrect » en dernière ligne de la réponse au client (transmise dans l'ORDRSP comme le [RC] du WinDev,
  sauts de ligne enregistrés en LF), une seule fois ; **retirée** quand le prix redevient bon, y compris au milieu d'une ligne
  écrite par le WinDev (qui ne la retirait jamais). La zone de réponse l'affiche sans la mention ; une réponse qui ne tient
  pas dans les 200 caractères avec la mention est refusée (185 au plus quand elle s'ajoute).
- **Changement de prix** (décision 6) : « Modifier le prix… » sur le bloc ouvre la ligne « à la demande » dans la fenêtre de
  ligne de la saisie de commande (mêmes contrôles, journal NEG100E et total de la commande que la saisie), qui propose ensuite
  le report sur **tous** ses appels ni soldés ni facturés (ReporterPrixAsync, NEG520B), y compris ceux d'autres lignes EDI.
  Le WinDev (Update_neg100 / Update_AB001, B1) écrivait le prix saisi sur toutes les lignes liées à la ligne EDI, même
  livrées ou facturées, sans toucher la ligne « à la demande », avec un montant calculé sur le prix non remisé et LM/LC en dur.
  La fenêtre de ligne permet aussi de changer le reste de la ligne « à la demande » (comme depuis la commande).
- Après le changement de prix, « Prix incorrect » est recalculé sur les lignes rattachées : indicateur et mention seulement,
  **sans changer le statut** (refusé si le statut ou l'indicateur ont changé entre-temps sur un autre poste ; les réponses en
  cours de saisie sont gardées) (une ligne confirmée le reste ; le WinDev gardait l'indicateur d'avant le changement).
  Si le prix a changé sur une ligne confirmée, la réémission de l'ORDRSP reste à faire par l'assistante.
- Commande ferme (rattachement sans Analyse) : pas de changement de prix ici (pas de ligne « à la demande ») ; le prix des
  lignes se corrige dans la commande.

### Écarts retenus au lot 8 (éditions À fabriquer / Commandes fermes)
- Page `/ventes/edi/editions` (liens « Édition À fabriquer » / « Édition Cdes fermes » du tableau de bord, ouverte avec son
  client et son assistante) : grille regroupée par n° produit avec une ligne de total, mêmes colonnes que le tableur WinDev
  (n° de commande EDI cliquable vers la fiche) ; export Excel par le clic droit commun à toutes les grilles, au lieu du
  tableur enregistré en .xlsx. Période de réception (par défaut le jour) et assistante obligatoires, assistante contrôlée
  dans AI00F, comme le WinDev ; garde-fou de 10 000 lignes.
- **À fabriquer** : les deux modes du WinDev réunis (Analyse : à fabriquer et NC / CM / VM, ou NR ; sans Analyse : à
  fabriquer et VA / VM / CO / CM), la réponse aux appels et le rattachement coexistant ; appels dont aucune ligne
  rattachée (toutes versions) n'est soldée ; quantité à fabriquer = demandée − répondue, **jamais négative** ; un message
  reçu plusieurs fois à l'identique ne compte qu'une fois (SELECT DISTINCT du WinDev, sur les colonnes affichées).
- **Commandes fermes** : sans contrat, en attente ou en anomalie ; total de la quantité demandée. Comme le WinDev, chaque
  version (ORDERS, ORDCHG) d'un même poste est comptée ; les **messages de suppression sont écartés** (David, 25/11 ; le
  WinDev les comptait).
- Grille sans virtualisation (au plus 10 000 lignes, avec ses totaux) : l'édition est bornée par l'assistante et la période.

### Écarts retenus au lot 9 (événements PREP, articles AOPT8, affectations LATYPE S)
- **Événements PREP** : 💬 sur chaque appel existant de la réponse à l'appel ouvre ses événements de ligne de commande, ceux
  du Noyau (déjà utilisés par la disponibilité articles) : liste, création, modification, suppression, rappel, agenda,
  profils prévenus, en lecture sans le droit de modifier les commandes. Types proposés : ceux « apparaît ligne cde » de
  DOS030 (PREP, 9014, 9110 en société 8), **PREP présélectionné** (l'observation de préparation de l'OPR ne lit que lui).
  Écarts avec FEN_ConsEvtPREP / FEN_AjoutEvtPREP : événements **de la ligne d'appel** (le WinDev listait ceux de toute la
  commande pour l'article, B9 ; les PREP de commande sans n° de ligne, 17 en société 29, ne sont plus montrés ici) ; type
  choisi réellement écrit (le WinDev écrivait « PREP » en dur) ; n° d'événement sans collision (MAX + 1 du WinDev) ;
  événement « affiché dans le navigateur » (EVNAVI = O, comme le WinDev qui prenait le TEAAUT d'un autre type, 9120) et compté
  dans la ligne (DNCCOM, comme les commentaires du navigateur) ; SPF010.ACTCOM n'est plus incrémenté. Les PREP d'un appel
  modifié restent (modification en place, A3 corrigé) ; supprimés avec l'appel (moteur des lignes). À noter : les PREP
  écrits par le WinDev n'étaient pas comptés dans DNCCOM ; en supprimer un ici décompte la ligne (compteur du Noyau en ±1).
  Pas de 💬 sur les autres appels rattachés hors blocs ni pour un message de suppression.
- **Articles AOPT8 = 'O'** (traitement à la main, jamais par l'Analyse) : les affectations LATYPE = 'S' de l'article sont
  reprises dans les blocs comme le WinDev (:2552-2757) : une affectation sans commande destinataire ou dont le lot est
  vide (AL00F, PLQENT − PLQSOR) est ignorée ; sinon sa quantité quitte le stock du **premier** bloc de l'OF source (surplus
  d'abord) et entre, cumulée par commande, dans le premier bloc de la commande destinataire, en ligne « Affectation » datée
  du jour (après les mouvements du jour) ; cumuls et contrôle de stock (bloquant) en tiennent compte. Comme le WinDev, un OF
  qui sert plusieurs commandes ne perd le stock affecté que dans son premier bloc. Écarts :
  - commande destinataire d'un **autre client** (non affichée, les blocs sont ceux du client de la ligne EDI) : le stock
    quitte quand même la source, si la commande a une ligne « à la demande » de l'article (le WinDev, qui montrait tous les
    clients, la retirait aussi) ;
  - surplus d'un lot décompté une seule fois pour plusieurs affectations ; sans dépôt surplus déclaré, les affectations
    sont appliquées (le SQL du WinDev échouait) ;
  - affectations soldées (LASOLD = 'O') **comptées**, comme le WinDev (David, 26/11 : une affectation est toujours soldée,
    c'est une réservation du stock du lot, qui ne peut pas être pris deux fois).

### Bilan de la reprise (lots 1 à 9)
Repris : tableau de bord et fiche, réponse aux appels, Analyse, confirmation ORDRSP, Rafraîchir / Transformer / Supprimer /
Changer d'assistante, rattachement sans Analyse, prix, éditions, événements PREP et affectations. Non repris : les textes
types RTF personnels du poste (FEN_TexteType) ; la grille stock / échéance dans le rattachement des commandes fermes ; le
lien vers Historiquedossiers.exe (remplacé par le lien vers la commande) ; le menu Paramétrage (FEN_Paramétrage, non
fourni).

### Décisions du 26/11
- **Affectations LATYPE = 'S'** : comptées même soldées (le filtre LASOLD du lot 9 est retiré), comme le WinDev.
- **Rattachement sans Analyse bloqué par un stock négatif** (CumulNeg de FEN_TraitementsCdeFerme, procédure globale
  InitStockEcheance) : stock AK00F du type de stock STO005.PSTSP1 sur les dépôts EDI005 hors surplus, plus les restes à
  fabriquer des OF (AB0020 non soldés, affectations comprises) et des commandes fournisseurs (A1002 non soldées), moins les
  restes à livrer des lignes de commande ouvertes (NEG100 statut 1, tous clients), par date (entrées avant sorties d'un même
  jour) ; si le cumul passe sous zéro après un mouvement, « Rattacher et valider » est grisé avec le premier jour en déficit,
  et le service refuse l'enregistrement. Comme le WinDev, le stock seul n'est pas contrôlé. Écarts : mouvements sans date
  placés en premier (le tri du WinDev les mettait avant la ligne de stock et faussait le stock de départ) ; sans dépôt
  EDI005, stock nul et commandes fournisseurs de tous les dépôts (le WinDev filtrait sur les dépôts de l'article trouvés
  dans AK00F) ; restes à fabriquer et commandes fournisseurs lus séparément (l'UNION du WinDev fusionnait deux lignes
  identiques). Sur NP11F, 1 article sur 16 des commandes fermes de la société 8 est concerné.
- 1er événement de l'article : le premier événement d'article (la sous-requête du WinDev mélangeait les conditions et ne
  trouvait rien quand le plus petit n° d'événement n'était pas un événement d'article) ; raison sociale de livraison reçue
  par EDI quand le n° d'adresse n'est pas connu (vide dans le WinDev) ; représentant imposé limité à ses clients.

## 7. Réponses de David (24/11/2026)

| # | Question | Réponse |
|---|---|---|
| 1 | Réception EDI100 et envoi des ORDRSP | Fichiers reçus dans un répertoire scruté par un script PHP, décodés par un autre script (`X:\home\EDI-PPG-PHP`) ; les confirmations suivent le même principe en sens inverse. NetPrint dépose le fichier ORDRSP, le script l'envoie. |
| 2 | Mode Analyse et mode sans Analyse | Reprendre les deux |
| 3 | Modification en place | Oui (sinon on perd les événements) |
| 4 | Forçage total de NEG300NAV | Remplacé par des **avertissements** |
| 5 | Date de livraison passée | **Prochain jour travaillé** (et non demain) |
| 6 | Nouveau prix saisi dans la fenêtre d'appel | Report du prix de la ligne à la demande sur ses appels non facturés (`ReporterPrixAsync`) |
| 7 | Couverture partielle | Tranché le 25/11 (voir plus bas) |
| 8 | AOPT8 = 'O', LATYPE = 'S' | Servent encore : à reprendre |
| 9 | Adresse de l'appel | **N° d'adresse de l'EDI** (EDNUMA) |
| 10 | Supprimer une ligne EDI (SU) | **Poser la question** avant de supprimer ses appels |
| 11 | 5 réponses par dossier | Règle métier, rarement atteinte |
| 12 | Données d'essai | Société 8 (NP11F) : 1 815 lignes EDI100, clients 411100 20 et EAN non résolus |
| 13 | Stock négatif (ControleStock) : avertissement ou refus ? (25/11) | **Reste bloquant**, comme dans le WinDev : pas de forçage, ni à la main ni à l'Analyse |
| 7 (25/11) | Couverture partielle | L'Analyse **détecte** la couverture partielle (la ligne reste « Non couvert — couvert partiellement ») ; l'assistante complète à la main et valide : VA, ou VM avec « Avec écart » si la demande n'est pas satisfaite en date et quantité. C'est le fonctionnement repris |
| 14 | Ligne EDI reçue sans prix (25/11) | **Prix incorrect** (comme le WinDev) |
| 15 | Édition « Commandes fermes » (25/11) | Sans les messages de suppression |

## 8. Questions posées (pour mémoire)

1. Qui alimente EDI100 à la réception (programme NP11PEDI ?) et qui envoie les fichiers ORDRSP déposés sur l'IFS ? Ces deux
   bouts restent-ils sur l'IBM i pendant le pilote ?
2. Le mode « Analyse » est-il utilisé par toutes les assistantes, ou certaines travaillent-elles encore « sans Analyse »
   (appels saisis dans le navigateur puis rattachés) ? Faut-il reprendre les deux ?
3. Modifier un appel en place (même n° de ligne, événements PREP conservés) au lieu de le supprimer et de le recréer :
   d'accord ?
4. L'Analyse passe outre jour non travaillé, jours de livraison du client et date passée (forçage total). Faut-il garder ce
   forçage, ou les signaler comme avertissements dans le rapport d'Analyse ?
5. Date de livraison EDI passée → remplacée par demain : règle à garder ? Avec le prochain jour travaillé ?
6. La saisie d'un nouveau prix dans la fenêtre d'appel (écrit sur toutes les lignes liées, même facturées) est-elle encore
   utilisée ? Si oui : report du prix de la ligne à la demande sur ses appels non facturés, ça convient ?
7. Si les dossiers ne couvrent qu'une partie de la quantité, l'Analyse crée la partie couverte et passe la ligne en
   « Validée » avec la quantité totale. Faut-il plutôt la laisser en « Non couvert — couvert partiellement » ?
8. Les articles AOPT8 = 'O' et les affectations LATYPE = 'S' sont-ils toujours d'actualité ?
9. Adresse de l'appel : n° d'adresse de l'EDI (EDNUMA) ou adresse de la ligne à la demande ? Aujourd'hui c'est un mélange
   des deux.
10. Supprimer une ligne EDI (statut SU) ne supprime pas les appels déjà créés : normal, ou faut-il proposer de les supprimer ?
11. La limite de 5 réponses (dates) par dossier est-elle une vraie règle ou une contrainte d'écran ?
12. Quels clients EDI et quelle société utiliser pour les essais sur NP11F (lignes EDI100 en attente disponibles) ?
