# Atelier « Produits finis » — lot T3 : rangement et transferts

Fonctions 5 « Stockage », 6 « Rangement Kimmel » (droit `AUTO_RANGELOG`), 17 « Transfert de dépôt »
(`AUTO_TRANSFERT_SURPLUS`) et 18 « Entrée simple » (`AUTO_DESTRUCTION`, comme le terminal). Sources : écrans StockageKimmel1 à 3,
TransfertCompletEmplacement1 et 2, TransfertDepot1 et 2, TransfertDepotDetail1, TransfertDepotGlobal1 à 3, EntreeSimple1 et 2 de
ProduitsFinisPPG ; PHP rest_netprint (`C:\SAAS\Outils\rest_netprint_PHP_Doc`) : `PPGcontroleSSCC` (types RAK, TRD),
`GRAStockageKimmel`, `genereTransfertEmplacement` (ArticlesController), `APGenereTransfertDepotDetail` / `Global`,
`APGenereEntreeSimple`, `emplacement/{code}` et `depot/{code}` (BobinesController), `APDepots`, `getofarticles`,
`attributionGS1`, `controleStatutsSSCC`.

Le rattachement libellé → écran des fonctions 5 et 6 suit l'ordre des boutons (analyse générale § 3, *à confirmer*).

## 1. Parcours de la tablette

| Fonction | Adresse | Parcours |
|---|---|---|
| 5 Stockage | `/atelier/produits-finis/stockage` | Emplacement de destination (contrôlé, à 9 caractères aussitôt) → unité ou palette « G » (contrôle RAK) → l'unité, ou la palette et ses unités → Valider → retour à l'emplacement |
| 6 Rangement Kimmel | `/atelier/produits-finis/rangement` | Emplacements d'origine et de destination (contrôlés) → unités de l'origine (lignes retirables) → Valider (toutes les unités restantes) |
| 17 Transfert de dépôt | `/atelier/produits-finis/transfert-depot` | Dépôts d'origine et de destination (dépôts `DTABLET = O`) → origine **en détail** : scan des unités (20 au plus), chacune contrôlée (TRD), lignes retirables → Valider ; origine **en global** : OF (+ article / indice) → choix de l'article (un seul : d'office) → saisie des palettes → Valider |
| 18 Entrée simple | `/atelier/produits-finis/entree-simple` | Dépôt, emplacement, OF, article, indice (contrôles) → saisie des palettes → Valider → retour, OF et article vidés |

Saisie des palettes (transfert global, entrée simple) : lignes « nombre × quantité » (5, puis 10), quantité par palette de
l'article proposée (SPF010 `ANPAL × AEMBP`), puis nombre de palettes et quantité totale **ressaisis** et comparés, comme le
terminal. Compte rendu : message, palettes « P » créées (« Lots attribués » du terminal), avertissements.

## 2. Contrôles

- **RAK** (stockage) : unité fabriquée, pas déjà dans l'emplacement, pas groupée sur une palette, statut 1 / 2 / 3 (sauf
  palette « G ») ; épuisée (quantité 0, hors « G ») refusée.
- **TRD** (transfert en détail) : quantité > 0, statut 1 / 2 / 3, dans le dépôt d'origine, pas dans celui de destination, ni
  dans un pré-BL (`EXP517`) ni dans une demande de déstockage en cours (`EXP520` / `EXP520D`, `DESTAT ≠ 'S'`).
