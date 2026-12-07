# Atelier « Produits finis » — lot T6 : expédition

Fonctions 9 « Prépa » et 10 « Picking prépa » (droit `AUTO_SORTIE_PREPA`), 11 « Chargement expédition » (`AUTO_EXPE`). Sources :
écrans PreBL1 à 3, PrepaPicking1 à 3, ChargementExpedition1, 1B, 2 et 3 (et la fenêtre interne FI_Unites) de ProduitsFinisPPG ;
PHP rest_netprint (ArticlesControllerGRAPPG) : `PPGpreBL`, `preBLPointePalette`, `preBLDepointePalette`,
`PPGpreBLPalettePicking`, `preBLExpediePalette`, `editeFicheExpedition`, `PPGcontroleSSCC` (types PREPI, EXP).

Pré-BL : en-tête **EXP509** (`HENBL` : « E » en cours de préparation, « O » livré ; `HNPALT`, date de départ, client), éléments
**EXP510**, palettes prévues **EXP517** (`DPSSCC`, `DPQTEP` quantité prise, `DPPICK` = O à prélever en picking, `DPOBS`).
Transferts d'emplacement **A900F** au code `ATELIER / MVTPREPA` (« TP », script `db/db2/20261207-1800_SAASPARDEF_atelier_expedition.sql`).
Emplacements : `EMPLPREBL` (palettes pointées) et `EMPLPREPA` (palettes chargées), paramètres de la société, exigés.
Une transaction par opération ; STOREVNAV et étiquettes après la validation.

## 1. Parcours de la tablette

| Fonction | Adresse | Parcours |
|---|---|---|
| 9 Prépa | `/atelier/produits-finis/prebl` | N° de pré-BL → palettes prévues (pointées / total, départ, client ; statut OK / Chargé, picking) → ligne non pointée et pas en picking : **scan de contrôle** (le n° doit être celui de la ligne, ou de sa palette groupée) → **pointage** ; ligne pointée → **dépointage** ; **fiche d'expédition** |
| 10 Picking prépa | `/atelier/produits-finis/picking` | N° de pré-BL → palettes en picking → scan de l'unité (ou ligne touchée) → quantité prévue et **quantité saisie, égales** → palette « P » pointée |
| 11 Chargement | `/atelier/produits-finis/chargement` | N° de pré-BL → palettes pas encore chargées, fiche d'expédition → Charger : scan des palettes (pointées, prévues, pas à picker ; doublons refusés) → Valider → retour au pré-BL |

## 2. Écritures

- **Pointage** : la palette, ou les unités **prévues au pré-BL** d'une palette groupée « G » ; statut 1 à 4 ; A900F `TP` vers
  `EMPLPREBL` si l'emplacement change ; **PROD_ENTITE** : `EMPLPREBL`, **statut 3** ; **EXP509.HENBL = E**.
- **Dépointage** : palette de picking (`SSCC_ORIGINE`) : statut 6, quantité 0 ; quantité rendue à l'unité d'origine (statut 2) ;
  A900F vers l'emplacement de l'origine ; **EXP517** rendu à l'origine (`DPPICK = O`, `DPOBS` vidé). Palette entière : statut
  2 (l'emplacement reste celui du pré-BL, comme le PHP). **HENBL** remis à blanc s'il ne reste aucune palette pointée.
- **Picking** : ligne EXP517 (élément, ligne) prévue en picking pour cette unité ; **quantité = quantité prévue** ; unité en stock
  (statut 1 à 3, quantité suffisante) ; **palette « P »** (compteur G1, statut 3, `EMPLPREBL`, `SSCC_ORIGINE`) ; A900F ; quantité
  retirée de l'unité ; **EXP517** : `DPSSCC` = la palette, `DPPICK = N`, `DPOBS` = « Picking sur … » ; HENBL = E. Étiquettes de la
  palette et de l'unité d'origine (sa quantité a changé), comme le PHP.
- **Chargement** (contrôle EXP, refait par le serveur) : unité **pointée** (statut 3), dans `EMPLPREBL`, prévue au pré-BL, **pas
  à picker** ; A900F vers `EMPLPREPA` si l'emplacement change ; **PROD_ENTITE** : `EMPLPREPA`, **statut 4**.
- **Fiche d'expédition** : DOS156NAV (société, pré-BL, dépôt de la 1re palette, profil d'impression `PROFILIMPR` ou login).

## 3. Écarts au PHP (anomalies non reproduites)

- Pointage : une palette scannée doit être **prévue au pré-BL** (le PHP pointait n'importe quelle unité scannée hors palette
  groupée).
- Chargement : A900F quand l'emplacement diffère de l'emplacement de **prépa** (le PHP comparait à celui du pré-BL).
- Dépointage : « pré-BL en cours » remis à blanc quand plus aucune palette n'est pointée (la condition du PHP était fausse).
- Picking : quantité égale à la quantité prévue **contrôlée par le serveur** (seul le terminal la contrôlait).
- Transactions, unités verrouillées, requêtes paramétrées, droits contrôlés par le serveur.

## 4. Fichiers

- Partage : `PreBlAsync`, `PointerPreBlAsync`, `DepointerPreBlAsync`, `PickingPreBlAsync`, `ChargerPreBlAsync`,
  `EditerFicheExpeditionAsync` ; `PreBl`, `PalettePreBl`, `PointagePreBl`, `PickingPreBl`, `ChargementPreBl`, `FicheExpedition` ;
  adresses et fonctions 9, 10, 11.
- Serveur : `Donnees/AtelierDb2.Expedition.cs`, `Services/ReglesExpedition.cs` ; A900F au code du paramètre ; palettes créées
  au statut voulu ; API `/api/atelier/prebl/…`.
- Client : `PagePrepa`, `PagePickingPrepa`, `PageChargement`, `ListePreBl`, `SaisiePreBl`.
- Tests : `ReglesExpeditionTests`.

## 5. À vérifier en recette

- `EMPLPREBL` / `EMPLPREPA` de la société (PPG : DESTOCK / PREPA).
- Un pré-BL saisi par la logistique (EXP517) : pointage, picking, dépointage d'une palette de picking, chargement.
- Fiche d'expédition (DOS156NAV) sur l'imprimante du profil.
