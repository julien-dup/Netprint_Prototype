# Lot S3c-1 — papier et machine d'impression d'un élément (05/11/2026)

Branche : à créer depuis `ventes/saisie-devis-s3b` (non fusionnée) : `ventes/saisie-devis-s3c`.

## Décisions de Julien
- Découpage de S3c : **S3c-1 papier + machine**, puis S3c-2 rubriques / étapes, S3c-3 ajout / suppression d'éléments, F18, F19.
- Choix du papier par une **fenêtre en cascade** (sorte → sous-sorte → liste du fichier papier filtrée par grammage).
- Changement de papier : **prix repris du tarif** (fiche papier), modifiable ensuite.
- Changement de machine : **reconstitution complète** (lignes d'impression, rubriques liées, cadence).

## Ce qui est fait
- **Papier** (onglet Éléments, cadre « Papier ») : bouton « Choisir… » → `FenetrePapier.razor`.
  - Fichier papier **B7000F** (`ChargementDevisDb2.LirePapiers`, garde-fou 10 001 lignes), fournisseur 1.
  - Papier codé : sorte, sous-sorte, BCK, F/B, grammage, coloris, laize × hauteur (DDLRFP / DDHAFP), épaisseur repris
    de la fiche (SPCTR4) ; prix : SPRPAP (fournisseur, unité, date et prix d'achat 1, conditionnement alpha et
    numérique, commentaire, stocké FSSTOK) ; provenance C : prix à zéro.
  - Papier non codé (999999) : contrôles 990, 1424, 36 ; F/B déduit de la hauteur ; BCK du coloris.
  - Sans papier : sorte « * », prix à zéro.
  - Prix d'achat et unité d'achat modifiables dans le cadre Papier.
  - Écriture : UPDATE D60001 des zones papier (DDSORT … DDHSTK, dont **DDDA, DDCO** désormais chargées) seulement si le papier a changé.
- **Machine** (cadre Impression, liste des machines de tirage C800F) :
  - contrôles 1678 (machine), 9010 (rubrique d'impression C50002 pour les couleurs, sinon « ** »), rubrique liée sans
    détail pour la nouvelle machine (refus) ;
  - reconstitution : lignes d'impression recréées depuis C50021, rubriques liées recréées depuis le lien de la nouvelle
    machine (lien lié, sinon non lié), cadence des lignes de roulage recalculée, gâche fixe : ancienne gâche
    d'impression retirée, nouvelle ajoutée (MULGACFIX : LIGACH + LIGACG × groupes NPQ, retiration, LIEXPG 2 / 3) ;
  - écriture : DDSECT, puis **lignes D60002 de l'élément supprimées et réécrites** (comme SPSOR), triées comme CLASTN
    (séquence, type, référence) et renumérotées ; ligne gardée = toutes ses colonnes d'origine + boîtes / réponses /
    taux / résultats ; ligne recréée = colonnes du détail (DDAP I ou P, DDRULI, DDTREP, DDLBRF, DDATEL, DDTYPX, DDPXFP…),
    DDORDP et gâche d'étape repris d'une ligne d'origine de la même rubrique, décompositions à zéro.
  - « Annuler les modifications » restaure machine, lignes et papier d'origine.
- Empreinte (contrôle optimiste) : DDSECT, DDSORT, DDSSOR, DDGRAM, DDPAPI, DDPA ajoutées.
- Fichiers : `Moteur/PapierMachineDevis.cs` (nouveau), `Ecrans/Devis/FenetrePapier.razor` (nouveau),
  `Services/SaisieDevisService.cs`, `Donnees/EnregistrementDevisDb2.cs`, `Donnees/ChargementDevisDb2.cs`,
  `Donnees/ReferentielDevisDb2.cs` (LIEXPG, LINLIG), `Moteur/Modele/ElementDevis.cs`, `Moteur/Modele/ParametrageDevis.cs`,
  `Ecrans/Devis/PageSaisieDevis.razor`, `NetPrint.Web/wwwroot/app.css`.

## Écarts connus (à arbitrer)
- Cadence : formule du port Devis2017 (cadence standard × abattement, réductions, tableau CAD), pas CALCAD / TABMAC.
- Contrôle des formats de la machine (SPMACH 420 et suivants) non porté ; format de tirage non recalculé.
- Changement de **couleurs** (recto / verso / basculées) : DEV100 reconstitue aussi l'impression (IMPIMP = 'C') ;
  pas encore fait (comportement S3a inchangé).
- Changement de grammage : DEV100 recalcule la cadence (IMPIMP = 'R') ; pas fait ici.
- Élément « sans impression » (***) : pas proposé dans la liste des machines.

## Essais à faire
1. Compiler, tests (dont architecture).
2. Élément : choisir un autre papier codé → prix repris, PRA recalculé ; enregistrer ; vérifier D60001 dans DEV100.
3. Papier non codé, puis sans papier ; erreurs 990 / 1424 / 36.
4. Modifier le prix d'achat et l'unité.
5. Changer de machine → onglet Fabrication : lignes d'impression de la nouvelle machine, rubriques liées recréées,
   cadence ; enregistrer ; rouvrir dans DEV100 (lignes, n° de ligne, valeurs) et dans la saisie (recalcul identique).
6. Machine refusée (pas de rubrique d'impression pour les couleurs) : message, liste revenue à l'ancienne machine.
7. Annuler après changement de machine et de papier : retour exact à l'origine.
8. Nouvelle version / copie avec changement de machine (réécriture sur le devis créé).
