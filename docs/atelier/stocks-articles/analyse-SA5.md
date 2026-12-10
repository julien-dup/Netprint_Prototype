# Lot SA5 : conditionnement de StocksArticles (10/12/2026)

*Plan : [plan-SA5.md](plan-SA5.md) ; analyse de la version : [analyse.md](analyse.md).*

## 1. Ce qui est livré

| Fonction | Écran | Droit |
|---|---|---|
| 7 Conditionner (`FEN_ConditionnementUnites1` à `5`, `FI_Unites`) | `/atelier/stocks-articles/conditionner` : OPR → cartons pas encore sur un BL → ajout (scan, contrôle COL), retrait (unités à cocher), clôture (poids), réouverture, suppression (confirmations dans l'écran), étiquette | `AUTO_CONDITIONNEMENT` |
| 8 Contenu d'un conditionnement (`FEN_ContenuConditionnement1`, `2`) | `/atelier/stocks-articles/contenu-carton` : code de l'étiquette carton (OPR sur 6 + carton sur 4) → carton et unités ; une unité ouvre sa fiche | `AUTO_CONDITIONNEMENT` |

API : `GET /api/atelier/stocks-articles/cartons`, `GET …/carton`, `POST …/carton/nouveau`, `…/controle`, `…/ajout`, `…/retrait`,
`…/suppression`, `…/cloture`, `…/ouverture`, `…/etiquette`.

Tout est propre à la famille (PPG n'a pas de cartons : palettes groupées « G ») ; l'en-tête de l'OPR réutilise la lecture de
SA4 (adresse de livraison complétée des rues pour l'étiquette).

## 2. Contrôles

- **COL** (au scan et à l'ajout) : statut 4 « déjà conditionnée », 5 « expédiée », 6 « détruite », 7 « inutilisable », autre que 3
  « n'est pas préparée » ; OPR de l'unité différent « préparée sur un autre OPR ».
- **OPR** : existant ; livré (OPR010.OESTAT = 4) : refus de la fonction 7 (comme le terminal).
- **Carton** (`ReglesConditionnement.RefusCarton`, refait dans la transaction) : existant ; **sur un BL : aucune modification**
  (ajout : le PHP rouvrait un carton déjà livré, fiche WebServicesPHP) ; contenu modifié ou clôture : carton ouvert ; clôture :
  carton non vide (le terminal cachait le bouton), poids de 0 à 9 999 kg exclu.

## 3. Écritures (une transaction par opération, carton relu et verrouillé)

| Opération | PHP | Écriture |
|---|---|---|
| Nouveau carton | `ajouteCarton` | PROD_COLISAGE (`CARTON` = dernier `NUMERO_COLISAGE` de l'OPR + 1, CLOTURE N, opérateur), OPR verrouillé le temps de lire |
| Ajout | `ajouteUnitesDansCarton` | PROD_ENTITE statut 4, n° de carton (unités de l'OPR au statut 3) |
| Retrait | `retireUnitesCarton` | statut 3, carton 0 (toutes les unités doivent y être encore) |
| Suppression | `supprimeCarton` | unités du carton au statut 3, carton 0 ; carton supprimé |
| Clôture | `clotureCarton` | CLOTURE O, poids ; étiquette de contenu |
| Réouverture | `ouvreCarton` | CLOTURE N, poids 0 |

PROD_COLISAGE est journalisée par `db/db2/20261209-1500_journalisation_prod_colisage.sql`.

## 4. Étiquettes

PDF (QuestPDF, Code 39 du socle) au format `ETIQCARTONL` × `ETIQCARTONH` mm, déposés par la connexion DB2
(`QSYS2.IFS_WRITE_BINARY`) dans `DOSSIERETIQCARTON` (analyse § 8, point 2 : ni partage réseau ni compte de plus) ; l'impression
reste faite ailleurs.

- **Carton** (`<opr6><carton4>-<horodatage>.pdf`, bouton Étiquette) : expéditeur (`ETIQEXPNOM`, `ETIQEXPVILLE` ; à défaut le nom
  de la société), destinataire (livraison de l'OPR), « Carton <OPR> - <n°> », Code 39 du code du carton.
- **Contenu** (`Contenu-<opr6><carton4>-<horodatage>.pdf`, à la clôture) : deux blocs par page, un par article / lot / commande
  (lot, code, réf. imprimé, désignation, commande client, n° de commande, quantité certifiée, date de fabrication = jour). Un
  échec n'annule pas la clôture (avertissement).

## 5. Écarts au PHP et au terminal

1. Carton sur un BL non modifiable ; carton vide non clôturable ; poids limité.
2. Contrôles refaits dans la transaction, carton verrouillé.
3. Confirmations (suppression, ouverture) dans l'écran : pas de fenêtre du navigateur (elles bloquent la tablette).
4. Nom des PDF : horodatage lisible au lieu de `microtime()`.

## 6. Paramètres et points à vérifier

- Script `db/db2/20261210-0900_SAASPARDEF_atelier_cartons.sql` : `DOSSIERETIQCARTON` (/home/etiquettesCAB), `ETIQCARTONL` /
  `ETIQCARTONH` (100), `ETIQEXPNOM` / `ETIQEXPVILLE` (PRINTOR : « PRINTOR PACKAGING », « 45305 ASCOUX », à saisir).
- **PROD_COLISAGE** : les trois PHP écrivent le n° dans `CARTON` et lisent `NUMERO_COLISAGE` ; le prototype fait comme eux.
  Vérifier la description de la table (DSPFFD).
- **IFS** : `QSYS2.IFS_WRITE_BINARY` (IBM i 7.3 TR ou plus) et droit d'écriture du profil de connexion sur le dossier.

## 7. Essais

- Tests : `ReglesConditionnementTests` (COL, état du carton, poids), `CodesCartonTests`, `EtiquettesCartonTests` (regroupement,
  PDF produits), `ReglesPrepaTests` (adresse de livraison).
- Parcours Playwright : `Atelier.StocksArticlesTests.Le_conditionnement_refuse_un_opr_et_un_carton_inexistants` (OPR 99999 inexistant ; lecture seule).
- Sur la tablette de la société 8 (VM), à faire : OPR préparé en SA4 → nouveau carton, ajout, retrait, clôture (poids, PDF de
  contenu dans /home/etiquettesCAB), étiquette carton (son code lu par la fonction 8), réouverture, suppression ; carton d'un
  OPR livré.
