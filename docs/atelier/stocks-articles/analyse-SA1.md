# Lot SA1 : famille Stocks articles et consultations (08-09/12/2026)

*Plan : [plan-SA1.md](plan-SA1.md) ; analyse de la version : [analyse.md](analyse.md).*

## 1. Ce qui est livré

- **Famille Stocks articles** : `NetPrint.Modules.Atelier.StocksArticles` (serveur), `.Partage`, `.Client` (bibliothèque
  Razor), `.Tests`. Version `STOCKSARTICLES` : menu de 13 fonctions aux libellés du terminal, 10 droits `AUTO_*`
  (`StocksArticlesDb2.ColonnesDroits`), API `/api/atelier/stocks-articles` réservée à la famille (`ExigerFamille`).
- **Société 8 à deux applications** : `VERSIONS` = `PPG,STOCKSARTICLES` ; écran de choix pour un opérateur qui a des droits
  dans les deux, menu direct sinon.
- **Fonctions 9, 10, 11** : informations unité (et réédition de l'étiquette), consultation d'une référence (avec l'image de
  l'article), consultation d'un emplacement.

## 2. Ce qui est remonté au socle

| Quoi | Pourquoi |
|---|---|
| Consultation d'une référence : requêtes (`LignesStockAsync`, `UnitesStockAsync`), service (`AtelierService.StockReferenceAsync`), écran (`ConsultationReference`), API `/api/atelier/reference` (même adresse qu'avant pour PPG) | Même service PHP dans les deux applications (`getEmplacementsArticle` d'ArticlesController) |
| Image de l'article (`ImageArticle`, `/api/atelier/article/image`, SPF019.AIMAGE) | `FEN_Image` dans les deux WinDev (absente de la reprise de PPG au lot T2 : ajoutée à PPG au passage) |
| Données d'une unité (`UniteAtelier`, `FicheUnite`, `ContenuEmplacement`) et briques de lecture (`ColonnesUnite`, `JointuresUnite`, `LireUnite`, `ExecuterAsync`) | Mêmes colonnes ; chaque famille garde ses propres requêtes |
| Règles communes (`ReglesConsultationCommunes` : statuts hors stock, longueurs, « commence par ») ; droit commun `DroitsCommuns.Consultation` | Identiques ; même droit, même colonne dans les deux versions |

## 3. Écarts entre StocksArticles et PPG (et avec le PHP)

| Point | StocksArticles (ArticlesController) | PPG (GRAPPG) |
|---|---|---|
| SSCC de 9 caractères | complété par `PARTIEFIXESSCC` (refus clair s'il manque) | complété par des zéros |
| Fiche d'une unité | jointures **internes** article / OF / client ; **tous statuts** (une unité détruite s'affiche) ; pas de palette groupée | jointures externes ; statut 6 exclu ; palettes « G » |
| Contenu d'un emplacement | sans filtre de quantité ; tri emplacement, article, SSCC | quantité > 0 |
| Réédition de l'étiquette | `DOS159NAV` (société + SSCC) | `DOS158NAV` (société, SSCC, profil d'impression) |

Écart au PHP repris de PPG : les requêtes sont paramétrées et limitées à la société ; la consultation d'un emplacement est
plafonnée à 500 unités.

## 4. Paramètres de la société 8

Un seul jeu de valeurs pour PPG et StocksArticles (même installation PHP). À saisir le 08/12 (corrige aussi PPG, qui tournait sur
les défauts de Graphidecor) :

```sql
INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD) VALUES
  (8, 'ATELIER', 'EMPLMS',          ' ', '0000',      CURRENT TIMESTAMP, 'JDC'),
  (8, 'ATELIER', 'EMPLPREBL',       ' ', 'PREPA',     CURRENT TIMESTAMP, 'JDC'),
  (8, 'ATELIER', 'DEPOTSDEPRECIES', ' ', '4,24',      CURRENT TIMESTAMP, 'JDC'),
  (8, 'ATELIER', 'PARTIEFIXESSCC',  ' ', '370085211', CURRENT TIMESTAMP, 'JDC'),
  (8, 'ATELIER', 'MVTTRANSFERT',    ' ', 'TR',        CURRENT TIMESTAMP, 'JDC'),
  (8, 'ATELIER', 'MVTPREPA',        ' ', 'SP',        CURRENT TIMESTAMP, 'JDC');
UPDATE NP11F.SAASPARVAL SET PAVAL = 'PPG,STOCKSARTICLES' WHERE RSOC = 8 AND PADOM = 'ATELIER' AND PACLE = 'VERSIONS';
```

`USERS_TAB` doit avoir les colonnes `AUTO_MISE_EN_STOCK`, `AUTO_MISE_EN_STOCK_SURPLUS`, `AUTO_CONDITIONNEMENT`,
`AUTO_TRANSFERT_EMPLACEMENT` : le socle lit à chaque connexion les colonnes de toutes les versions (sinon toutes les connexions
de tablette échouent).

## 5. Décisions

- **Pas de chargement différé** des familles dans le navigateur : une bibliothèque de famille pèse quelques centaines de Ko,
  sans commune mesure avec le runtime .NET (plusieurs Mo, déjà en cache). À revoir si une famille dépasse 1 Mo.
- Pas d'implémentation propre à une version dans la famille Stocks articles pour l'instant (`Versions/` viendra avec PET).

## 6. Essais

- Tests : `MenuStocksArticlesTests`, `ReglesConsultationStocksTests`, `ConsultationsCommunesTests`, `ReglesAtelierVersions`
  (deux familles, droits communs à même colonne).
- Parcours Playwright : `Atelier.StocksArticlesTests` (variable `NETPRINT_PARCOURS_ATELIER_STOCKS = O`) ; les parcours de PPG
  choisissent la version PPG sur l'écran de choix (`NETPRINT_PARCOURS_ATELIER_VERSION`).
- Sur la tablette de la société 8 (VM) : écran de choix, menu Stocks articles, fiche d'une unité (SSCC complet et 9 chiffres),
  unité détruite, réédition (DOS159NAV), référence avec image, emplacement ; PPG inchangé sauf le bouton « Image ».
