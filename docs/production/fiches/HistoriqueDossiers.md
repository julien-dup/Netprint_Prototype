# HistoriqueDossiers (WinDev) — Historique des dossiers : commandes, OF et commandes simples

> *Source :* `D:\Mes Projets\Historiquedossiers` (WinDev, sources YAML ; `internal_properties` décodés avec `wdblob.py` pour les libellés d'onglets)
> *Date d'analyse :* 2026-11-13 — *Lu sans base, sans ouvrir WinDev.*
> *Taille :* FEN_OF 1,98 Mo (7 642 lignes de code et de structure extraites, 19 onglets), FEN_CdesSimples 0,98 Mo,
> FEN_Historiquedossiers 0,45 Mo, FEN_commandes 0,37 Mo, ProceduresGlobales.wdg 0,21 Mo (26 procédures), FI_Process 0,25 Mo.
> *Liens :* [DOS500S](D:/docs/Netprint/retrodoc-saas/fiches/DOS500S.md), [DOS510](DOS510.md), [vue d'ensemble Production](../../production-analyse.md).

## Synopsis

HistoriqueDossiers est un **outil de consultation** (aucune saisie métier) qui affiche, sur une même fenêtre de recherche,
trois listes de dossiers AB001 et ouvre pour chacune une fiche détaillée en lecture :

| Liste (contrôle) | Libellé à l'écran | Dossiers AB001 | Grain d'une ligne | Fiche ouverte |
|---|---|---|---|---|
| `Table_Mes` | « OF » | **type 2** (fabrication pour mise en stock) | une ligne par article à fabriquer AB0020 | **FEN_OF** |
| `Table_Cde` | « Cdes PFS » | **types 3 et 4** (négoce, produit fini) | une ligne par ligne de commande NEG100 | **FEN_commandes** |
| `Table_Fab` | « Cdes simples » | **type 1** (fabrication client) | une ligne par dossier | **FEN_CdesSimples** |

Attention au vocabulaire du projet : les **« commandes simples » sont les dossiers de type 1** (fabrication client, quantité
et prix portés par l'en-tête AB001, sans lignes NEG100), et l'**« OF » est le dossier de type 2**. *(BTN_Valider :
`cctypc = '1'` → `Table_Fab` → `FEN_CdesSimples` ; `cctypc = '2'` → `Table_Mes` → `FEN_OF` ; `cctypc in ('3','4')` →
`Table_Cde` → `FEN_commandes`)*

La fiche d'un OF (FEN_OF) rassemble en 19 onglets tout ce que l'ERP sait d'un dossier de fabrication : articles fabriqués et
commandes servies, pointages et sorties de fabrication, gamme et planning Direct Planning, BAG, données techniques, papier et
matières (réservations, mouvements), qualité, achats, répartition, retirages, fiche de spécification, historique des
modifications, outillage, livraisons diverses, process, conditionnement, consignes, fabrication (tirages) et production par
élément. Les éditions (ARC, BL, facture, prix de revient, aperçu du dossier…) sont produites par des **programmes IBM i
`*NAV`** qui déposent un PDF sur l'IFS.

## 1. Lancement, paramètres, configuration

- **Ligne de commande** *(FEN_Historiquedossiers, code d'initialisation)* : `(1)` société ; `(2)(3)` n° et clé d'un OF → ouvre
  directement FEN_OF (après contrôle du représentant limité) ; sinon `(4)(5)(6)` n° + clé + `O` (OF) ou autre (commande) →
  remplit Sai_OF / Sai_Cde et lance la recherche. Sans paramètre, la fenêtre de recherche s'affiche.
- **Connexion** : composant externe `Connexion` (`COL_ProcéduresGlobales.Process_Connexion`, `gcnxMaConnexion`, `CodeSoc`,
  `BibPgm`, `gsProfil`, `CpteGen`) ; les paramètres de connexion ne sont pas dans le projet.
- **Fichiers INI locaux** (dans le répertoire de l'exécutable) :
  - `HistoriqueDossiers.Ini` : `[DOSSIER] AvecSoldes, Tous, CdesSimples, CdesPF, OF, Matiere, AffIndicateursAtelier`,
    `[ONGLET] Tous, Production … ProdElt, OngletProcess` (onglets visibles de FEN_OF) — écrits par **FEN_ValeursDefaut** (menu
    « Valeurs par défaut ») ;
  - `Parametre.Ini` : `[GENERAL] Coef` (affiche la colonne coefficient prix de vente / prix de revient), `AffVignette` (vignette
    image au survol), `Imprimante` ;
  - `NetPrint.Ini` : `[GUISys TN5250] Host` (serveur dont on ouvre `\\host\home\pdf\temp\*.pdf`), `[PDFArt] PDF1` (écrit pour
    passer l'article à `DIAPOPDF.exe`).
- **Initialisation** (`InitVarglobale`) : AA0007 (raison sociale, `SOP03` enseigne), STO005 (emplacements, `PSOPT3` module
  achats), DOS006 (`PANOMP`, `PAPDFN`, `PCTBOX` : chemins des PDF produit), B000F (représentant de l'utilisateur et
  **`ILIMIT`**), AA00081 table `TP` (types de production pour `Combo_production`), AI00F + PRT000P1 programme `PCDOCUMENT`
  (droit de supprimer des documents, par groupe puis par utilisateur), DOS005 (`PDDEVT`, `POPT07`, `PDTYPE`).

## 2. Fenêtres et enchaînement

```mermaid
flowchart TD
    H[FEN_Historiquedossiers<br/>critères + 3 listes] -->|ligne type 2 / accès OF| OF[FEN_OF<br/>19 onglets]
    H -->|ligne types 3-4 / accès commande| C[FEN_commandes]
    H -->|ligne type 1| S[FEN_CdesSimples<br/>14 onglets]
    C -->|Table_fabric : OF qui fabrique l'article| OF
    OF -->|onglet Retirage : dossier précédent| OF
    OF -->|onglet Retirage, type 1| S
    S -->|onglet Retirage| OF
    C -->|bouton prix de revient| PRM[FEN_PrixRevientMarge]
    OF & S & C --> DOC[FEN_Documents* : DOSDOC, SPF018, EXPDOC, FACDOC, A1006, MODDOC]
    OF & S --> REC[FEN_Consultationreception / ReceptionPapMat]
    OF -->|onglet Production / Élément| RPE[FEN_RecProdElement]
    OF -->|Process| FIP[FI_Process : un sous-onglet par process]
    OF -->|Commandes| FIC[FI_InfosCdes : en-tête de la commande servie]
    H -->|menu Éditions| DA[FEN_DateArrete → ETAT_DossiersNonSoldesTotFab]
```

Fenêtres hors projet (présentes dans le dossier, absentes du `.WDP`) : `FI_Commande.wdw` et `FEN_HistoriquedossiersSAV.wdw`
(ancien format binaire). Composants externes utilisés : recherches (`RechercheClient`, `…Article`, `…Representant`,
`…Fabricant`, `…Machine`, `…Categorie`, `…SousCategorie`, `…AA00081` sortes, `…SousSorte`, `…Melange`, `…Produit`),
`ConsStkArticle` / `ConsStkMatiere` / `ConsStkPapier`, `ConsultationEvenement`, `ConsultationLigneProduit`,
`AffichageAppelLivraison`, `AffichageVignetteArticle`, `DiapoPDF`.

## 3. Liste : FEN_Historiquedossiers

### 3.1 Critères

| Champ | Critère | Appliqué à |
|---|---|---|
| `Sai_Gen` + `Sai_Cli` (F4) | client (compte général + auxiliaire) | tous (`InitWhere`) |
| `Sai_OF` + `Sai_cleof` | n° + clé d'OF : **accès direct** (pas de liste) | types 1-2 |
| `Sai_Cde` + `Sai_clecde` | n° + clé de commande : **accès direct** | types 3-4 |
| `Sai_Devis` | `ccdev` | tous |
| `Sai_Rep` (F4) | `ccrep` ; **imposé et grisé si `B000F.ILIMIT = 'O'`** | tous |
| `Sai_Produit` (F4) | `amodel` (SPF010 de l'article) ; exige le client | types 2, 3-4 (**pas type 1**, voir anomalies) |
| `Sai_Modèle` | `ccmodl` | tous |
| `Sai_Article` + `SAI_Ind` (F4) | `dnart` / `laart` ; jokers `ABC*`, `*ABC`, `*ABC*` | types 2, 3-4 (exclut le type 1) |
| `Sai_Refimp` | `arfimp` (SPF010) ou `ccrfim` (type 1), « commence par » | tous |
| `Sai_fabricant` (F4) | `ccinat` | tous |
| `Sai_BL` | types 3-4 et 1 : jointure EXP010 `hnobl` ; type 2 : EXP016 dont le lot `dnlot` = OF + clé, `dnbl` | tous |
| `Sai_Facture` | jointure FAC090 (`fedoss`, `fecle`), `rnfac` | tous |
| `Sai_Refcde` | `ccrefc` (égalité) | tous |
| `Sai_numappel` | `dnappe` ; **n'affiche alors que les types 3-4** | types 3-4 |
| `SAI_Datdeb` / `SAI_Datfin` | date d'ouverture `ccdata/ccdatm/ccdatj` | tous |
| `Sai_Machine` (F4) | `a.rdoss in (select rdoss from ab003 where f3secp = …)` | types 1-2 |
| `Sai_Sorte` / `Sai_SousSorte` | AB003 `f3sort` / `f3ssor` | types 1-2 |
| `SAI_Grammage` | AB003 `f3gram` | types 1-2 |
| `SAI_Forme` | n° de forme dans `abrepe.lrfd01..15` | type 2 |
| `SAI_Outil` | numérique < 99999 : `ab003c.f3nout/f3nou1/f3nou2` ; texte : classe d'outil `fou001p.onclas` ou fers à dorer / gaufrage `afc020.fcfad1..5 / fcgau1..5` | types 1-2 |
| `Sai_Cat` / `Sai_Scat` | `afam`/`asfam` (article, types 3-4) ; `ccat`/`ccscat` (types 1-2) | tous |
| `COMBO_Format` + `Sai_largeur` × `Sai_Hauteur` × `Sai_3cff` | Fini : `alrff/ahaff/a3cote` (article) ou `cclrff/cchaff/cc3cff` ; Ouvert : `alrfo2/ahafo2` ou `cclrfa/cchafa` | tous |
| `Sai_Enseigne` | `ccense` | tous |
| `Combo_production` | `ccopt6` (type de production, AA00081 `TP`) | types 1-2 |
| `Int_Sansgamme` | dossier absent de ABDIRP (gamme Direct Planning non saisie) | types 1-2 |
| `avecsoldes` | sinon `cctags = ' '` | tous |
| `INT_TypesDossier` | 1 Tous, 2 Cdes simples (type 1), 3 Cdes PF (3-4), 4 OF (type 2) ; valeurs par défaut lues dans l'INI | — |

**Contrôles** (`Controle`) : au moins un critère ; OF et commande incompatibles ; article et sorte incompatibles ; produit ⇒
client ; sous-sorte ⇒ sorte ; sous-catégorie ⇒ catégorie ; catégorie et sous-sorte, sorte et sous-catégorie incompatibles ;
dates valides et ordonnées ; existence du dossier (OF : types 1-2 ; commande : types 3-4) et du client. Messages par `Info`.

### 3.2 Requête

Une seule requête `UNION ALL` de trois blocs, triée par date d'ouverture (`order by ccdata, ccdatm, ccdatj`), chaque bloc
étant omis selon les critères *(BTN_Valider)* :

1. **Types 3-4** (omis si machine, sorte, forme, outil ou grammage est saisi) : `AB001 a left join NEG100 b` (ou `join FAC090`
   + `NEG100` si facture), `SPF010 c` (article), `AA0003 e` (client), `AA0003 f` (client facturé de la ligne `dngenf/dnclif`
   ou de l'en-tête `cgenf/cclif`), `NEG100T h`, `AA00083 i` (unité `UV`), `EXP010 g` si BL ;
   `where cctypc in ('3','4') and (dnstat = '1' or (dnstat = '3' and (dnqtec > 0 or dnqtel > 0)))`. Valeur de la ligne :
   `case when tnum = 999999999 then dnpus when tnum = 0 then dnpus else dnpus * dnqtec / tnum end` (unité « Le tout »).
2. **Type 2** (omis si n° d'appel) : `AB001 a left join AB0020 b` (ou `FAC090` + `AB0020`), `SPF010`, `AA0003`, `EXP016` si BL,
   `ABREPE` si forme ; `where cctypc = '2' and (latype <> 'S' or latype is null)` ; date de livraison = `ladtff` ; commande
   servie = `ladosc/lacldc` ; `(select min(lbdatb) from cqu150 …)` (problème qualité → n° d'OF en rouge).
3. **Type 1** (omis si article, n° d'appel ou forme) : `AB001` seul + `AA0003` client et client facturé, `FAC090` / `EXP010`
   si facture / BL ; `where cctypc = '1'` ; quantités et prix de l'en-tête (`ccqtec`, `ccqtef`, `ccqtel`, `ccqtep`, `ccpxve`,
   `ccunit`).

Chaque bloc compte les documents du dossier (`select count(*) from dosdoc …`). Pas de garde-fou sur le nombre de lignes ; les
trois tables se partagent la hauteur de la fenêtre (`PositionnementTables`).

### 3.3 Colonnes

- **OF (`Table_Mes`, type 2)** : client (`cmodir`), OF n°/clé, commande servie (`ladosc/lacldc`), réf. commande client, date de
  commande (`ccdena/m/j`), date d'ouverture, date de mise à disposition (`ladtff`), quantité totale (`ccqtec`), quantité de
  l'article (`laqtec`), fabricant, représentant, article/indice (lien), réf. imprimé, désignation (bulle : 19 lignes
  `adesc1…ades19`), quantité fabriquée (`laqtef`), date de solde, catégorie, sous-catégorie, norme (vert gras), modèle/indice,
  devis/version/hypothèse (lien), BAG (`ccbat = 'O'`), trombone documents ; colonnes cachées devis, commande, clé.
- **Cdes PFS (`Table_Cde`, types 3-4)** : client, client facturé, commande n°/clé, réf. commande client, date de commande, n°
  d'appel, date d'ouverture, date de livraison, « Date livraison » (`dndliv` ou « A la demande » si `dnstat ≠ '1'`), quantité,
  fabricant, représentant, article (lien), réf. imprimé, désignation (`dndesa`, bulle 19 lignes de texte `dntxt1…dntx19`),
  quantité livrée, quantité facturée, date de solde, famille, sous-famille, prix (ou « Gratuit » `dnopt2`, « Prix à définir »
  `dnopt5`), unité, norme, n° produit, documents, valeur, commentaires (`!` rouge si `dnccom > 0`, ouvre les événements de la
  ligne), coefficient `dnpus / dnpxce` (si `Parametre.Ini Coef = 1`).
- **Cdes simples (`Table_Fab`, type 1)** : client, client facturé, dossier n°/clé, réf. commande client, dates de commande,
  d'ouverture et de livraison, réf. imprimé (`ccrfim`), quantité commandée, fabricant, représentant, désignation
  (`ccdes1 + ccdes2`), quantités fabriquée, livrée, facturée, date de solde, catégorie, sous-catégorie, prix (`ccpxve`), unité
  (`ccunit`), norme, n° produit (lien PDF), devis (lien), BAG, format ouvert, machine principale (`ccmacp`), documents, format
  fini, compteur client (`cccptc`), revendeur (`ccrcvd`).

### 3.4 Actions depuis la liste

| Clic sur | Effet |
|---|---|
| ligne OF / Cdes PFS / Cdes simples | FEN_OF / FEN_commandes / FEN_CdesSimples |
| colonne article | PDF de l'article : écrit `[PDFArt] PDF1 = article_indice` dans `Netprint.Ini` puis lance `DIAPOPDF.exe` |
| colonne devis | `ConsultationDevis.exe devis version hypothèse type` (type `T` si `ccarc = 'T'`, sinon `C`) |
| colonne n° produit (type 1) | `FEN_DiapoPDF` (PDF du modèle, chemins DOS006 `PANOMP` / `PAPDFN`) |
| colonne documents / menu « Documents » | FEN_Documents (DOSDOC du dossier), de la commande servie, ou FEN_DocumentsArticles (SPF018) |
| colonne commentaires (Cdes PFS) | `FEN_ConsultationEvenement` sur la ligne de commande |
| menu contextuel OF « ARC » | `ARC100NAV` puis ouverture de `\\host\home\pdf\temp\ARCssssdddddc.pdf` si ARC100F existe |
| survol de l'article | vignette `SPF019.aimage` dans `FEN_ImageArticle` (si `AffVignette = 1`) |
| menu Éditions | FEN_DateArrete → état « Dossiers non soldés et totalement fabriqués » (§ 7) |
| menu Paramétrage / Valeurs par défaut | `FEN_Paramétrage` (absente du projet) / FEN_ValeursDefaut |

## 4. Consultation d'un OF : FEN_OF (base du lot P1)

Paramètres : `FEN_OF(numof, cleof, TypeDevis)`. Chaque onglet n'est chargé qu'à sa première ouverture (booléens
`chargeprod`, `chargeplanning`… ; code de changement d'onglet de `Onglet_of`), **sauf le premier**, chargé à l'ouverture.
Les onglets 2 à 19 peuvent être masqués par l'INI (`[ONGLET]`) ; l'onglet Process n'est visible que si `DOS005.PPROCES = 'O'`.

### 4.1 En-tête *(code d'initialisation)*

Requête `AB001 a join AA0003 b` (client) `left join AA0003 c` (client facturé) `join AA0009 d` (catégorie) `left join AE0003 g`
(sous-catégorie) `left join AA00081 h` (`TP` type de production) + `min(lbdatb)` de CQU150. Affiche : titre « Détail de l'OF
n°/clé désignation », n°/clé, **dossier mère** (`ccdosm/ccclem`), devis (lien vers ConsultationDevis.exe), modèle + indice,
**précédent** (`ccdosp/ccclep`), quantité (`ccqtec`) et **tolérance** (`ccqtol`), client, délai (`ccdtla/m/j`), désignations
1-2, revendeur, date de solde, fabricant, « BAG » (`ccbat`), « Client en BAT » (`ccopt9`), norme, enseigne (si `SOP03`),
catégorie / sous-catégorie, type de production, codes statistiques ; libellé « Problème Qualité » si CQU150 ; étude
d'imposition (ETU010E, type `I`) ou d'étiquettes (ETE010E, type `E`) avec bouton vers `EtudeImposition.exe` /
`EtudeEtiquettes.exe`. Boutons : événements (rouge si EVE100 du dossier), documents (DOSDOC), documents du modèle (MODDOC),
offre (`offre.exe`), prix de revient (`PRX400NAV`), outillage (`ControleOutillage.exe`), aperçu du dossier (`DOS510NAV`, ou
`DossierLATA.exe` / `DossierVisiance.exe` si `PDTYPE` = `LATA` / `VISI`).

### 4.2 Onglets

| # | Onglet | Contenu | Tables (procédure) |
|---|---|---|---|
| 1 | **Commandes** | *Articles à fabriquer* : commande servie, article, réf. imprimé, désignation, qté lancée `laqtec`, fabriquée `laqtef`, **en cours** (`laqtec − laqtef`, 0 si `lasold = 'O'`), affectée `laqtea`, date de mise à disposition `ladtff`, destination (dépôt B100F ou « Stock » si `latype = 'S'`), événements article, documents article ; **+ lignes « Non affecté »** : mouvements A700F `EX`/`RE` du lot de l'OF vers une commande absente d'AB0020. Au clic sur un article : en-tête de la commande servie (FI_InfosCdes : réf., représentant, saisi par, date, fabricant, livrer / enlèvement, contact, client facturé, adresse, type de vente, solde), **appels** de la commande pour cet article (n° d'appel, date, type Cde / ADL / « A la demande », qté, maxi, dates, prix, unité, destinataire, CP, ville, client facturé, coefficient) et **livraisons** (BL, date, qté du lot, facturable, appel, destinataire, n° facture, documents BL). | AB0020, B100F, SPF010, STO005, AG00F (décimales), A700F, EVE100, SPF018, SPF019 ; AB001 + AA0003 + B000F ; NEG100 + A500F + AA0003 ; EXP010, EXP009, EXP015, EXP016 (`dnlot` = OF+clé), EXPDOC |
| 2 | **Production** | *Pointages* : date, section, opération, début, fin, durée, quantité, matricule, nom, fin, cadence, élément, observation (totaux par opération : `BTN_TotalQte`) ; *Sorties de fabrication* : date, commande, article, réf., désignation, qté, provisoire / définitive, emballage, destination, emplacement, observation, sous-traitant, commande et BL de sous-traitance (totaux par article : `BTN_TotalArt`). | AE002 + PAT101F, D400F, C800F, D000F, AB003 (`InitGrille`, `InitGrilleTotal`) ; DOS010, SPF010, B100F, CSTRE, CSTRLRD, CSTRLR, B500F (`InitGrilleSorties`) |
| 3 | **Planning** | Gamme (ABDIRP : séquence, section, temps), production réalisée par section et tirage / calage (AE002), planning importé (ABDIRIMP : dates et heures prévues, % d'avancement, alerte), **10 marqueurs Direct Planning** (libellés DIR001, statut et dates DIR100, légende Terminée / A planifier / Planifiée / Risque de retard / En retard / Débute trop tôt), réceptions prévues (papier, matière, sous-traitance, outillage). | ABDIRP, AE002, C800F, ABDIRIMP, DIR001, DIR100, AA00081 `CU` ; DOSAN1, DOSAN2, DOSAN3, DOSAN5, DOSAN6, A1001, A1002, B7000F, C000F, AG00F, A700F, B500F, CSTRE, CSTRD, CSTRLR (`Planning`) |
| 4 | **BAG évènements** | Par article : dernier état du BAG (AB009 : dernière ligne `f9lig`, action `f9act`, date de retour) ; événements du dossier (AB0019 + libellé DOS030). | AB0020, AB009, SPF010, AB0019, DOS030 (`Bag_eve`) |
| 5 | **Infos techniques** | Description des éléments, descriptif technique, texte libre, cahier des charges client, sens / folio / poids / carolles / format ouvert et fini / type de production / liasses / retirage ; bouton « Exceptions » (`ExceptionsDonneesFab.exe`) si AB0072 ou SPF071 existent. | AB0020, AB0072, SPF071, DOS005 (`paffdf`), AA0002 (`InfosTechs`) ; AB007, AB0071, AA00081 (`InitLibInfosTechs`) ; AB003, AB0031, AB003C, AE0004, B500F, B7000F, FOU001P (`InitSaiDescElt`) ; AB0011, AB0071, DOS020 (`InitSaiDescTech`) ; AB0014 ; CCCHAP, CLICCD |
| 6 | **Support et matière** | Réservations support (AJ002 + besoin AB003 + mouvements A700F : date, qté réservée / OF, référence, sorte, sous-sorte, coloris, grammage, format, n° réservation, type de stock, épaisseur) ; réservations matière consommable (AB002 + AJ002 + A700F) ; mouvements de stock de la ligne choisie ; produits finis / semi-finis mouvementés sur le lot. | AJ002, AB003, AB002, A700F, B7000F, C000F, AE0004, AA00081 `SP`, AG00F, STO005 (`Support`) ; A700F, AH00F, B100F, B500F (`MouvementsSupports`, `MouvementsMatieres`, `InitTabArticle`) |
| 7 | **Qualité** | PV de contrôle : n°, référence, commande, qté du lot, article, désignation, de / à, profil, date, statut, observation ; clic → `PVControle.exe`. | CQU100, CQU020, SPF010 (`Qualite`) |
| 8 | **Achats** | Commandes papier (A1001 / A1002 directes ou rattachées par DOSAN2), consommables (DOSAN3, valeur recalculée selon les unités et coefficients G000F), sous-traitance (CSTRE / CSTRD / CSTRT + reçu CSTRLR, facturé CSTRLF, + achats divers A20004) ; documents de commande (A1006) ; clic → `Achats.exe`, `STO150NAV` / `STR150NAV` (PDF de la commande), FEN_ConsultationReception*. | A1001, A1002, A1006, DOSAN2, DOSAN3, B7000F, C000F, AE0004, AA00081, AG00F, B500F, G000F, CSTRE, CSTRD, CSTRT, CSTRLR, CSTRLF, AZ00F, A20004 (`Achats`) |
| 9 | **Répartition** | Articles × planches (15 positions), nombre de caisses, emballé par, totaux, nombre de poses, codes forme. | ABREPD, AB0020, ABREPE, SPF010, C000F, ETU010E, BOX010 (`Repartition`) |
| 10 | **Retirage** | Chaîne des dossiers précédents (jusqu'à 20 en remontant `ccdosp/ccclep`) : date, OF, modèle, quantités lancée / fabriquée / livrée / facturée, prix, unité, valeur, devis, représentant, fabricant, réf. commande, désignation ; clic → FEN_OF ou FEN_CdesSimples. | AB001, AA00083 (`Retirage`) |
| 11 | **Fiche de spec.** | Texte de la fiche de spécification du modèle, n° modèle, indice, validée le, par. | AB001, DOS055F, DOS056F (`FicheDeSpec`) |
| 12 | **Hist. modif.** | Date, heure, profil et chapitre modifié (colonnes : en-tête, plan de livraison, papier, matière, sous-traitance, fabrication, texte technique, compléments de facturation, BAG, texte libre, cortège, gamme, solde, réactivation, blocage, déblocage ; codes `hitypm` EN, LV, PA, MA, ST, FA, TT, CF, BT, TX, CO, GO, SO, RE, BC, DB). | DOS040 (`HistoriqueModif`) |
| 13 | **Outillage** | Par article : n° de fiche, réf., désignation, format, box, fers à dorer et gaufrage (PDF), date de BAT. | AB0020, AFC020, FOU010, BOX010, SPF010 (`HistoriqueCompo`) |
| 14 | **Liv. diverses** | BL de sous-traitance (`hetabl = 'S'`) et de divers (`'D'`) rattachés au dossier. | EXP009, EXP010, EXP015, AA0003, B500F (`LivraisonsDiverses`) |
| 15 | **Process** | Un sous-onglet par process de l'ABREPE (`lprc01..15`), fenêtre interne FI_Process : passages (mélanges), texte du process, matières, tirages et détail par article, cahier des charges. | ABREPE ; PRC100, ABPRC, PRC110, PRC130, PRC140D, PRC140E, PRC010E, AB003, AB002, AJ002, A700F, ABREPD, AB0020, AB009, AFC020, BOX010, FOU010 (FI_Process) |
| 16 | **Conditionnement** | Par article : unité de conditionnement, emballé par, nombre d'UC / caisses / palettes, poids, plan de palettisation (ex. par rangée, rangées, hauteurs, caisses par couche, couches), caisse, barquette, palette, cloisons, intercalaires, calage, hauteur et poids maxi, photos (SPF019B), cahier des charges conditionnement ; détail des livraisons prévues. | AB0020, SPF010, NEG100, C000F, SPF019B, CCCHAP, CLICCD, CLICCE (`Conditionnement`) ; AB001, AB0020, NEG100, A500F, AA0003 (`InitDetailLivraisons`) |
| 17 | **Consignes** | Destinataire, origine, date, heure, texte de la consigne. | DOS061, DOS060 (`Consignes`) |
| 18 | **Fabrication** | Tirages (AB003 : sorte, grammage, format, coloris, poses, feuilles bonnes, gâches, forme, référence usuelle, zone de stockage, machine de découpe), détail des articles par tirage, matières (AB002, AJ001/AJ002), matière de dorure (D60002), texte libre, cahier des charges, marqueurs (DIR100) et indicateurs atelier (ABDIRIA, si `AffIndicateursAtelier`). | AB003, AB003C, AE0004, ABREPE, ABREPD, AB0020, AB009, AFC020, BOX010, FOU010, AB002, C000F, AJ001, AJ002, D60002, AB0014, DIR001, DIR100, ABDIRIA, ABDIRIMP, ABDIRTXT, FDD010, B7000F, AA00081 (`Fabrication`, `InitDetailTirage*`) |
| 19 | **Production / Elément** | Saisie d'un n° d'élément ou de tirage (recherche FEN_RecProdElement sur AB003) puis production : atelier, machine, quantité, opérateur, date, heure de fin, fin, observation. | AB003, AE002, AA00081 `AT`, C800F, D400F (`BTN_Charger`) |

### 4.3 FEN_CdesSimples (type 1) et FEN_commandes (types 3-4)

- **FEN_CdesSimples** (14 onglets) reprend les onglets 2 à 14 de FEN_OF (mêmes procédures globales ; Répartition et
  Outillage y sont vides) avec un premier onglet **Commandes**
  propre au type 1 : plan de livraison (EXP020 : quantité, date, destinataire, CP, ville, quantité livrée), livraisons
  (EXP009/EXP010), facturation (FAC070 / FAC071 : n°, date, quantité, montant, motif AA00081 `MS`) ; dernier BAG (AB009) ;
  boutons ARC (`ARC100NAV`), prix de revient (`PRX400NAV`), aperçu du dossier, PDF du produit. Pas d'onglets Process,
  Conditionnement, Consignes, Fabrication, Production / Élément.
- **FEN_commandes** (`FEN_commandes(NCde, clecde)`) : un seul onglet utile **Commande** (les autres onglets sont vides) +
  Liv. diverses. Lignes de la commande (article, réf., désignation, qtés commandée / livrée / facturée, norme), puis pour
  l'article choisi : appels, BL (EXP010/015/016, documents EXPDOC, certificats `EXP045NAV`), factures (FAC090/FAC100/FAC080,
  documents FACDOC, PDF `FAC199NAV`) et **fabrication** (`Table_fabric` : `AB0020 where ladosc = commande and laart = article`,
  qtés lancée / fabriquée / affectée, mise à disposition, destination, événements → **ouvre FEN_OF**). Boutons : ARC
  (`ARC105NAV`), fiche article (`SPF015NAV`), fiche technique produit (`Produits.exe`), stock article, documents produit,
  **prix de revient et marge (FEN_PrixRevientMarge)**.

## 5. Liens commande ↔ OF

- **AB0020** porte le lien : chaque article à fabriquer d'un OF (type 2) indique la commande servie `ladosc/lacldc` (ou
  `latype = 'S'` pour le stock) et son dépôt `ladepd`. Liste : colonne « commande » de `Table_Mes` ; FEN_OF onglet
  Commandes ; FEN_commandes `Table_fabric` (sens inverse : commande → OF).
- **Lot** : les sorties de stock vers une commande et les lignes de BL portent le lot `n° OF (5) + clé` (A700F `mvlot`, EXP016
  `dnlot`) ; FEN_OF s'en sert pour les livraisons d'un article et les lignes « Non affecté ».
- Aucune fonction de lancement en fabrication ni de création d'OF dans ce projet.

## 6. Prix de revient et marge (FEN_PrixRevientMarge)

Ouverte depuis FEN_commandes seulement. Par article : CA non analysé (lignes FAC072 sans prix de revient), CA HT, CA total,
prix de revient (`hnprpf`), frais commerciaux (`hnmtrp`), marge = CA − PR − FC ; signe selon `hnfa` (`F` facture, sinon avoir).
Total ; coût de transport = `sum(a20005.s5mtn)` déduit de la marge totale ; taux de marge = marge / CA HT. Pour un OF ou
une commande simple, le prix de revient est le PDF de `PRX400NAV`.

## 7. Fonctions annexes

- **Documents** : 6 fenêtres identiques (glisser-déposer ou sélection de fichiers, ouverture, suppression) sur DOSDOC
  (dossier), SPF018 (article), EXPDOC (BL), FACDOC (facture), A1006 (commande d'achat), MODDOC (modèle) ; le fichier est stocké
  **dans la table** (`{WDMemoBinaire(…)}`).
- **Réceptions** : FEN_Consultationreception (sous-traitance : CSTRLR, CSTRLF, TAF100) et FEN_ConsultationReceptionPapMat
  (papier / matière : A700F, TAF100) ; clic sur la date de facture → `FactureAchat_saisie.exe`.
- **Images** : FEN_Image (photos de conditionnement SPF019B), vignette article SPF019 au survol.
- **État « Dossiers non soldés et totalement fabriqués »** (ETAT_DossiersNonSoldesTotFab, date d'arrêté) : type 2 non soldé
  dont tous les articles stockés (`astk = 'O'`) sont soldés (`lasold = 'O'`), et type 1 non soldé ayant une sortie définitive
  (`dos010.sftypd = 'D'`) ; dans les deux cas sans sortie postérieure à la date d'arrêté.
- **ETAT_FicheConditionnement** : fiche de conditionnement d'un article (SPF010, SPF019B, C000F, AA0003, AA0009, AE0003).

## 8. Écritures

Le projet est en **lecture seule sur les données métier**. Seules écritures :

| Table | Opération | Où |
|---|---|---|
| DOSDOC, SPF018, EXPDOC, FACDOC, A1006, MODDOC | `insert` (pièce jointe en binaire) / `delete` par `id` | FEN_Documents* (`Btn_Sel`, `Lacher`, `COL_ID`, `OPT_Supprimer`) |
| INI locaux | `INIEcrit` | FEN_ValeursDefaut ; `[PDFArt]` avant `DIAPOPDF.exe` |
| fichiers temporaires | `.jpg` extraits de SPF019 / SPF019B, copies des documents | `fRépertoireTemp()` |

Les programmes IBM i appelés (§ 9) écrivent eux-mêmes un PDF sur l'IFS (et `ARC100NAV` alimente ARC100F, relu ensuite).

## 9. Appels IBM i et applications externes

Appels par `call QSYS2.QCMDEXC('call <BibPgm>/<pgm> parm(…)')`, puis ouverture de `\\<Host>\home\pdf\temp\<fichier>.pdf` :

| Programme | Paramètre | PDF | Depuis |
|---|---|---|---|
| ARC100NAV | société + dossier + clé | `ARC…` (ARC du dossier, type 1-2) | liste OF, FEN_CdesSimples |
| ARC105NAV | société + commande + clé | `ARC…` (ARC de commande) | FEN_commandes |
| EXP030NAV | société + n° BL | `BL…` | FEN_OF, FEN_CdesSimples, FEN_commandes |
| FAC199NAV | société + facture + date | `FAC…` | idem |
| EXP045NAV | BL (+ article) | `CC…` (certificat de conformité) | FEN_OF, FEN_commandes |
| PRX400NAV | société + dossier + clé | `PR…` (prix de revient) | FEN_OF, FEN_CdesSimples |
| DOS510NAV | société + dossier + clé + `PDTYPE` | `DOS…` (aperçu du dossier) | FEN_OF, FEN_CdesSimples |
| STO150NAV / STR150NAV | commande d'achat | `CDE…` | onglet Achats |
| SPF015NAV | article | `FICHEART…` | FEN_OF, FEN_commandes |
| MOD510NAV, CQU100NAV | — | — | **mis en commentaire**, remplacés par `Produits.exe` et `PVControle.exe` |

Exécutables lancés : DIAPOPDF, ConsultationDevis, offre, Achats, FactureAchat_saisie, PVControle, Produits,
ControleOutillage, EtudeImposition, EtudeEtiquettes, ExceptionsDonneesFab, DossierLATA, DossierVisiance.

## 10. Comparaison

### 10.1 Avec DOS500S

| Point | DOS500S | HistoriqueDossiers |
|---|---|---|
| Rôle | liste + création, copie, suppression, solde, transformation | **consultation seule** |
| Présentation | une liste, deux vues (dossier / date) | trois listes par type, au grain différent (ligne AB0020, ligne NEG100, dossier) |
| Critères en plus | nombre de liasses, utilisateur, « avec détail article » | OF / commande séparés, devis, n° BL, n° facture, format fini ou ouvert, outil, forme, grammage, type de production, **sans gamme** |
| Représentant limité | refuse les options 2, 3, TR ; liste non filtrée | **liste filtrée** (représentant imposé) et accès direct refusé |
| Détail | via DOS510 / NEG510 | fiche consolidée (19 onglets) + éditions PDF |

### 10.2 Avec le prototype (Ventes, Commandes)

- **Liste** (`ListeCommandes.razor`) : types 3-4 seulement ; elle a déjà client, réf. commande, article (jokers), dates,
  représentant, n° d'appel, devis, fabricant, enseigne, BL, facture, produit, réf. imprimé, catégorie. Absents (utiles pour la
  liste des dossiers de fabrication) : OF, modèle, outil, forme, machine, sorte / sous-sorte, grammage, format, type de
  production, sans gamme. Le prototype compte déjà les documents DOSDOC (`RequeteListeCommandes.cs`).
- **Fiche** (`PageCommande.razor` : Lignes, Livraisons, Factures, Journal des lignes, Envois ARC, Événements, Historique). En
  plus dans FEN_commandes : **fabrication de chaque article (AB0020 → OF)**, **prix de revient et marge** (FAC072 / A20005),
  documents (DOSDOC, EXPDOC, FACDOC, SPF018, MODDOC), certificats de conformité, coefficient prix / prix de revient
  (`dnpxce`), vignette image, fiche article et fiche produit.
- **Pour le lot P1** : FEN_OF donne la liste des onglets et des tables d'une « fiche du dossier en lecture » ; les onglets 1
  (articles et commandes servies), 4 (BAG), 5 (infos techniques), 6 (papier et matière), 8 (achats), 12 (historique DOS040),
  14 et 17 recouvrent les chapitres DOS510 ; 2, 3, 7, 10, 16, 18, 19 sont des vues de suivi (pointages, Direct Planning,
  qualité, retirages, conditionnement, production) sans équivalent dans DOS510.

## 11. Anomalies relevées (à ne pas reproduire)

1. **SQL concaténé partout** (valeurs saisies insérées dans la requête ; seuls l'outil et l'article doublent l'apostrophe).
2. **Produit ignoré pour le type 1** : le filtre `amodel` n'existe pas dans le bloc type 1, qui renvoie donc des dossiers sans
   rapport avec le produit saisi *(BTN_Valider)*.
3. **Outil numérique, type 1** : la condition teste trois fois `f3nout` au lieu de `f3nout`, `f3nou1`, `f3nou2` (le bloc type
   2 est correct).
4. **OF de stock exclus** : `where … (latype <> 'S' or latype is null)` sur la jointure externe AB0020 écarte les articles
   destinés au stock ; un OF dont tous les articles vont au stock n'apparaît pas dans la liste.
5. **Machine, sorte, grammage** : `a.rdoss in (select rdoss from ab003 …)` sans la clé du dossier.
6. **Dates** : l'expression numérique `ccdata*10000+…` est comparée à une chaîne ; `Controle` teste deux fois `SAI_Datfin`
   au lieu de `SAI_Datdeb` ; message « Dossier inexistant » pour un OF met le focus sur la commande.
7. **Suppression de documents du dossier sans contrôle de droit** : FEN_Documents (DOSDOC) supprime sans lire `PCDOCUMENT`,
   alors que les cinq autres fenêtres de documents le font.
8. **Pas de garde-fou** sur le volume de la liste ; requêtes N+1 (vignette SPF019 extraite pour chaque article à l'ouverture
   de FEN_OF).
9. Code mort : boutons et procédures `*SAV` (BTN_EveSAV, BTN_PrixRevientSAV, BTN_OffreSAV, initgrillesav…), menu `CTXMenu`
   vide, onglets vides de FEN_commandes, fenêtres hors projet (FI_Commande, FEN_HistoriquedossiersSAV), `FEN_Paramétrage`
   appelée mais absente.
10. Éditions dépendantes d'un partage réseau `\\host\home\pdf\temp` et d'un fichier PDF à nom fixe (collisions entre
    utilisateurs possibles).

## 12. Questions

1. Le projet est-il utilisé tous les jours, et par qui (ADV, atelier, direction) ? Quels onglets de FEN_OF sont réellement
   consultés (INI `[ONGLET]` des postes) ?
2. Le terme « commande simple » pour le type 1 et « OF » pour le type 2 est-il celui des utilisateurs ? Le prototype doit-il
   garder ces libellés ?
3. Les OF dont tous les articles vont au stock (`latype = 'S'`) doivent-ils apparaître dans la liste (anomalie 4) ?
4. `ccarc = 'T'` (passé comme type de devis à ConsultationDevis.exe) : sens exact (devis type ?).
5. Le prix de revient / marge doit-il être repris pour les commandes (FAC072 / A20005) et pour les dossiers de fabrication
   (PRX400 aujourd'hui sur l'IBM i) ?
6. Les vues Direct Planning (ABDIRP, ABDIRIMP, DIR100, ABDIRIA) et les pointages (AE002, PAT101F) entrent-ils dans P1 ou
   attendent-ils la discussion sur Direct Planning (§ 4 de la vue d'ensemble) ?
7. Process (PRC*, ABPRC, `DOS005.PPROCES`) : quelles sociétés l'utilisent ?
8. Les documents joints (DOSDOC & co., fichiers en binaire dans DB2) restent-ils dans ces tables dans le SaaS ?
