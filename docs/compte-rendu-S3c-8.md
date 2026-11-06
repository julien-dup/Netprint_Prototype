# Lot S3c-8 — imposition continu et devis en pouces (06/11/2026)

Branche `ventes/saisie-devis-s3c8`. Suite de `docs/compte-rendu-S3c-7.md`.

## Décisions de Julien
- Périmètre : continu (SPIMPC) + pouces ; SPFMOU (format ouvert par le type de pli) reporté.
- Pouces présentés comme DEV100 : hauteurs saisies et stockées en pouces et sixièmes sans virgule (114 = 11 pouces 4/6),
  base inchangée ; libellés d'écran explicites.
- Pas de contrôle des sixièmes (11,7 accepté, comme DEV100).
- Pas d'exemple en base : tests calculés à la main.

## Analyse DEV100 (lignes de DEV100.rpgle sans CR)
- SPCTR4 14104–14157 : hauteurs W4HAFT, W4HAFO, W4HAFF, WTMH converties en mm (POUCE2, 16305) si E1CODH = 'P' ;
  type de produit '2' → SPIMPC puis E9POSE, E9LRFO, E9LRFT, E9LRFP, E9NBFT (1 si 0), E9HAFT (mm arrondi au-dessus, ou
  remis en pouces par mmtopouce) ; feuille : 14341, E9HAFT et W4HAFO remis en pouces après SPIMPF.
- SPIMPC 16357–16672 : roto fixe (MTTYPE 2 : développement MTDVLT), roto variable sans développement automatique
  (MTDVAM / MTDVAX : multiple de la hauteur ouverte ≥ mini, 40 si > maxi), roto variable à développements automatiques
  (MTDVA1-8 : premier développement multiple de la hauteur ouverte à 1 % près, 43 sinon ; groupes maxi MTGRX1-8) ;
  64 si couleurs recto + verso > groupes en un seul passage ; 39 si largeur de tirage nulle ; recherche de la laize
  (B7000L8 : laize indiquée, ou première laize ≥ largeur de tirage ; provenance F = non codé).
- SPMACH 18092–18280 : TMH converti dans l'unité de la machine (MTPOUM) pour les contrôles puis remis dans celle du
  devis (*IN46 : hauteur saisie rétablie telle quelle) ; SVTMH converti (14285) si devis en mm et machine en pouces.
- poucetomm / mmtopouce : DEVIMPO.rpgle 235–270 (poucetomm arrondi à l'unité ; POUCE2 au dixième ; mmtopouce
  tronqué au sixième sauf fraction > 0,9).
- CALNTR 11917–11999 et SPPROP 12592 (mètre linéaire de l'en-tête) : hauteurs converties par poucetomm pour les
  surfaces, poids et métrages.

## Ce qui est fait
- `Moteur/PoucesDevis.cs` : Hau / Stocke (notation stockée 114 ↔ 11,4), Pouce2, PouceVersMm, MmVersPouce, Convertir.
- `ImpositionDevis` : imposition continu (Spimpc, ResultatContinu, contrôles 39, 40, 43, 64), contrôles communs
  extraits (`Controles()`), conversions pouces (SPCTR4, SPMACH, SVTMH), `ContexteImposition.Pouces`.
- Machine : `CodeHauteur` (MTPOUM), `DeveloppementMini` / `DeveloppementMaxi` (MTDVAM / MTDVAX lus dans AA000J).
- `CalculDev100` : surfaces / poids / métrages en mm pour un devis en pouces ; `ImpressionDevis.ControlerFormats` :
  hauteur de tirage convertie dans l'unité de la machine.
- Enregistrement des devis en pouces débloqué ; écran : « Pouces et sixièmes (114 = 11 pouces 4/6) », légende des
  formats de l'élément.
- Tests : `ImpositionDevisS3c8Tests.cs` (conversions, roto fixe + laize, 64, roto variable mini / maxi et 40,
  développements automatiques et 43, continu en pouces avec machine en pouces / en mm).

## Écarts / limites
- Divisions par 0 (format ouvert nul) : résultat 0 au lieu de l'arrêt de DEV100.
- Roto variable à développements automatiques, poses et hauteur de tirage saisies : DEV100 réutilise le WHYP1H du
  calcul précédent ; ici 0 (largeur de tirage nulle → 39).
- Fidèle à DEV100 : en feuille, la hauteur ouverte des contrôles reçoit la valeur en pouces par un MOVE (chiffres de
  gauche conservés), ce qui peut faire apparaître 1683 en mode 1 / 2 sur un devis feuille en pouces ; le papier
  (hauteur en mm) n'est pas converti ; un élément sans papier continu reçoit le code non codé 999999.
- Code hauteur blanc traité comme millimètres (DEV100 reprend VDCODH à l'ouverture).
- Changer le code hauteur de l'en-tête ne relance pas l'imposition des éléments (zones de l'élément inchangées).
- SPFMOU toujours non porté (erreur 10).

## Essais à faire (Julien)
1. `dotnet build`, `dotnet test`.
2. Devis continu (type de produit 2), élément sur roto fixe, poses et tirage à 0 → poses, tirage, laize ; comparer à DEV100.
3. Roto variable (développements mini / maxi, puis développements automatiques) ; couleurs > groupes sans passage → 64.
4. Devis en pouces : hauteurs saisies 114… ; recalcul (poids papier) et enregistrement possibles ; rouvrir.
5. Machine en pouces avec devis en mm (et l'inverse) : contrôles de format de la machine (421, 41).

## Suite proposée
SPFMOU (format ouvert par le type de pli, AA0001), puis S5 (création d'un devis, élément vierge).
