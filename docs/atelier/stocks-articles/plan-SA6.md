# Lot SA6 : sortie / destruction et inventaire SSCC de StocksArticles : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans). Les étapes sont des cases à cocher.

**But :** livrer les deux dernières fonctions de StocksArticles : 12 « Sortie destruction » (sortie simple ou destruction
d'unités, avec un n° de bon) et 13 « Inventaire SSCC » (pointage des SSCC d'un emplacement pour un inventaire en cours).

**Architecture :** propres à la famille (PPG n'a pas ces fonctions : son lot T7 les reprendra s'il en a besoin, en remontant
alors la sortie au socle). Aides de mouvement du socle (SA3), contrôle des statuts à l'écriture (`ReglesMouvementsCommuns`),
emplacement du socle.

**Sources (10/12) :** WinDev `FEN_SortieDestructionUnite1`, `2`, `FEN_InventaireSSCC1` ; PHP `articles_controller.php` :
`controleSSCC` (SOR), `genereSortie`, `inventaireSSCC`, `pointeSSCC`.

## Fonction 12 : sortie destruction

- Écran : Sortie ou Destruction, n° de bon (facultatif, 10 caractères), scan des unités (SSCC : longueur, unicité ; contrôle SOR
  par le serveur), récapitulatif (unités, quantité), Valider.
- SOR : statut 4 « conditionnée », 5 « expédiée », 6 « détruite », 7 « inutilisable », 3 « en prépa », 0 « non fabriquée ».
- `genereSortie`, en une transaction, unités relues et verrouillées (statuts 1 à 4) : par unité, A700F S au dépôt et à
  l'emplacement de l'unité, code `MVTSORTIESIMPLE` (SS) ou `MVTDESTRUCTION` (PRINTOR : SD), MVBON = n° de bon, SSCC en
  observation, lot de l'OF ; SYN100 « SQ » si l'OF est synchronisé (une ligne par unité, comme le PHP depuis le 11/11) ;
  PROD_ENTITE statut 6. Après : STOREVNAV. Nouveaux paramètres : script `db/db2/20261210-1000_SAASPARDEF_atelier_sorties.sql`.

## Fonction 13 : inventaire SSCC

- Écran : n° d'inventaire (STOS10E, en cours : `ETAT = E`, sinon « Inventaire non trouvé ou soldé »), emplacement (existant),
  puis scan des SSCC (18 caractères, ou 9 complétés par la partie fixe), Valider ; retour à l'emplacement (inventaire gardé).
- `pointeSSCC` : STOS20 (société, inventaire, emplacement, SSCC sur 18 complété par des zéros à gauche, 'N', 0), en une
  transaction ; ajout : un SSCC déjà pointé sur cet inventaire est refusé (le PHP l'insérait de nouveau). STOS20 journalisée
  (`db/db2/20261210-1000_journalisation_stos20.sql`). Pas de contrôle de l'existence de l'unité (comme le PHP : l'inventaire
  compte ce qui est là).

## Points à vérifier (Julien)

1. Longueur de A700F.MVBON (le prototype tronque à 10).
2. Colonnes de STOS20 : `SOCIETE, INVENTAIRE, EMPLACEMENT, SSCC, A_SUPRIMER, QUANTITE_POINTEE` (le PHP insère par position ;
   noms relevés dans la fiche WebServicesPHP).

---

### Tâche 1 : sortie destruction (fonction 12)

- Partage : `TypesSortie` (S, D), `SortieStocks(string Type, string Bon, IReadOnlyList<string> Sscc)` ;
  `IStocksArticles.ControlerSortieAsync`, `SortirAsync`. Règles `ReglesSortie.Refus` (SOR), `Code` (type → paramètre) ; tests.
- Serveur : `StocksArticlesDb2.SortirAsync` ; écran `/atelier/stocks-articles/sortie` ; fonction 12 active ; script des paramètres.
- [x] Build et tests ; « go commit » : `Atelier : sortie destruction de StocksArticles (lot SA6)`.

### Tâche 2 : inventaire SSCC (fonction 13)

- Partage : `PointageInventaire(int Inventaire, string Emplacement, IReadOnlyList<string> Sscc)` ;
  `IStocksArticles.InventaireAsync(int)`, `PointerAsync`. Règle `ReglesInventaire.Sscc` (9 → partie fixe, 18 avec des zéros) ;
  tests.
- Serveur : `StocksArticlesDb2.Inventaire.cs` ; écran `/atelier/stocks-articles/inventaire` ; fonction 13 active ; script de
  journalisation.
- [ ] Build et tests ; « go commit » : `Atelier : inventaire SSCC de StocksArticles (lot SA6)`.

### Tâche 3 : documentation, parcours, bilan de StocksArticles

- `analyse-SA6.md` ; analyse § 7 (StocksArticles complète) ; guide ; avancement ; reste à faire ; `mkdocs.yml` ; parcours :
  inventaire inexistant, unité inexistante en sortie.
- [ ] « go commit » : `Atelier : documentation de la sortie destruction et de l'inventaire de StocksArticles (lot SA6)`.
