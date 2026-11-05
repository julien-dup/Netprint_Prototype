# Lot S3c-5 — écarts S3c-2 à S3c-4 : moteur d'impression, textes 31 / 32, recherche des articles (05/11/2026)

Branche : `ventes/saisie-devis-s3c5` (créée depuis `main` après la fusion S3c-4).

## Décisions de Julien
- Périmètre : moteur d'impression (RUM 'U', gâche fixe au recalcul, CALPAS), texte libre de la pré-presse et du
  façonnage, recherche F4 des articles des frais annexes.
- Reportés : format de tirage recalculé et formats en pouces ; élément vierge (avec S5, création de devis).

## Ce qui est fait
- **RUM 'U' (SPMODR / SPDFAB)** : au changement de couleurs, les rubriques liées à la machine, ou non liées mais
  avec une gâche fixe (LCGACH > 0), sont recréées depuis leur détail C50001 (réponses gardées), comme les lignes
  d'impression (`PapierMachineDevis.ReconstituerCouleurs`, `RecreerDetail` mis en commun avec `ChangerMachine`).
- **Gâche fixe reconstituée (IMPIMP 'C' / 'R')** : `PapierMachineDevis.ReconstituerGacheFixe` = somme des gâches
  des rubriques (`RubriquesDevis.GacheRubrique` : LCGACH × coefficient LCOPT1, × éléments identiques si les frais fixes
  sont multipliés et sans option, par pose ou au mille ; tronquée par rubrique) + gâche de l'impression (MULGACFIX) ;
  puis, si les frais fixes ne sont pas multipliés, × éléments identiques / ancien nombre (CDET10). Appelée au
  changement de machine, au changement de couleurs et au recalcul de cadence (session : `ReconstituerImpression`,
  l'ancien nombre d'éléments identiques est noté avec les couleurs). Gâche automatique (TPGACA) : inchangée.
  Une gâche fixe saisie à la main est donc remplacée dans ces cas (comme DEV100).
- **CALPAS** (`ImpressionDevis.Calpas`) : feuille sans retiration (basculée : côté le plus chargé × 2 ; sinon recto +
  verso), feuille avec retiration (1 passage si recto + verso ≤ groupes, sinon demi-passages), continu (MTPASS = 'N'
  → 1 ; sans barre de retournement recto + verso ; avec : ensemble), roto à développement variable (groupes MTGRX1-8
  du développement MTDVA1-8 égal à la hauteur de tirage). Utilisé :
  - à la création des lignes d'impression : ligne de roulage (RO / RM / RP) dont le nombre du modèle est 0 (LINBR) ;
  - pour choisir la rubrique C50002 : couleurs exactes, sinon « > » si plus d'un passage, sinon « ** »
    (`ImpressionDevis.RubriqueImpression`, `ReferentielDevis.GetRubriqueImpression(…, passages)`, chargement, contrôle
    de la machine et des couleurs). Le chargement de C50002 accepte maintenant LICRO = '> ' (avant : int.Parse).
  - **Changement** : le nombre des lignes de roulage n'est plus remplacé à chaque calcul par la formule Devis2017
    (`NombreDePassagesImpression`, gardée mais inutilisée) : DEV100 ne le recalcule qu'à la création de la ligne.
- Référentiel : MTDVA1-8, MTGRX1-8 (AA000J) → `MachineImpression.DeveloppementsAuto` / `GroupesMaxiDeveloppement` ;
  `RubriqueImpression.MultiPassage`.
- **Texte libre pré-presse / façonnage** : lu (D60004 RELMT 31 / 32), bouton « 📝 Texte libre… » dans la barre de
  l'onglet Fabrication pour ces deux éléments, compté dans les modifications, écrit à l'enregistrement, remis par Annuler.
- **Recherche F4 des articles** (SPF010R appelé avec stocké = 'N') : bouton 🔍 (ou F4 dans la zone article) dans la
  fenêtre des frais annexes ; articles SPF010 de la société non stockés (ASTK = 'N') dont le code commence par le texte
  ou dont la désignation le contient, 200 affichés ; le choix remplit le code et la désignation. Échap ferme la
  recherche, puis la fenêtre. (`ChargementDevisDb2.RechercherArticles`, `SaisieDevisService.ArticlesAsync`,
  `ArticleFrais`.)
- Tests : `ImpressionDevisS3c5Tests.cs` (CALPAS feuille / continu / développement variable, rubrique « > », gâche
  fixe reconstituée et éléments identiques).

## Écarts / limites
- **Changement de couleurs sans changement de machine** : DEV100 remet E4NTRG à 0 puis, pour une rubrique 'U',
  retire l'ancienne gâche et ajoute la nouvelle (bilan nul) : la gâche des rubriques semble alors perdue, seule celle
  de l'impression reste. Ici, la gâche est reconstituée complètement (rubriques + impression), comme pour un
  changement de machine. **À vérifier dans DEV100** sur un élément avec une rubrique à gâche fixe.
- Ajout / retrait de rubriques (S3c-2) : gâche toujours ajustée par différence (DEV100 : IMPIMP 'R' → reconstitution) ;
  même résultat sauf gâche saisie à la main.
- Option hypothèse (HY, *IN26) : la gâche est reconstituée (DEV100 ne la touche pas).
- CDET10 appliqué seulement quand le nombre d'éléments identiques change (DEV100 : à chaque passage, ratio 1 sinon).
- SPF010R : seulement la recherche par code / désignation (pas les autres critères : famille, compte client, modèle…) ;
  pas de prix repris (DEV100 non plus).
- Toujours reportés : format de tirage recalculé, pouces, élément vierge, cadence des hypothèses automatiques (cRecCad).

## Essais à faire (Julien)
1. `dotnet build`, `dotnet test`.
2. Changer les couleurs d'un élément qui a une rubrique liée à la machine (ou à gâche fixe) → onglet Fabrication :
   lignes de la rubrique recréées, gâche fixe = rubriques + impression ; comparer à DEV100 (voir l'écart ci-dessus).
3. Changer la quantité ou le grammage → gâche fixe reconstituée (une gâche saisie à la main est remplacée).
4. Frais fixes non multipliés : passer de 2 à 3 éléments identiques → gâche × 3 / 2 (comparer à DEV100).
5. Machine dont la rubrique C50021 a un nombre à 0 sur la ligne de roulage → nombre = passages (ex. 4 / 4 couleurs
   sur 4 groupes sans retiration → 2) ; ouvrir un devis existant : le nombre enregistré n'est plus modifié au calcul.
6. Machine avec une rubrique « > » : couleurs sans rubrique exacte et plusieurs passages → rubrique « > » prise.
7. Texte libre du façonnage (élément 32, onglet Fabrication) → enregistrer → consultation (texte de l'élément 32) ;
   Annuler → texte d'origine.
8. Frais annexes : 🔍 / F4 → recherche par code et par mot ; choisir → code et désignation remplis ; Valider.
