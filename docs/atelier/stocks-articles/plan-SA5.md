# Lot SA5 : conditionnement de StocksArticles : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans). Les étapes sont des cases à cocher.

**But :** livrer les fonctions 7 « Conditionner » et 8 « Contenu d'un conditionnement » de StocksArticles : cartons d'un OPR
(PROD_COLISAGE), mise en carton des unités préparées (statut 4), clôture avec le poids, réouverture, suppression, étiquettes
carton et contenu déposées en PDF sur l'IFS.

**Architecture :** tout est propre à la famille (PPG n'a pas de cartons : palettes groupées « G ») ; lecture de l'OPR de SA4
réutilisée. Les étiquettes : documents QuestPDF (comme les éditions du prototype), Code 39 du socle (`CodeBarres.Code39Svg`),
écrits sur l'IFS par `QSYS2.IFS_WRITE_BINARY` (connexion DB2 : ni partage réseau, ni compte de plus), dans le dossier du
paramètre `DOSSIERETIQCARTON` ; l'impression reste faite ailleurs (comme le PHP).

**Sources (09/12) :** WinDev `FEN_ConditionnementUnites1` à `5`, `FI_Unites`, `FEN_ContenuConditionnement1` et `2` ; PHP
`articles_controller.php` : `getOpr` (colis), `controleSSCC` (COL), `ajouteCarton`, `ajouteUnitesDansCarton`,
`retireUnitesCarton`, `supprimeCarton`, `clotureCarton` (+ `editeEtiquetteContenu`), `ouvreCarton`, `editeEtiquetteCarton`.

## Écrans

- Fonction 7 : 1. n° d'OPR (6 chiffres : contrôle aussitôt ; OPR livré : refus) ; 2. cartons de l'OPR pas encore sur un BL
  (n°, poids, clôturé, articles et nombre d'unités) : Nouveau carton ; par carton : Étiquette, et selon l'état — ouvert : Ajouter
  des unités, Retirer des unités (s'il en a), Clôturer (s'il en a), Supprimer ; clôturé : Ouvrir, Supprimer ; 3. ajout : scan des
  unités (contrôle COL), Valider ; 4. retrait : unités du carton à cocher, Valider ; 5. clôture : poids (obligatoire), Valider
  (étiquette de contenu).
- Fonction 8 : code du carton (OPR sur 6 + carton sur 4, celui de l'étiquette) → contenu du carton ; une unité touchée ouvre sa
  fiche (Informations unité).

## Contrôles

- COL (au scan et à l'ajout) : statut 4 « déjà conditionnée », 5 « expédiée », 6 « détruite », 7 « inutilisable », autre que 3
  « non préparée » ; OPR de l'unité différent « préparée sur un autre OPR ».
- Carton : existant pour l'OPR ; ajout et retrait refusés s'il est clôturé ; **toute modification refusée si le carton est sur un
  BL** (ajout : la fiche WebServicesPHP le recommande, le PHP rouvrait un carton déjà livré).

## Écritures (une transaction chacune)

- Nouveau carton : n° = max + 1 de l'OPR (lu dans la transaction), CLOTURE 'N', opérateur.
- Ajout : unités (statut 3 ou 4, de l'OPR) → statut 4, n° de carton. Retrait : unités du carton (statut 4) → statut 3, carton 0.
- Suppression : unités du carton → statut 3, carton 0 ; carton supprimé. Clôture : CLOTURE 'O', poids ; puis étiquette de contenu.
  Réouverture : CLOTURE 'N', poids 0.

## Étiquettes (PDF sur l'IFS, hors transaction : un échec n'annule rien, avertissement)

- Carton (`<opr6><carton4>-<horodatage>.pdf`) : expéditeur (société), destinataire (livraison de l'OPR), « Carton <opr> - <n°> »,
  Code 39 de `<opr6><carton4>`.
- Contenu (`Contenu-<opr6><carton4>-<horodatage>.pdf`) : deux blocs par page, un par article / lot / commande : lot, code, réf.
  imprimé, désignation, commande client, n° de commande, quantité certifiée, date de fabrication (jour).
- Format : `ETIQCARTONL` × `ETIQCARTONH` mm (100 × 100, nouveaux paramètres) ; dossier `DOSSIERETIQCARTON` (/home/etiquettesCAB).

## Point à vérifier (Julien)

1. `ajouteCarton` insère dans une colonne **`CARTON`** de PROD_COLISAGE (les trois PHP : StocksArticles, PET, Nortier), alors
   que toutes les lectures utilisent `NUMERO_COLISAGE` (sans doute alimentée par la base) : le prototype fait **comme le PHP**
   (`CARTON` = max(`NUMERO_COLISAGE`) de l'OPR + 1) ; vérifier la description de PROD_COLISAGE (DSPFFD).
2. `QSYS2.IFS_WRITE_BINARY` disponible sur l'IBM i (7.3 TR ou plus) et droits d'écriture du profil de connexion sur le dossier.

---

### Tâche 1 : lecture des cartons et fonction 8

- Partage : `CartonStocks`, `UniteCarton`, `ConditionnementOpr(OprStocks Opr, bool Livre, IReadOnlyList<CartonStocks> Cartons)` ;
  `IStocksArticles.ConditionnementAsync(int opr)`, `ContenuCartonAsync(string code)` ; `ReglesConditionnement.CodeCarton`,
  `LireCodeCarton` (tests).
- Serveur : `StocksArticlesDb2.Cartons.cs` (requête des colis de `getOpr`) ; écran `/atelier/stocks-articles/contenu-carton` ;
  fonction 8 active.
- [x] Build et tests ; « go commit » : `Atelier : contenu d'un conditionnement de StocksArticles (lot SA5)`.

### Tâche 2 : conditionner (fonction 7)

- Partage : demandes `CartonOpr(int Opr, int Carton)`, `UnitesCarton(int Opr, int Carton, IReadOnlyList<string> Sscc)`,
  `ClotureCarton(int Opr, int Carton, decimal Poids)` ; méthodes du service (nouveau, contrôle COL, ajout, retrait, suppression,
  clôture, réouverture) ; règles `ReglesConditionnement.Refus` (COL) et tests.
- Serveur : écritures ; écran `/atelier/stocks-articles/conditionner` ; fonction 7 active.
- [x] Build et tests ; « go commit » : `Atelier : conditionnement de StocksArticles (lot SA5)`.

### Tâche 3 : étiquettes carton et contenu

- `Impressions/EtiquettesCarton.cs` (QuestPDF) ; `StocksArticlesDb2.EcrireIfsAsync` ; paramètres `DOSSIERETIQCARTON`,
  `ETIQCARTONL`, `ETIQCARTONH` (script `db/db2/20261210-0900_SAASPARDEF_atelier_cartons.sql`), expéditeur `ETIQEXPNOM` / `ETIQEXPVILLE` ; bouton Étiquette, étiquette de
  contenu à la clôture.
- [x] Build et tests ; « go commit » : `Atelier : étiquettes carton de StocksArticles (lot SA5)`.

### Tâche 4 : documentation et parcours

- `analyse-SA5.md` ; analyse § 7 et § 8 point 2 ; guide ; avancement ; reste à faire ; `mkdocs.yml` ; parcours : carton
  inexistant (fonction 8), OPR inexistant (fonction 7).
- [ ] « go commit » : `Atelier : documentation du conditionnement de StocksArticles (lot SA5)`.
