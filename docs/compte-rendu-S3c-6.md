# Lot S3c-6 — gâche fixe alignée sur DEV100 (couleurs, rubriques, hypothèse, CDET10) (05/11/2026)

Branche : `ventes/saisie-devis-s3c6` (créée depuis `main` après la fusion S3c-5).

## Décisions de Julien
- Reproduire DEV100 tel quel pour la gâche fixe (y compris ses comportements discutables, listés ci-dessous).
- Mode hypothèse : gâche intacte (sauf CDET10) ; CDET10 à chaque calcul.
- Format de tirage recalculé (moteur d'imposition) et formats en pouces : **reportés au lot S3c-7** (voir le plan).

## Analyse DEV100 (SPMODR 7942, SPDFAB 8072)
- IMPIMP = 'R' si une donnée de cadence change (grammage, poses, pages, gâche, frais fixes, éléments identiques,
  quantités, épaisseur, formats…) ; **'C' si les couleurs ou la machine changent (l'emporte sur 'R')**.
- SPDFAB : 'C' ou 'R' → E4NTRG = 0 (sauf *IN26 = option HY). Rubriques : 'R' → gâche ajoutée ; 'U' → passage
  « suppression » (gâche × −1) puis « ajout » (× +1) ; 'A' → ajoutée ; 'S' → retirée **seulement si IMPIMP n'est pas à
  blanc** (indicateur 40). Gâche de l'impression (MULGACFIX) ajoutée si 'C' ou 'R'. Puis CDET10 (× IDEM / ancien IDEM si
  frais fixes non multipliés), même en HY.
- Couleurs changées, même machine : rubriques liées (et non liées à gâche) en 'U' → bilan nul après la remise à 0 →
  **gâche = impression seule**. Machine changée : rubriques en 'R' → rubriques + impression.
- Ajout / retrait (SPTRUB 'A' / 'S') : rubrique liée (RMA 'O') touchée → *IN33 → liées gardées en 'R', IMPIMP 'R' →
  0 − retirées + ajoutées + liées gardées + impression (**non liées gardées perdues**) ; sinon IMPIMP à blanc → + ajoutées,
  **rien retiré** pour les retirées.

## Ce qui est fait
- `PapierMachineDevis.ReconstituerGacheFixe(e, perte, identiquesAvant, rubriques = true, hypothese = false)` :
  `rubriques: false` = changement de couleurs (impression seule) ; `hypothese` = gâche gardée, CDET10 seul ;
  `ElementsIdentiquesGache` (CDET10) mis à part ; additions tronquées une à une comme E4NTRG.
- `ReconstituerCouleurs` / `ChangerMachine` : paramètre `hypothese`.
- `RubriquesDevis.Appliquer(…, hypothese)` + `GacheApresChoix` (règles ci-dessus) ; rubrique liée touchée → cadence
  recalculée.
- Session : `Hypothese` (= mode Hypothese : nouvelle hypothèse et hypothèses automatiques) passé partout ;
  élément sans impression : gâche des rubriques reconstituée au changement de données de cadence, remise à 0 au
  changement de couleurs, CDET10 (avant : rien).
- Tests : `ImpressionDevisS3c6Tests.cs`.

## Écarts / limites (voulus, comme DEV100)
- Changement de couleurs : la gâche des rubriques disparaît (anomalie probable de DEV100, reproduite).
- Retrait d'une rubrique non liée : sa gâche reste ; ajout / retrait d'une liée : la gâche des non liées gardées disparaît.
- Une gâche saisie à la main est remplacée à chaque reconstitution (sauf en hypothèse).
- Modification des réponses d'une rubrique existante : non proposée par l'écran (DEV100 : 'U', + nouvelle sans − ancienne
  si IMPIMP à blanc).
- Hypothèses automatiques : toujours sans recalcul de cadence (cRecCad non porté).

## Essais à faire (Julien)
1. `dotnet build`, `dotnet test`.
2. Élément avec une rubrique liée à gâche fixe : changer les couleurs (même machine) → gâche fixe = gâche de
   l'impression seule ; comparer à DEV100.
3. Ajouter une rubrique non liée à gâche → gâche + sa gâche ; la retirer → gâche inchangée.
4. Retirer (ou ajouter) une rubrique liée → gâche = liées gardées (+ ajoutée) + impression − retirée.
5. Nouvelle hypothèse (Devis → Hypothèse) : changer la quantité → gâche fixe inchangée ; passer de 2 à 3 éléments
   identiques (frais fixes non multipliés) → gâche × 3 / 2.

## Plan du lot S3c-7 (imposition, format de tirage, pouces)
Index DEV100 (sans CR) : SPCTR4 13570 — format de tirage / SPMACH 13895–13980, préparation 14066–14100, conversions
pouces 14104–14125, continu SPIMPC 14127–14157, feuille SPIMPF + hypothèses de refente 14158–14306, format ouvert
SPFMOU 14307–14322, fonds perdus 14323, refente SPCAFL 14330, contrôles 805 / 562 / 563 / 1689 / 1683 14348–14390,
pose et bascule 14391+ · SPMACH 18071 (format maxi par défaut, MTPOUM, 420 / 421 / 41 / 44) · POUCE2 16305 ·
SPIMPC 16357–16672 · SPIMPF 16676–17161 · SPFMOU 17184–17218 · SPHYPO 17726–17942 · SPCAFL 17946 ·
`mmtopouce` / `poucetomm` (procédures, appels 11932–11979).
Proposition : (a) SPMACH complet (format par défaut écrit dans l'élément, pouces) ; (b) SPIMPF (feuille) + SPHYPO +
SPCAFL ; (c) SPIMPC (continu) ; (d) contrôles ; (e) pouces (E1CODH ↔ MTPOUM) et déblocage de l'enregistrement.
Questions à poser : recalcul des poses imposé ou seulement si 0 / format changé (règle DEV100 « dl ») ; périmètre
continu dans S3c-7 ou après.
