# Lot SA6 : sortie destruction et inventaire SSCC de StocksArticles (10/12/2026)

*Plan : [plan-SA6.md](plan-SA6.md) ; analyse de la version : [analyse.md](analyse.md).*

## 1. Ce qui est livré

| Fonction | Écran | Droit |
|---|---|---|
| 12 Sortie destruction (`FEN_SortieDestructionUnite1`, `2`) | `/atelier/stocks-articles/sortie` : Sortie ou Destruction, n° de bon, scan (contrôle SOR), récapitulatif, Valider | `AUTO_DESTRUCTION` |
| 13 Inventaire SSCC (`FEN_InventaireSSCC1`) | `/atelier/stocks-articles/inventaire` : inventaire en cours et emplacement, scan des SSCC, Valider | `AUTO_INVENTAIRE` |

API : `POST /api/atelier/stocks-articles/sortie/controle`, `POST …/sortie`, `GET …/inventaire`, `POST …/inventaire/pointage`.
Propres à la famille (PPG n'a pas ces fonctions ; son lot T7 remontera la sortie au socle s'il la reprend).

## 2. Sortie destruction

- **SOR** (au scan et à la validation) : statut 1 ou 2 seulement ; sinon « conditionnée » (4), « expédiée » (5), « détruite » (6),
  « inutilisable » (7), « en prépa » (3), « non fabriquée » (0).
- **genereSortie**, une transaction, unités relues et verrouillées (statuts 1 à 4, socle) : par unité, A700F S (dépôt, emplacement,
  lot, code `MVTSORTIESIMPLE` ou `MVTDESTRUCTION`, MVBON = n° de bon, SSCC en observation), SYN100 « SQ » si l'OF est
  synchronisé, PROD_ENTITE statut 6 ; STOREVNAV après.
- Écarts : contrôles refaits à la validation ; n° de bon limité à 10 caractères (longueur de MVBON à vérifier) ; une transaction
  (le PHP remettait le statut à la main si l'A700F échouait).

## 3. Inventaire SSCC

- Inventaire en cours (STOS10E.ETAT = E, sinon « Inventaire non trouvé ou soldé ») ; emplacement existant (socle).
- **pointeSSCC**, une transaction : STOS20 (société, inventaire, emplacement, SSCC, « N », 0) ; SSCC de 9 caractères complété par
  la partie fixe, puis à 18 par des zéros (comme le PHP) ; **ajout** : un SSCC déjà pointé sur l'inventaire est refusé (le PHP
  l'insérait de nouveau). Pas de contrôle d'existence de l'unité, pas de mouvement (comme le PHP).
- STOS20 journalisée : `db/db2/20261210-1000_journalisation_stos20.sql`.

## 4. Paramètres et points à vérifier

- Script `db/db2/20261210-1000_SAASPARDEF_atelier_sorties.sql` : `MVTSORTIESIMPLE` (SS), `MVTDESTRUCTION` (défaut DU ; **PRINTOR :
  SD**, à saisir pour la société 8).
- Longueur de A700F.MVBON ; noms des colonnes de STOS20 (le PHP insère par position).

## 5. Essais

- Tests : `ReglesSortieTests` (SOR, code par type, n° de bon), `ReglesInventaireTests` (SSCC pointés).
- Parcours Playwright : `Atelier.StocksArticlesTests.La_sortie_et_l_inventaire_refusent_l_inexistant` (lecture seule).
- Sur la tablette de la société 8 (VM), à faire : sortie simple et destruction (A700F SS / SD, MVBON, statut 6, stock), unité en
  prépa refusée ; pointage d'un emplacement sur un inventaire en cours, SSCC court, SSCC déjà pointé.

## 6. Bilan de StocksArticles (lots SA0 à SA6, 08-10/12/2026)

Les **13 fonctions** du terminal sont reprises. Remonté au socle en chemin, et donc déjà prêt pour les versions suivantes :
consultation d'une référence et image de l'article (SA1), dépôts et articles d'un OF, écriture de la déclaration de fabrication
(SA2), emplacement, rangement, contrôle des statuts à l'écriture et aides de mouvement (SA3) ; la déclaration est appelable
dans une transaction (SA4) ; dépôt de fichiers sur l'IFS (SA5).

Scripts à appliquer pour StocksArticles : `20261209-1500_journalisation_prod_colisage`, `20261210-0900_SAASPARDEF_atelier_cartons`,
`20261210-1000_SAASPARDEF_atelier_sorties`, `20261210-1000_journalisation_stos20` ; valeurs de la société 8 : `ETIQEXPNOM`,
`ETIQEXPVILLE`, `MVTDESTRUCTION` = SD (en plus de celles de SA1).