- Écriture (rangement, transfert d'emplacement) : statut 1 à 4 (`controleStatutsSSCC`), « Unité … : opération impossible ».
- Emplacement : existant dans `STO050` (code mis en forme par `STO005.PSEMP1/2/3`) ; dépôt : existant dans `B100F` ; OF et
  article : `getofarticles` ; origine en détail / en global : `B100F.DTABTYP`.
- Droits : la fiche d'une unité et le contenu d'un emplacement acceptent désormais le droit de rangement **ou** de consultation
  (ils servent au stockage et au rangement Kimmel).

## 3. Écritures (une transaction chacune ; le PHP n'en a pas)

| Opération | Écritures |
|---|---|
| Stockage / Rangement Kimmel | Unités relues avec verrou (stockage : aussi les unités des palettes « G » scannées). Par unité : **A900F `TE`** (sauf palette « G ») au lot de l'OF, SSCC en observation ; unité en prépa (statut 3) : `OPR015.ODQPREP` diminué ; **PROD_ENTITE** : emplacement, statut 2, OPR détaché, opérateur de mise en stock. STOREVNAV par dépôt / article. |
| Transfert en détail | Par unité : **A700F `TD` S** (origine, `MVDEPX` = destination) et **E** (destination), lot de l'OF en `MVLOT` / `MVLOTX`, SSCC en `MVOBS`. Destination en détail : unité au dépôt de destination (statut 2). En global : unité soldée (statut 6, quantité 0), **pseudo-unité** de la destination augmentée (créée au besoin), A900F vers l'emplacement par défaut du dépôt (`DEMPDFT`, sinon `EMPLMS`). STOREVNAV origine et destination. |
| Transfert en global | Pseudo-unité de l'origine (`{dépôt:000}{article,-15}{indice,2}{lot}`) verrouillée : stock suffisant exigé, diminuée. A700F `TD` S / E ; A900F vers l'emplacement par défaut de la destination (sinon celui de l'origine). Destination en détail : **palettes « P »** (compteur GS1 `AA00082` table `G1`, statut 2) ; en global : pseudo-unité augmentée. |
| Entrée simple | **A700F `ES` E** au lot de l'OF, emplacement saisi, valorisée (`SOP20`, règle de la déclaration de fabrication). Dépôt en détail : palettes « P » dans l'emplacement saisi ; en global : pseudo-unité augmentée. **SYN100** si l'OF est synchronisé. |

Après la validation (n'annulent rien) : STOREVNAV de chaque stock touché ; **étiquette de chaque palette « P »** (DOS158NAV,
profil `PROFILIMPR` de l'opérateur, sinon son login, comme le PHP). Échec : avertissement affiché.

Codes mouvement : paramètres `ATELIER / MVTTRANSFERT` (TD) et `MVTENTREESIMPLE` (ES) (script
`db/db2/20261207-1600_SAASPARDEF_atelier_mouvements.sql` ; sans lui, TD et ES). `MVPRO` = `TABCAB` ; `MVCHRO` = heure et minute
(convention du prototype ; le PHP de l'entrée simple prenait max + 1 du jour).

## 4. Écarts au PHP (anomalies non reproduites)

- Transactions, unités verrouillées et statuts relus au moment d'écrire ; requêtes paramétrées ; A900F en colonnes nommées.
- Stockage d'une unité en prépa : la quantité préparée de l'OPR est rendue et l'OPR détaché, comme le transfert d'emplacement
  (GRAStockageKimmel les laissait).
- Transfert d'emplacement : seulement les unités du **code exact** de l'emplacement d'origine (le terminal prenait tous les
  emplacements commençant par ce code).
- Transfert global : le refus « stock insuffisant » arrête tout (le PHP écrivait quand même les mouvements).
- Pseudo-unité de l'entrée simple dans l'**emplacement saisi** (le PHP prenait l'emplacement par défaut du dépôt, souvent vide).
- Palettes « P » : compteur GS1 incrémenté dans la transaction (deux tablettes ne prennent pas le même n°).
- Transfert en détail : contrôle TRD refait à chaque scan (le terminal contrôlait la liste à la fin) et au moment d'écrire.

## 5. Fichiers

- Partage : `IAtelier` (EmplacementAsync, DepotsAsync, ArticlesOfAsync, StockerAsync, TransfererEmplacementAsync,
  TransfererDepotDetailAsync, TransfererDepotGlobalAsync, EntreeSimpleAsync) et leurs records ; `ControleUnites` porte
  l'emplacement et les dépôts ; types RAK et TRD ; adresses et fonctions 5, 6, 17, 18 livrées.
- Serveur : `Donnees/AtelierDb2.Mouvements.cs`, `Services/ReglesMouvements.cs`, `Services/ControlesUnites.cs` (RAK, TRD,
  statuts) ; `AtelierService` ; API `/api/atelier/stock/…`.
- Client : `EcranAtelier` (base des écrans : appels, erreurs, messages), `MessagesAtelier`, `SaisiePalettes`, `PageStockage`,
  `PageRangementKimmel`, `PageTransfertDepot`, `PageEntreeSimple`.
- Tests : `ReglesMouvementsTests` ; `ReglesAtelier` (adresses T3).

## 6. À vérifier en recette

- Libellés 5 / 6 (Stockage = StockageKimmel, Rangement Kimmel = transfert complet d'emplacement) sur un terminal.
- Compteur `AA00082` table `G1` présent (une ligne) dans la société ; étiquettes des palettes « P ».
- Dépôts `B100F.DTABLET` / `DTABTYP` / `DEMPDFT` renseignés ; emplacements `STO050` des dépôts Kimmel.
- Transfert d'une unité d'un pré-BL : refus.
