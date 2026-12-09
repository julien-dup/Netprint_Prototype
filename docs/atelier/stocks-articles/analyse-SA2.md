# Lot SA2 : déclaration de fabrication de StocksArticles (09/12/2026)

*Plan : [plan-SA2.md](plan-SA2.md) ; analyse de la version : [analyse.md](analyse.md).*

## 1. Ce qui est livré

- **Fonction 1 « Déclaration de fabrication »** de StocksArticles (`FEN_DeclarationFab1` à `4`, `genereSortieFab`), écran
  `/atelier/stocks-articles/declaration` :
  1. OF (n° et clé) et dépôt : dépôts proposés aux tablettes (B100F.DTABLET = O), dépôt principal de la société par défaut ;
  2. articles de l'OF : non soldés d'abord, quantité en cours (lancé − fabriqué) ; un seul article : passage direct ;
  3. scan des étiquettes des palettes, une ligne par unité (retrait possible) ;
  4. récapitulatif (unités par quantité, total), « À solder », Valider ; retour à l'écran 1, dépôt gardé.
- API de la famille : `GET /api/atelier/stocks-articles/declaration/contexte`, `POST …/declaration/controle`,
  `POST …/declaration`. Droit : `AUTO_DECLARATION_FAB`.

## 2. Ce qui est remonté au socle

| Quoi | Pourquoi |
|---|---|
| Dépôts proposés à la tablette et articles d'un OF (`IAtelier.DepotsAsync`, `ArticlesOfAsync` ; `/api/atelier/stock/depots`, `/api/atelier/stock/of`, mêmes adresses qu'avant pour PPG) | Mêmes services PHP (`APDepots`, `getofarticles`) dans les deux applications |
| Écriture de la déclaration (`AtelierDb2.DeclarerFabricationAsync`, `DeclarationAEcrire`, verrou PRTLCK, `ReglesDeclaration`, recalcul STOREVNAV) | `GRAGenereSortieFab` (PPG) et `genereSortieFab` (StocksArticles) identiques à 98 % ; les deux écarts deviennent des données (ligne d'OF, dépôt) |

Restent dans les familles : l'écran, le service (contrôles propres) et, pour PPG, `ReglesDeclarationPpg.Refus` (une seule
unité, un seul OF).

## 3. Comparaison des deux PHP (`GRAGenereSortieFab` / `genereSortieFab`)

| Point | StocksArticles | PPG | Prototype |
|---|---|---|---|
| Article de l'OF | **ligne AB0020** choisie à l'écran 2 | dernière ligne de l'article / indice des unités | `DeclarationAEcrire.Ligne` (0 = comme PPG) ; la ligne est relue et verrouillée dans la transaction, refus si ce n'est plus l'article |
| Dépôt | **choisi** par l'opérateur | dépôt principal (paramètre) | `DeclarationAEcrire.Depot` ; StocksArticles : refus d'un dépôt non proposé aux tablettes |
| Quantité | refus si le total transmis diffère de la somme des unités | somme des unités | toujours la somme des unités relues (rien à transmettre) |
| Observation A700F | vide | 1re unité | 1re unité (comme PPG) |
| Écritures (PROD_ENTITE, DOS010, A700F, AB0020, SPF010, AB001, SYN100) | identiques | identiques | une seule transaction, sous le verrou « DOSSIER » de l'OF (lot T1) |

## 4. Contrôles

**Étiquette** (`ControleCodeBarre`, `ReglesCodeBarre` du Partage de la famille, exécuté par la tablette avant tout appel) :
identifiants GS1 `241` (article, en tête), `10` (OF), `37` (quantité), `00` (SSCC), séparés par `|` ou le caractère GS (29).
Messages du terminal, dans son ordre : « Code barre incorrect : l'article et le dossier ne correspondent pas. », « …l'article ne
correspond pas. », « …le dossier ne correspond pas. », « Le code SSCC est incorrect. » (SSCC ≠ 18 caractères), « L'unité doit
être unique. ». L'OF est comparé sans « / », sans casse et sans zéros de tête (« 012345A » = « 12345/A »).

**Serveur** (contrôle MES de `controleSSCC`, à chaque scan et de nouveau à la validation ; `ReglesDeclarationStocks`) : au moins une
unité ; unités uniques ; ligne toujours sur l'OF ; pour chaque unité, dans l'ordre du scan : existante (« Unité inexistante. »),
déclarée (statut 0, sinon « déjà fabriquée »), de l'article / indice de la ligne, de l'OF choisi.

## 5. Écarts au terminal et au PHP

- **Saisie d'un SSCC seul** (sans séparateur) acceptée : le terminal ne lisait que des étiquettes. Un SSCC de 9 caractères est
  complété par `PARTIEFIXESSCC` ; l'article et l'OF sont alors contrôlés par le serveur seulement.
- Le contrôle de l'article et de l'OF de chaque unité est **refait par le serveur** (le PHP ne le faisait pas : seule la
  tablette lisait l'étiquette).
- Un refus à la validation (unité déclarée entre-temps, OF verrouillé…) laisse l'écran 4 et les unités scannées en place.

## 6. Paramètres

`DEPOTPRINCIPAL` (dépôt par défaut ; PRINTOR `depotPrincipal=1`, déjà la valeur par défaut de SAASPARDEF), `TYPESTOCKPF`
(type de stock de l'entrée A700F), `EMPLMS` (emplacement des unités déclarées ; société 8 : `0000`, SQL du lot SA1),
`PARTIEFIXESSCC` (SSCC courts). Rien de nouveau à saisir pour la société 8.

## 7. Essais

- Tests : `ReglesCodeBarreTests` (étiquette complète, SSCC seul, caractère GS, OF « 12345/A » et « 012345A », article ou OF
  différent, les deux, SSCC ≠ 18), `ReglesDeclarationStocksTests` (inexistante, déjà fabriquée, autre indice, autre article,
  autre OF, doublons), `ReglesDeclarationTests` (socle, PPG inchangé).
- Parcours Playwright : `Atelier.StocksArticlesTests.La_declaration_refuse_un_of_inexistant` (lecture seule).
- Sur la tablette de la société 8 (VM), à faire : déclaration d'un OF à un article puis à plusieurs, étiquette d'un autre
  article / OF, unité scannée deux fois, « À solder » ; vérifier DOS010, A700F, AB0020 et le stock ; déclaration PPG inchangée.
