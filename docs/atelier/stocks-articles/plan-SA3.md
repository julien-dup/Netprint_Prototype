# Lot SA3 : mises en stock et transferts de StocksArticles : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans). Les étapes sont des cases à cocher.

**But :** livrer les fonctions 2 « Mise en stock magasin », 4 « Mise en stock surplus », 5 « Transfert surplus » et 6 « Transfert
total d'un emplacement » de StocksArticles, en remontant au socle ce qu'elles partagent avec PPG : l'emplacement
(`emplacement/{code}`) et le **rangement** (`genereTransfertEmplacement`, déjà repris pour PPG au lot T3 : `RangerAsync`).

**Architecture :** le socle reçoit la lecture d'un emplacement et l'écriture du rangement (A900F « TE », PROD_ENTITE statut 2,
OPR015 si l'unité était en prépa), avec ses aides de mouvement (transaction, unités relues et verrouillées, A900F, A700F de
transfert, famille de l'article, recalcul STOREVNAV). Le contrôle des statuts à l'écriture (`controleStatutsSSCC`, identique dans les deux PHP) monte aussi. La
famille StocksArticles écrit le **transfert de dépôt** `genereTransfertDepot` (propre à elle : A700F « TR » S / E vers
l'emplacement scanné, ou A900F si même dépôt, SYN100 « TD ») avec ces aides. Un composant d'écran commun aux fonctions 2, 4 et 5
(emplacement, scan, récapitulatif) ; la fonction 6 a son écran.

**Sources (09/12) :** WinDev `FEN_MiseEnStockMagasin1/2`, `FEN_MiseEnStockSurplus1/2`, `FEN_TransfertSurplusMagasin1/2`,
`FEN_TransfertCompletEmplacement1/2` ; PHP `articles_controller.php` : `controleSSCC` (MSP, MSS, SVM), `genereTransfertEmplacement`,
`genereTransfertDepot`, `getUnitesEmplacements` ; `bobines_controller.php` : `getEmplacement` (`/emplacement/{code}`).

| Fonction | Écrans | Contrôle au scan | Écriture | Destination |
|---|---|---|---|---|
| 2 Mise en stock magasin | emplacement → unités → liste | MSP : fabriquée, pas déjà dans l'emplacement, statut 1 / 2 / 3 | `genereTransfertEmplacement` | emplacement scanné, même dépôt |
| 4 Mise en stock surplus | idem | MSS : fabriquée, statut 1 / 2 | `genereTransfertDepot` | dépôt surplus (`DEPOTSURPLUS`), emplacement scanné |
| 5 Transfert surplus | idem | SVM : au dépôt surplus, fabriquée, statut 1 / 2 | `genereTransfertDepot` | dépôt principal, emplacement scanné |
| 6 Transfert total d'un emplacement | origine + destination → unités de l'origine (retrait possible) | aucun (statuts 1 à 4 à l'écriture) | `genereTransfertEmplacement` | emplacement de destination |

## Contraintes générales

- Comme SA2 (« go commit » après build et tests verts ; une PR pour le lot ; CRLF sauf fichiers LF).
- **PPG inchangé** : mêmes adresses (`/api/atelier/stock/emplacement`, `/stock/stockage`, `/stock/rangement`), mêmes refus.
- Étiquettes : pour ces quatre fonctions, le terminal ne contrôle que la longueur du SSCC (18) et l'unicité (pas l'article ni
  l'OF) : `ReglesCodeBarre.RefusSscc`. Un SSCC seul est accepté (comme SA2 ; 9 caractères : partie fixe).
- Au plus 100 unités par opération (garde technique : liste `IN` de la requête ; le PHP n'a pas de limite).

## Décisions prises (à relire)

1. **Dépôt principal de la fonction 5** : paramètre `DEPOTPRINCIPAL` (comme SA2), pas `STO005.PSDEPP` que renvoyait
   `/emplacement` au terminal. PRINTOR : `depotPrincipal=1` = défaut de SAASPARDEF. À vérifier que PSDEPP vaut aussi 1.
2. **Fonction 6** : les unités de l'emplacement d'origine **exact** (le PHP prenait les emplacements qui *commencent par* la
   saisie, ce qui déplacerait A010… en saisissant A01) ; statuts hors stock (0, 5, 6, 7) exclus.
3. **Contrôles refaits à l'écriture** (le PHP ne contrôlait que les statuts 1 à 4) : mêmes règles qu'au scan, unités relues et
   verrouillées dans la transaction.
4. Pas de contrôle du dépôt de l'emplacement scanné (le PHP n'en fait pas ; `STO050.ESDEP` affiché pour information).

## Points d'attention pour la relecture

1. **Unité en prépa (statut 3) mise en stock** (fonction 2) : OPR détaché, `OPR015.ODQPREP` diminuée (comme le PHP et PPG).
2. **Transfert surplus d'une unité déjà au dépôt de destination** : A900F seulement (pas d'A700F), comme le PHP.
3. **Emplacement d'origine vide** (fonction 6) : refus « Emplacement vide ou non trouvé. » avant l'écran 2.
4. **Unité retirée de la liste** (fonction 6) : seules les unités restantes sont transférées.
5. **Rangement PPG** (stockage, rangement Kimmel) : même résultat qu'avant (parcours PPG, tests `ControlesUnites`).

---

### Tâche 1 : emplacement remonté au socle

- Partage du socle : `EmplacementAtelier` (déplacé de PPG) ; `IAtelier.EmplacementAsync(code)`.
- Socle serveur : `AtelierDb2.EmplacementAsync` (déplacé, même SQL STO050 / STO005) ; `ReglesConsultationCommunes.FormaterEmplacement`
  (déplacé de `ReglesMouvements`) ; `AtelierService.EmplacementAsync` (« Emplacement inexistant. ») ; API `/api/atelier/stock/emplacement`
  (déplacée, même adresse).
- Famille Produits finis : méthode et endpoint retirés ; écrans : `Atelier.EmplacementAsync`. Coque : `AtelierHttp`.
- [x] Tests de mise en forme déplacés ; build et tests ; « go commit » : `Atelier : emplacement dans le socle (lot SA3)`.

### Tâche 2 : rangement et aides de mouvement remontés au socle

- Socle : `Donnees/AtelierDb2.Mouvements.cs` : `UniteMouvement`, `MouvementEcrit`, `RangementAEcrire`, `RangerAsync`,
  `RecalculerStocksAsync(MouvementEcrit)` (STOREVNAV, avertissements) ; aides `protected` : `TransactionAsync`,
  `UnitesMouvementAsync`, `ExigerToutes`, `FamilleAsync`, `InsererA900Async`, `InsererTransfertA700Async`.
- Socle : `ReglesMouvementsCommuns` (`StatutsDeplacables`, `RefusStatut`, `LibelleStatut`) : `controleStatutsSSCC` est le même dans
  les deux PHP (statuts 1 à 4, même message) ; test `Statut_d_une_unite_deplacee` déplacé.
- PPG : `SuitesMouvementAsync` = recalcul du socle + étiquettes « P » ; appels de `RefusStatut` vers le socle.
- [x] Déplacer ; build et tests ; « go commit » : `Atelier : rangement dans le socle (lot SA3)`.

### Tâche 3 : fonctions 2 et 6 (rangement)

- Partage : `MouvementStocks(IReadOnlyList<string> Sscc, string Emplacement)`, `ControleMouvement(string Type, IReadOnlyList<string>
  Sscc, string Emplacement)`, `OperationStocks(string Message, IReadOnlyList<string> Avertissements)` ; types `MSP`, `MSS`, `SVM` ;
  `IStocksArticles.ControlerMouvementAsync`, `MettreEnStockAsync`, `UnitesEmplacementExactAsync`, `TransfererEmplacementAsync` ;
  `ReglesCodeBarre.RefusSscc`.
- Règles : `ReglesMouvementsStocks.Refus(type, unite, emplacement, depotSurplus)` (messages du PHP) et `StatutsEcriture` (1 à 4) ;
  tests `ReglesMouvementsStocksTests` (MSP : déclarée, déjà dans l'emplacement, conditionnée ; MSS ; SVM : hors surplus).
- Écrans : composant `EcranMouvementUnites` (emplacement → scan → liste et Valider) ; pages `/atelier/stocks-articles/mise-en-stock`
  et `/transfert-emplacement` (origine, destination, liste des unités de l'origine, retrait, Valider). Fonctions 2 et 6 actives.
- [x] Tests, écrans, service ; build et tests ; « go commit » : `Atelier : mise en stock magasin et transfert d'emplacement de StocksArticles (lot SA3)`.

### Tâche 4 : fonctions 4 et 5 (transfert de dépôt)

- Famille : `StocksArticlesDb2.TransfererDepotAsync(TransfertStocksAEcrire)` (`genereTransfertDepot`) ; service : dépôt surplus
  (`DEPOTSURPLUS`) ou principal (`DEPOTPRINCIPAL`), code de mouvement `MVTTRANSFERT` (refus s'il manque) ; pages
  `/atelier/stocks-articles/mise-en-stock-surplus` et `/transfert-surplus` (composant de la tâche 3). Fonctions 4 et 5 actives.
- [ ] Tests (même dépôt → A900F seul : règle sans base `ReglesMouvementsStocks.MemeDepot`) ; build et tests ; « go commit » :
  `Atelier : mise en stock surplus et transfert surplus de StocksArticles (lot SA3)`.

### Tâche 5 : documentation et parcours

- `analyse-SA3.md` ; analyse § 7 ; guide ; avancement ; reste à faire ; `mkdocs.yml`.
- Parcours : refus « Emplacement inexistant » des fonctions 2, 4, 5, 6 (`StocksArticlesTests`).
- [ ] « go commit » : `Atelier : documentation des mouvements de StocksArticles (lot SA3)`.
