# Lot S3c-4 — écarts S3c-1 : couleurs, cadence, formats machine, sans impression (05/11/2026)

Branche : `ventes/saisie-devis-s3c` (git laissé de côté à la demande de Julien ; PR S3b-1c → S3c-3 à ouvrir).

## Décisions de Julien
- Périmètre : reconstitution au changement de couleurs (IMPIMP = 'C'), recalcul de cadence (IMPIMP = 'R'),
  contrôle des formats machine (SPMACH), élément sans impression (***).
- Cadence : **CALCAD porté** (remplace la formule Devis2017).
- Cadence saisie à la main sur une ligne de roulage : **écrasée** au recalcul (comme DEV100).
- Formats machine : **bloquant** (comme DEV100).

## Ce qui est fait
- `Moteur/ImpressionDevis.cs` (nouveau) :
  - **CALCAD** : cadence du détail C50021 (sinon SOCAST), abattement MTPC selon grammage (MTGR) et tours (MTQT) ;
    tours sans gâche si SOGACH = 'O', sinon avec gâche ; boucles DO portées telles quelles (indice 7 sans sortie,
    poste plafonné à 25) ; hors tableau : pas d'abattement.
  - **Réductions SPDFAB** : P (perte en tours), R (% en cumul : 100 − x), S (% limite), L (limite en tours) ; la plus
    petite des 3, au moins 1.
  - **SPMACH** : feuille : formats mini / maxi non renseignés (420), tirage hors maxi ou sous mini (421), tirage nul →
    format maxi d'impression, papier sans tirage → format maxi ; roto fixe : largeur (421), hauteur ≠ développement
    MTDVLT (41) ; roto variable : largeur (421) ; verso sur machine un passage sans retiration (44, MTPASS / MTROVO).
- `MoteurDevis.RecalculerCadence` : formule CALCAD + réductions, tableau CAD de la section gardé ; rien si sans impression.
- `PapierMachineDevis` : machine « *** » (sans impression : rubriques liées → détail non lié, sinon refus ; lignes
  d'impression retirées, gâche d'impression retirée) ; formats contrôlés au changement de machine ;
  `ControlerCouleurs` (9010, formats / 44) et `ReconstituerCouleurs` (lignes d'impression recréées depuis C50021,
  cadence recalculée, gâche d'impression ancienne — calculée avec les anciennes couleurs — remplacée par la nouvelle).
- Session (`SaisieDevisService`) : à chaque calcul, **SPMODR** compare couleurs et données de cadence au dernier
  calcul : couleurs (recto, verso, basculées, plaques, couleurs différentes) → reconstitution ; grammage, épaisseur,
  sorte, poses, pages, quantités (élément et devis), éléments identiques, gâche (élément et devis), formats fini /
  tirage → recalcul de cadence. Couleurs refusées : message sur l'élément, lignes gardées, enregistrement bloqué
  jusqu'à correction. `ErreursElements` (9010 / 44 / formats) dans `RaisonNonEnregistrable`. Hypothèses automatiques :
  pas de recalcul de cadence (cRecCad non porté). Annuler : états remis à l'origine.
- Écriture : impression reconstituée → lignes de l'élément réécrites (mécanisme S3c-1) ; sans impression → DDSECT = '***'.
- Référentiel : MTPASS, MTDVLT (AA000J) ; SOGACH → `OperationMachine.CadenceSurToursNets`.
- Écran : liste des machines avec « *** · sans impression » ; message d'erreur sous la machine ; ⚠ sur l'onglet Éléments.
- Tests : `ImpressionDevisS3c4Tests.cs` (CALCAD, réductions, formats feuille / roto, 44, couleurs).

## Écarts / limites
- Rubriques liées : au changement de couleurs, leur détail est gardé (DEV100 recrée celles qui ont une gâche, RUM 'U').
- Gâche fixe au recalcul 'R' non retouchée (DEV100 : E4NTRG × éléments identiques / ancien nombre si frais fixes non multipliés).
- Format de tirage non recalculé (format maxi / développement seulement pour le contrôle) ; pouces non convertis.
- Nombre de passages (CALPAS) non recalculé quand LINBR = 0 (nombre = passages du moteur, comme avant).
- Contrôle des formats appliqué à tous les éléments du devis, même non modifiés (comme le passage écran 4 de DEV100).
- Hypothèses automatiques : cadence non recalculée.

## Essais à faire (Julien)
1. `dotnet build`, `dotnet test`.
2. Changer les couleurs recto d'un élément → onglet Fabrication : lignes d'impression de la rubrique C50002 des
   nouvelles couleurs, cadence recalculée, gâche fixe ; enregistrer ; rouvrir (DEV100 et saisie).
3. Couleurs sans rubrique d'impression (9010) → message sous la machine, ⚠ Éléments, bouton Enregistrer bloqué ;
   revenir aux couleurs d'avant → message disparu.
4. Changer le grammage (papier) ou la quantité → cadence des lignes RO / RM / RP recalculée (comparer à DEV100
   après la même modification) ; une cadence saisie à la main est remplacée.
5. Choisir une machine dont les formats ne conviennent pas (421 / 41 / 44) → refus.
6. « *** · sans impression » → lignes d'impression retirées ; enregistrer → DDSECT = '***' ; puis remettre une machine.
7. Annuler après chacun de ces cas → retour exact à l'origine.
