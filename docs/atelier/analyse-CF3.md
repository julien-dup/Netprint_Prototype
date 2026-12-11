# CFP, lot CF3 : Picking prépa (11/12/2026)

*Suite de l'[analyse CF0](analyse-cfp.md) et des lots [CF1](analyse-CF1.md), [CF2](analyse-CF2.md).* La reprise suit la
tablette (décision du 11/12). L'expédition de CFP est découpée en deux lots : **CF3** picking (bouton 10), **CF4** chargement
(bouton 11).

## 1. Ce que fait la tablette

| Écran WinDev | Rôle | Service |
|---|---|---|
| `FEN_PrepaPicking1` | N° de pré-BL (client affiché), puis n° de palette d'expédition « pré-BL-n° » (1 ou 2 chiffres après le tiret, début = n° du pré-BL) ; lignes du pré-BL de cette palette : article, désignation, réf. client, lot, commande, dépôt, quantité à picker, quantité pickée | `CFPpreBL`, `CFPpreBLPalettesExpe` (lignes non clôturées, `EXP516.DNPALM` = n° de palette) |
| `FEN_PrepaPicking2` | Ligne touchée : scan de l'unité (forme `P99999999`) | `CFPcontroleSSCC` type `PREPI` : unité existante, non épuisée, statut 1 ou 2 ; ligne en palette incomplète (`DPALINCOM = O`) de l'article, indice, dépôt et lot de l'unité |
| `FEN_PrepaPicking3` | Fiche de l'unité, quantité prévue et pickée, saisie de la quantité (renseignée, ≤ prévue, ≤ quantité de l'unité, ≤ reste à picker) ; « Lots attribués » ; retour aux lignes, rechargées | `CFPpreBLPalettePicking` |

Quantités de la ligne (`CFPpreBLPalettesExpe`) : à picker = quantité de la ligne (`DNQTPL`) modulo la palette (colisage ×
palettisation de la ligne, `DEEMBPE × DENPALE`, à défaut de l'article, `DEMBP1 × ANPAL`) ; pickée = quantité des unités de la
ligne (EXP517, tous statuts) modulo la même palette.

## 2. Écritures du picking (`CFPpreBLPalettePicking`)

Dans une transaction, unité et ligne relues et recontrôlées :

1. Nouvelle palette « P » (compteur AA00082 `G1`, comme les autres palettes de la tablette) : quantité saisie, article, indice
   et OF de l'unité, **statut 3**, emplacement du pré-BL (`EMPLPREBL`), `SSCC_ORIGINE` = unité, **`TYPE_PALETTE = PICK`**,
   **`NUMERO_COLISAGE` = n° de palette d'expédition** (c'est ce qui permettra de charger la palette d'expédition au lot CF4).
2. A900F (code `MVTPREPA`) si l'unité n'est pas dans l'emplacement du pré-BL.
3. Quantité retirée de l'unité d'origine.
4. **Ligne EXP517 ajoutée** à la ligne du pré-BL (`DPPICK = N`, `DPOBS = Picking sur <unité>`) ; à la différence de PPG, où
   le picking remplace une ligne EXP517 prévue en picking.
5. Pré-BL « en cours » (`EXP509.HENBL = E`).
6. Recalcul du stock (STOREVNAV). **Pas d'étiquette** : son édition est en commentaire dans le PHP de CFP.

## 3. Reprise

| Point | Réalisation |
|---|---|
| Menu | Fonction 10 de CFP → `/atelier/produits-finis/cfp/picking` ; 11 reste en « bientôt » (CF4) |
| Écran | `Ecrans/Cfp/PagePickingCfp.razor` : pré-BL → palette expé → lignes → unité → quantité ; « Autre palette », « Autre pré-BL » |
| API (version CFP seulement) | `GET …/cfp/palette-expedition?prebl=&code=`, `POST …/cfp/picking/controle`, `POST …/cfp/picking` |
| Service | `IExpeditionCfp` (nouveau nom de `IPrepaCfp`, il porte toute l'expédition de CFP) ; droit prépa (`AUTO_SORTIE_PREPA`) |
| Règles | `Versions/Cfp/ReglesPickingCfp` : n° de palette expé, saisie de l'unité, unité en stock, ligne correspondante, quantités hors palettes complètes, quantité saisie |

Écarts voulus :

- **Contrôles refaits par le serveur au moment du picking** (le PHP ne contrôlait que dans `CFPcontroleSSCC`, la quantité
  seulement sur la tablette) ; la ligne doit aussi être non clôturée et sur la palette d'expédition choisie.
- **Ligne relue avec son élément** (`EXP510.HNUM = EXP516.DNUM`) ; le PHP ne liait pas l'élément dans le contrôle `PREPI`.
- **Sans palette** (colisage ou palettisation à 0) : toute la quantité est à picker (le PHP divisait par zéro).
- **Messages de quantité** : « dépasse la quantité prévue / de l'unité / le reste à picker » au lieu de « est différente ».

## 4. Questions pour Julien

1. **Étiquette de la palette de picking** : le PHP de CFP ne l'imprime pas (ligne en commentaire), je suis la tablette. Faut-il
   l'imprimer comme PPG ?
2. **Clôture des lignes** (`EXP516.DCLOTU = O`) : aucun écran de la tablette ne la fait (`FEN_Prepa2` n'est pas ouverte), mais
   le chargement (CF4) ne montre que les palettes des lignes clôturées. Où se fait-elle aujourd'hui ? (NetPrint au bureau,
   préparation des expéditions ?)

## 5. Tests

- `ReglesPickingCfpTests` : n° de palette expé (bonnes et mauvaises formes, début différent du pré-BL), saisie de l'unité,
  unité épuisée ou hors stock, ligne qui ne correspond pas (article, dépôt, lot, palette incomplète, clôture, autre palette),
  quantités hors palettes complètes, quantité saisie.
- `ParticularitesProduitsFinisTests` : fonctions 9 et 10 de CFP sur leurs écrans, 11 en « bientôt ».

À l'essai (société 20) : un pré-BL avec une ligne en palette incomplète ; picking partiel puis complément ; unité d'un autre
lot (refus) ; quantité supérieure au reste (refus) ; vérifier la palette « P » créée (statut 3, `PICK`, n° de palette
d'expédition), l'A900F, la ligne EXP517 et la quantité de l'unité d'origine.
