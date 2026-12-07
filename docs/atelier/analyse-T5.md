# Atelier « Produits finis » — lot T5 : palettes

Fonctions 7 « Fusion palettes » et 8 « Reconditionnement/Groupage » (droit `AUTO_GROUPEREF`). Sources : écrans
RegroupementPalettes1 et 2, GroupagePalette1 à 9 (et la fenêtre interne FI_GroupPal) de ProduitsFinisPPG ; PHP rest_netprint
(ArticlesControllerGRAPPG) : `PPGcontroleSSCC` (types REG, APG, APGP, REP), `GRARegroupementPalette`, `GRACreerPaletteGroupee`,
`GRAAjoutePalette`, `GRARetirePalette`, `GRAAjoutePalettePicking`, `GRAReconditionnePalette`, `attributionGS1` / `attributionGG`.

Ces opérations ne touchent que **PROD_ENTITE** : le stock (dépôt, emplacement, lot) ne change pas, d'où **ni mouvement A700F /
A900F ni STOREVNAV**, comme le PHP. Une transaction par opération, unités relues et verrouillées ; palettes créées numérotées
aux compteurs `AA00082` (table `G1` : palettes « P », `GG` : palettes groupées « G »), étiquette de chaque palette créée
imprimée après la validation (DOS158NAV, profil `PROFILIMPR` ou login).

## 1. Fusion palettes (`/atelier/produits-finis/fusion`)

Scan des unités (liste, lignes retirables) → Suivant : contrôle **REG** (fabriquée, pas groupée, palette unitaire, statut 1 / 2
/ 3) → unités et quantité totale → Valider : unités en **statut 6, quantité 0** ; **palette « P »** de la quantité totale (même
article, indice, OF, au dépôt et à l'emplacement de la 1re unité scannée).

Écarts au PHP : quantité totale **relue en base** (le terminal l'envoyait) ; unités d'un **même article, indice, OF et dépôt**
exigées (le PHP prenait l'article de la dernière lue) ; deux unités au moins ; statut 6 limité à la société (le PHP l'oubliait).

## 2. Reconditionnement / Groupage (`/atelier/produits-finis/groupage`)

Menu de l'écran (comme FEN_GroupagePalette1) :

- **Créer une palette groupée** : palette « G » vide (statut 2, sans dépôt ni emplacement, comme le PHP), étiquette imprimée,
  ouverte aussitôt.
- **Palette groupée** : scan de la palette « G » → ses unités (une unité peut être **retirée** : `PALETTE_GROUP` vidé) ;
  - **Ajouter une unité** : contrôle **APG** (palette unitaire en stock, pas déjà groupée) → `PALETTE_GROUP` = la palette ;
  - **Picking** : contrôle **APGP** → quantité saisie en **caisses × quantité par caisse** (≤ stock de l'unité) → nouvelle
    palette « P » de cette quantité **sur la palette groupée** (`SSCC_ORIGINE` = l'unité), quantité retirée de l'unité.
- **Reconditionnement** : contrôle **REP** → quantité en caisses × quantité → nouvelle palette « P » en **conditionnement
  final** (`CDT_FINAL = O`, `SSCC_ORIGINE`), quantité retirée de l'unité.

Écarts au PHP : palette groupée contrôlée (elle doit exister et commencer par « G ») ; quantité prélevée contrôlée par le serveur
(≤ stock) ; retrait seulement si l'unité est bien sur cette palette.

## 3. Fichiers

- Partage : `FusionnerPalettesAsync`, `CreerPaletteGroupeeAsync`, `GrouperAsync`, `DegrouperAsync`, `PreleverAsync` ;
  `FusionPalettes`, `Groupage`, `Prelevement` ; types REG, APG, APGP, REP ; adresses et fonctions 7 / 8.
- Serveur : `Donnees/AtelierDb2.Palettes.cs` ; compteurs `NumerosAsync` (G1, GG) ; `ControlesUnites` ;
  `ReglesMouvements.RefusFusion`, `RefusPrelevement`, `SsccGroupage` ; API `/api/atelier/palettes/…`. La fiche d'une unité
  accepte aussi les droits d'envoi et de groupage (elle sert à ces écrans).
- Client : `PageFusionPalettes`, `PageGroupage` ; `SaisiePalettes` (caisses, sans ressaisie du nombre).
- Tests : `ReglesPalettesTests`.

## 4. À vérifier en recette

- Compteur `AA00082` table `GG` présent dans la société.
- Étiquettes des palettes « P » et « G » créées.
- Une palette groupée créée vide n'a ni dépôt ni emplacement (comme le PHP) : à confirmer que cela convient.
