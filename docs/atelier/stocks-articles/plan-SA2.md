# Lot SA2 : déclaration de fabrication de StocksArticles : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans). Les étapes sont des cases à cocher.

**But :** livrer la fonction 1 « Déclaration de fabrication » de StocksArticles, en remontant au socle ce qu'elle partage avec
PPG : les dépôts proposés à la tablette (`APDepots`), les articles d'un OF (`getofarticles`) et l'**écriture** de la
déclaration (`GRAGenereSortieFab` / `genereSortieFab`, 98 % commun).

**Architecture :** l'écriture (PROD_ENTITE, DOS010, A700F, AB0020, SPF010, AB001, SYN100, verrou PRTLCK, STOREVNAV) passe dans
le socle avec deux données de plus : la **ligne d'OF** (0 = dernière ligne de l'article / indice, comme PPG) et le **dépôt**
(déjà là). Chaque famille garde son service et ses écrans : PPG trouve l'OF par les unités et prend le dépôt principal ;
StocksArticles fait choisir l'OF, le dépôt et l'article, puis lit les **étiquettes GS1** des palettes.

**Comparaison des sources (09/12) :** voir `analyse-SA2.md` (tâche 4) ; écarts du PHP de StocksArticles : ligne AB0020 au lieu
de l'article, dépôt choisi par l'opérateur, refus si le total transmis diffère de la somme des unités (le prototype calcule
toujours la somme : rien à transmettre), pas d'observation A700F (le prototype garde le SSCC en observation, comme PPG).

## Contraintes générales

- Comme SA1 (« go commit » après build et tests verts ; une PR pour le lot ; CRLF sauf fichiers LF).
- **PPG inchangé** (mêmes adresses : `/api/atelier/stock/depots`, `/api/atelier/stock/of`, `/api/atelier/declaration`).
- Code-barre d'une palette (FEN_DeclarationFab3, `ControleCodeBarre`) : identifiants GS1 `241` (article, en tête), `10` (OF :
  n° + clé), `37` (quantité), `00` (SSCC, 18 caractères), séparés par `|` (ou le caractère GS, code 29). Une saisie sans
  séparateur est un SSCC.

## Points d'attention pour la relecture

1. **Étiquette d'un autre article ou d'un autre OF** : refus avant tout appel au serveur (messages du WinDev), et contrôle
   serveur de l'article et de l'OF de chaque unité (le PHP ne le faisait pas).
2. **Unité scannée deux fois** : « L'unité doit être unique. »
3. **Ligne d'OF soldée ou modifiée entre l'écran 2 et la validation** : la ligne est relue et verrouillée dans la transaction.
4. **Dépôt hors de la liste de la tablette** (B100F.DTABLET ≠ O) : refus.
5. **Déclaration PPG** : même résultat qu'avant (parcours PPG, tests `ReglesDeclarationTests` déplacés au socle).

---

### Tâche 1 : dépôts proposés et articles d'un OF remontés au socle

- Partage du socle : `DepotAtelier`, `ArticlesOf`, `ArticleOf` (déplacés) ; `IAtelier.DepotsAsync`, `ArticlesOfAsync`.
- Socle serveur : `AtelierDb2.DepotsAsync`, `DepotAsync`, `ArticlesOfAsync` (déplacés, même SQL) ; `AtelierService` (mêmes
  contrôles que PPG) ; API `/api/atelier/stock/depots` et `/api/atelier/stock/of` (déplacées, mêmes adresses).
- Famille Produits finis : méthodes et endpoints retirés ; écrans : `IAtelier` pour ces deux appels.
- Coque : `AtelierHttp`.
- [x] Déplacer ; build et tests (Julien) ; « go commit » : `Atelier : dépôts et articles d'un OF dans le socle (lot SA2)`.

### Tâche 2 : écriture de la déclaration remontée au socle

- Socle : `Donnees/AtelierDb2.Declaration.cs` (déplacé : `DeclarationAEcrire` + `int Ligne = 0`, `DeclarationEcrite`,
  `DeclarerFabricationAsync`, `RecalculerStockAsync`) ; `Donnees/VerrousApplicatifs.cs` (déplacé) ;
  `Services/ReglesDeclaration.cs` (déplacé sauf `Refus`, propre à PPG, qui reste dans `ReglesDeclarationPpg`) et
  `ValorisationDeclaration` ; tests correspondants déplacés dans `NetPrint.Modules.Atelier.Tests`.
- `Ligne > 0` : la ligne AB0020 est lue (et verrouillée) par son n° ; l'article et l'indice sont ceux de la ligne ; refus si la
  ligne n'existe pas ou n'est pas l'article des unités.
- [x] Test : `Ligne_donnee_prend_l_article_de_la_ligne` (règle sans base : `ReglesDeclaration.ArticleAttendu`) ; déplacer ;
  build et tests ; « go commit » : `Atelier : écriture de la déclaration de fabrication dans le socle (lot SA2)`.

### Tâche 3 : déclaration de fabrication de StocksArticles

- Partage : `DeclarationStocks(int NumeroOf, string CleOf, int Ligne, int Depot, IReadOnlyList<string> Sscc, bool ASolder)`,
  `IStocksArticles.DeclarerFabricationAsync` (renvoie `DeclarationFaite` de la famille : OF, article, unités, quantité, n° de
  sortie, soldée, avertissements), `IStocksArticles.ControlerDeclarationAsync(ControleDeclaration)` (contrôle MES des unités
  scannées : existence, statut 0, article et OF de la ligne ; renvoie les unités).
- Règles : `ReglesCodeBarre.Lire(string scan) → (Article, Of, Quantite, Sscc)` et `ReglesCodeBarre.Refus(lecture, article, of)`
  (messages du WinDev) ; tests `ReglesCodeBarreTests` : étiquette complète, sans séparateur (SSCC seul), caractère GS,
  article différent, OF différent, les deux, SSCC ≠ 18 caractères.
- Écrans (`/atelier/stocks-articles/declaration`) : 1. OF et dépôt (liste des dépôts, dépôt principal par défaut) ; 2. articles
  de l'OF (non soldés d'abord, en cours = lancé − fabriqué ; un seul : passage direct) ; 3. scan des étiquettes (une ligne par
  unité, contrôle local puis serveur) ; 4. récapitulatif (quantités par nombre d'unités, total) et « À solder », Valider.
- Fonction 1 active dans le menu.
- [x] Tests, écrans, service ; build et tests ; « go commit » : `Atelier : déclaration de fabrication de StocksArticles (lot SA2)`.

### Tâche 4 : documentation et parcours

- `docs/atelier/stocks-articles/analyse-SA2.md` (comparaison, règles, écarts, essais) ; analyse § 7 (SA2 fait) ; guide
  technique (fonctions remontées) ; avancement ; reste à faire ; `mkdocs.yml`.
- Parcours : ajouter la déclaration aux refus de `StocksArticlesTests` (OF inexistant).
- [x] « go commit » : `Atelier : documentation de la déclaration de StocksArticles (lot SA2)`.
