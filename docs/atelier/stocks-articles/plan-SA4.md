# Lot SA4 : préparation OPR de StocksArticles : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans). Les étapes sont des cases à cocher.

**But :** livrer la fonction 3 « Sortie de stock - Prépa » de StocksArticles : choisir une ligne d'OPR, scanner les unités à
préparer, les sortir vers l'emplacement de préparation ; une unité pas encore fabriquée est déclarée au passage.

**Architecture :** tout est propre à la famille (PPG n'a pas cette fonction : sa préparation passe par le pré-BL), sauf la
déclaration des unités non fabriquées, qui **réutilise l'écriture du socle** (`EcrireDeclarationAsync`, rendue appelable dans une
transaction plus large) : `generePrepa` écrit pour elles exactement ce qu'écrit `genereSortieFab` (DOS010 type « P », A700F « MS »
valorisée, AB0020, SYN100), au dépôt principal et à l'emplacement de préparation. Aides de mouvement du socle (SA3) pour le reste.

**Sources (09/12) :** WinDev `FEN_SortieStockPrepa1` à `4` ; PHP `articles_controller.php` : `getOpr`, `getQuantitesStockArticle`,
`controleSSCC` (PREP), `generePrepa`.

Écrans : 1. n° d'OPR (et article, facultatif) ; 2. lignes non livrées de l'OPR (client, date, adresse de livraison ; par ligne :
article, commande, à préparer, préparé, stock, en cours de fabrication, OF affectés) — un article saisi et une seule ligne :
passage direct ; 3. la ligne (texte de l'OPR), le stock de l'article par lot et emplacement (dont SURPLUS), scan des étiquettes ;
4. récapitulatif (unités, quantité à sortir), Valider.

## Contraintes générales

- Comme SA3 (« go commit » après build et tests verts ; une PR pour le lot ; CRLF sauf fichiers LF).
- **Déclaration PPG et StocksArticles inchangées** (même écriture, même résultat).
- Étiquette : l'article doit être celui de la ligne (« Code barre incorrect : l'article ne correspond pas. »), SSCC de 18 ; un SSCC
  seul est accepté (comme SA2).
- Paramètres : `DEPOTPRINCIPAL`, `EMPLPREPA` (PRINTOR `emplacementPrepa=PREPA`, défaut de SAASPARDEF), `TYPESTOCKPF`,
  `MVTTRANSFERT`.

## Contrôles (controleSSCC PREP, au scan et à la validation)

Unité existante ; statut 0, 1 ou 2 (« déjà en préparation ou conditionnée ou expédiée ») ; DLU (AL00F.PLDLU du lot) dépassée :
refus « a une DLU dépassée » ; **article et indice de la ligne d'OPR** (ajout : le PHP ne le faisait qu'à l'étiquette) ; statut 0 :
l'OF de l'unité doit avoir une ligne AB0020 de l'article pour la commande de la ligne d'OPR (« Incohérence entre Commande OF et
Article. »).

## Écritures (generePrepa), en UNE transaction, sous le verrou PRTLCK de chaque OF déclaré

1. `OPR015.ODQPREP` += quantité des unités (le PHP prenait la quantité envoyée par le terminal : ici la somme relue).
2. Unités fabriquées (1, 2) : A900F « TE » de leur emplacement vers `EMPLPREPA` ; hors dépôt principal : A700F `MVTTRANSFERT` S / E
   vers le dépôt principal (SSCC en observation).
3. Unités à fabriquer (0), par OF et article : écriture de la déclaration du socle (ligne AB0020 de la commande de l'OPR, dépôt
   principal, `EMPLPREPA`, non soldé).
4. PROD_ENTITE : statut 3, dépôt principal, `EMPLPREPA`, OPR et ligne d'OPR, opérateur de sortie (et de mise en stock pour les
   unités déclarées). Après : STOREVNAV des dépôts touchés.

## Décisions prises (à relire)

1. Un A900F par unité, SSCC en observation (le PHP en écrivait un par article / OF / emplacement, sans observation) : même total.
2. Contrôle de l'article de la ligne refait par le serveur (saisie d'un SSCC seul).
3. Les commentaires de l'OPR (OETXT) et le texte de la ligne (OPR016) s'affichent dans l'écran au lieu de fenêtres surgissantes.

---

### Tâche 1 : écriture de la déclaration appelable dans une transaction (socle)

- `AtelierDb2.EcrireDeclarationAsync` : `protected` (était privée) ; `DeclarerFabricationAsync` inchangée (verrou + transaction
  + recalcul autour).
- [x] Build et tests ; « go commit » : `Atelier : déclaration appelable dans une transaction (lot SA4)`.

### Tâche 2 : lecture de l'OPR et du stock de l'article

- Partage : `OprStocks(int Numero, string Client, string DatePrevue, string LivraisonNom, string LivraisonCodePostal, string
  LivraisonVille, string Commentaires, IReadOnlyList<LigneOprStocks> Lignes)`, `LigneOprStocks(...)`, `StockArticleStocks(string
  Lot, string Emplacement, decimal Quantite)` ; `IStocksArticles.OprAsync(int opr, string article)`,
  `StockArticleAsync(string article)`.
- Serveur : `StocksArticlesDb2.Opr.cs` (requêtes de `getOpr` et `getQuantitesStockArticle`) ; règle `ReglesPrepa.Livraison`
  (adresse : livraison de la ligne de commande, sinon adresse de la commande, sinon client) ; tests.
- [x] Build et tests ; « go commit » : `Atelier : lecture des OPR de StocksArticles (lot SA4)`.

### Tâche 3 : contrôle PREP, préparation et écrans

- Partage : `ControlePrepa(int Opr, int Ligne, IReadOnlyList<string> Sscc)`, `PrepaStocks(…)` ; `IStocksArticles.ControlerPrepaAsync`,
  `PreparerAsync` ; règles `ReglesPrepa.Refus` (statut, DLU, article) et tests.
- Serveur : `StocksArticlesDb2.PreparerAsync` (écritures ci-dessus) ; écrans `/atelier/stocks-articles/prepa` (4 étapes) ;
  fonction 3 active.
- [x] Build et tests ; « go commit » : `Atelier : sortie de stock prépa de StocksArticles (lot SA4)`.

### Tâche 4 : documentation et parcours

- `analyse-SA4.md` ; analyse § 7 ; guide ; avancement ; reste à faire ; `mkdocs.yml` ; parcours : OPR inexistant refusé.
- [x] « go commit » : `Atelier : documentation de la préparation OPR de StocksArticles (lot SA4)`.
