# Lot S3c-7 — moteur d'imposition « feuille » (05/11/2026)

Branche : `ventes/saisie-devis-s3c7` (depuis `main` après la fusion de S3c-6).

## Décisions de Julien
- Périmètre : **feuille d'abord** (SPMACH formats + SPIMPF complet + contrôles) ; continu (SPIMPC) et pouces en S3c-8.
- Recherche automatique du papier le plus adéquat (SPRCPA) : **oui, comme DEV100**.
- Recalcul des poses : **règle DEV100 telle quelle**.
- Mode d'imposition du type de produit (oCalcImpo, 4e car. de AA0002.TPOPT1, déjà lu dans `TypeProduit.MethodeImposition`) :
  **les 4 modes**.

## Analyse DEV100 (lignes de DEV100.rpgle sans CR)
SPCTR4 13895–14066 (SPMACH, contraintes de la machine), 14066–14420 (imposition), SPIMPF 16676–17161,
SPCTPO 17222, SPPOSE 17257, SPACT1 17476, SPRCPA 17552, SPHYPO 17726, SPCAFL 17946, SPHYN1/2 et SPHB12/21/11/22
17989–18070, SPMACH 18071. ~1 300 lignes RPG portées dans `Moteur/ImpositionDevis.cs`.

Points notables :
- *IN13 (produit plat : TTYPDT 4, 5, 6) ; produit non plat : format ouvert = format fini (élément, sinon en-tête).
- Format maxi de tirage = format de tirage saisi, sinon format papier, sinon format maxi d'impression de la machine
  (feuille) ; moins 2 bords de feuille (hauteur), prise de pince + fin de pression (largeur ; largeur « 2 » = 2 pinces
  pour la bascule IN12) ; fond perdu rajouté si TPELMT = 'O'.
- Hypothèse 1 : largeur ouverte dans la largeur de tirage ; hypothèse 2 : dans la hauteur. Bascule : 4 hypothèses
  (IN12 / IN8, nombre de poses arrondi au pair inférieur), contrôle au format maxi, sinon 13.
- SPRCPA : papier indiqué (code ou format) → meilleure hypothèse (SPHYPO = occupation de surface × poses, SPCAFL =
  refente) ; papier à rechercher (code 0, sans format) → boucle sur les papiers de la sorte / sous-sorte / BCK / F-B /
  grammage / coloris (FUTILD ≠ 'N') : le moins de perte ; aucun papier → hypothèses diminuées (largeur puis hauteur),
  enfin papier non codé (999999) au format de tirage. Provenance 'F' : papier non codé directement.
- Règle « dl » : poses en largeur / hauteur remises à 0 si E9POSE ≠ POSL × POSH, bascule changée, format ouvert / fini
  (élément ou en-tête) / tirage / papier ou fond perdu changé. Les poses calculées ne remplacent les poses de l'élément
  que si elles sont nulles, ou cohérentes (poses saisies = poses calculées, ou poses ≠ POSL × POSH enregistrés).
- Format de tirage non saisi : **format papier** (refendu par le nombre de feuilles en mode '1'), ramené au format calculé
  s'il dépasse le format maxi de la machine. Format de tirage saisi : gardé.
- FIMPO : imposition faite par le deviseur (poses ≤ maxi, papier, tirage) → on passe outre (refente seule).
- Modes '2' / '3' / '4' : pas de calcul, refente seule ; code papier cherché par la clé complète (format compris).

## Ce qui est fait
- `ImpositionDevis` : `Imposer(zones, zonesAvant, contexte)` (zones E9 modifiées en place, E4 = dernier contrôle réussi),
  `Zones(e)` / `Appliquer(z, e)` / `Contexte(e, papiers)` ; messages 9, 10, 12, 13, 28, 58, 59, 805, 562, 563, 1683,
  1689, 1719, 1738, 1739 (libellés rédigés par nous).
- Élément : DDTYBA, DDBOFL, DDPRPI, DDFIPR chargés et copiés ; contraintes techniques reprises de la machine si nulles
  ou si la machine change. Type de produit : TPELMT (`FondPerduDansBord`).
- Session : imposition refaite à chaque calcul pour un élément dont une zone d'imposition a changé (avant le SPMODR) ;
  un refus est affiché sous la machine et bloque l'enregistrement, jusqu'à la prochaine modification ; papier codé
  trouvé → fiche reprise (prix… comme SPRPAP). Papiers lus par sorte à l'ouverture et à chaque lecture de la fenêtre.
- Enregistrement : DDPOSL, DDPOSH, DDLOUH, DDTYBA, DDNBFT, DDLRFO, DDHAFO, DDBOFL, DDPRPI, DDFIPR si changés
  (toujours pour une copie) ; papier (code, format) par l'écriture papier existante. Annuler rétablit ces zones.
- Écran : format ouvert, bloc « Imposition » (poses L × H, sens, bascule, feuilles au format de tirage, bord / pince /
  fin de pression) ; papier non codé avec laize 0 = papier à rechercher par l'imposition.
- Tests : `ImpositionDevisS3c7Tests.cs` (8 cas calculés à la main : hypothèses, poses saisies, recherche du papier,
  bascule, refente + 1719, mode 2, contrôles 9 / 58, règle « dl »).

## Écarts / limites
- Continu (type de produit '2', SPIMPC) : aucune imposition ni contrôle (S3c-8).
- Pouces (E1CODH / MTPOUM) : non convertis ; enregistrement toujours bloqué pour un devis en pouces (S3c-8).
- SPFMOU (format ouvert calculé par le type de pli, AA0001) : non porté → erreur 10 « saisir le format ouvert ».
- Élément sans impression : pas de format maxi (pas de retour au format calculé).
- Comme DEV100 : un devis existant n'est pas réimposé à l'ouverture ; il l'est dès qu'une zone d'imposition change
  (couleurs comprises), ce qui peut faire apparaître des contrôles (1683, 1689…) sur des données anciennes.

## Essais à faire (Julien)
1. `dotnet build`, `dotnet test`.
2. Élément feuille : mettre les poses à 0 → poses, L × H, sens recalculés ; comparer à DEV100 (même papier, même machine).
3. Mettre le format de tirage à 0 → format papier repris (et contraintes de la machine).
4. Papier non codé avec laize 0 (fenêtre Papier) → papier codé le plus adéquat trouvé, fiche reprise (prix).
5. Couleurs basculées sur un élément à poses impaires → 1719 ; type de pli vide et format ouvert à 0 → 9.
6. Changer de machine → bord / pince / fin de pression de la nouvelle machine.
7. Enregistrer puis rouvrir : poses L × H, sens, bascule, feuilles, format ouvert relus.

## Plan du lot S3c-8 (continu, pouces)
SPIMPC 16357–16672 (continu, RTYPD '2'), SPCTR4 14127–14157 ; pouces : POUCE2 16305, `mmtopouce` / `poucetomm`
(appels 11932–11979, SPCTR4 14104–14125 et 14140–14156, SPMACH 18120–18135 et 18262–18278, MTPOUM) ; déblocage de
l'enregistrement des devis en pouces ; éventuellement SPFMOU 17184 (AA0001 : PINF1C, PINF2C, PINDC1/2, PINFDE).
