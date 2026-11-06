# Compte rendu — lot S3c-9 : format ouvert calculé par le type de pli (SPFMOU)

Branche `ventes/saisie-devis-s3c9` (06/11/2026).

## RPG porté
- **SPFMOU** (DEV100 17184–17218) : orientation `F` / `I` (italienne si hauteur finie < largeur), lecture d'AA0001
  (société + type de pli + pages + orientation), largeur × PINF1C, hauteur × PINF2C, double coupe (si taille de fond
  perdu ≠ 0, même sans fond perdu : W4TFON = 2 × taille ; + PINDC1 / PINDC2 × W4TFON), dépassant / grecquage
  (D / G et taille ≠ 0 : largeur + PINFDE × taille).
- Appels : SPCTR4 14316 (recalcul de contrôle quand tout est saisi), SPIMPF 16687 (imposition feuille), CALNTR 11955
  (poids format ouvert). Format ouvert nul après SPFMOU → **erreur 10** (l'erreur 11 de SPFMOU est écrasée par la 10).
- Le format ouvert calculé n'est **pas reporté** dans l'élément (E9LRFO / E9HAFO restent à 0, comme DEV100).
- Zones : Z40 n'est pas défini dans DEV100 ; pris en 5,1 comme dans AA0001R et ARC100 (même routine). Les calculs sont
  exacts aux tailles usuelles (tailles de fond perdu / dépassant à 1 décimale).

## Fichiers
- Nouveau `Moteur/FormatOuvertPli.cs` : `PliImposition` (ligne AA0001), `FormatOuvertCalcule`, `FormatOuvertPli.Calculer`,
  `Orientation`.
- `ReferentielDevis` : `Plis`, `GetPli(pli, pages, orientation)`, `TypesPli` (liste de choix) ; `ReferentielDevisDb2.ChargerPlis`.
- `ImpositionDevis` : `ZonesImposition.Pages / Depassant / TailleDepassant`, `ContexteImposition.Plis`, `Spfmou()` aux deux
  anciens « return 10 », message 10 réécrit.
- `CalculDev100.Calntr(e, plis)` ; `CalculDevis`, `RecalculABlanc`, `MoteurDevis.RecalculerCadence` passent `referentiel.GetPli`.
  L'anomalie « SPFMOU non porté » devient « format ouvert non saisi et non calculé par le type de pli … ».
- `ElementDevis.TailleDepassant` (DDTDG) lu au chargement ; copie d'élément : `TailleDepassant` et `TailleFondPerdu` recopiés.
- Écran de l'élément : fieldset **« Pli, fonds perdus »** (type de pli en liste AA0001, fond perdu O/N, taille, dépassant /
  grecquage aucun / D / G, taille) ; sous le format ouvert, aide « Format ouvert calculé par le pli : L × H mm » (ou motif
  du refus) quand il n'est pas saisi en plat.
- Enregistrement : `EcritureImposition` + DDPLI, DDFOND, DDTFON, DDDOUG, DDTDG (écrites si changées) ; ces colonnes sont
  ajoutées à l'empreinte de contrôle optimiste.
- Tests `ImpositionDevisS3c9Tests.cs` (SPFMOU simple, italienne, double coupe, dépassant, pli absent, imposition feuille
  avec format ouvert du pli, refus 10, CALNTR).

## Écarts / points à arbitrer
- **Devis en pouces, CALNTR** : DEV100 calcule le format ouvert avec la hauteur finie en mm, puis repasse la hauteur
  ouverte par `poucetomm` (MOVEL dans HAU) pour la surface : double conversion, reproduite telle quelle.
- Contrôles 799 (pages nulles), 1727 (fond perdu ni O ni N), 1726 (dépassant ni blanc, ni D, ni G) non portés : les
  listes de choix de l'écran empêchent les valeurs invalides ; 799 aurait bloqué des éléments existants sans pages.
