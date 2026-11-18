# Compte rendu — ligne de sous-traitance ajoutée à la main (18/11/2026)

Demande de Dennis (recette du 17/11, société 11) : « il manque la sous-traitance dans la création du devis, dans les
éléments 1, 2, 3… ou dans le façonnage ». Branche `ventes/sous-traitance-devis`. Décisions de Julien (18/11) :
sous-traitance seule (ajouter / supprimer une ligne S), bouton « ＋ Sous-traitance » dans l'onglet Fabrication de chaque
élément et du façonnage ; suppression de toute ligne S (comme l'option 4) ; fournisseur d'une non codée contrôlé dans
B500F ; libellé modifiable seulement en non codée.

## DEV100 / DEV105
- Écran 10/11 (détail de fabrication) : option 5 (insérer), F6 (ajouter en fin), option 4 (supprimer), option 2
  (modifier) → SPMODL → `CALL DEV105` (`NP11/DEV105.rpgle`, écrans DEV10502 puis DEV10503).
- Ligne insérée : DSFAB remis à blanc puis rempli par DEV105 : rubrique 0, séquence 0, `TNAP = 'R'` ; écrite par SPSOR
  avec DDORDP 0.
- Contrôles de la ligne S (CTRDDS, écran DEV10503), dans l'ordre :
  - opération ≠ 999 : lien AZ00L1 (785), opération D000L1 (1214), libellé du lien HLIB ; 999 : libellé obligatoire (45) ;
  - règle obligatoire et connue, CCOMS à blanc ou `S` (843) ;
  - boîtes utilisées à zéro : 788 nombre, 789 temps, 792 cadence, 793 quantité, 794 diviseur ; non utilisées non
    nulles : 796 ;
  - prix si non codée (*IN49) ou lien sans prix (*IN48) : 1291 (aucun), 1266 (prix proportionnel / quantité, valeur /
    quantité), SPCAPX puis 1259 ;
  - prix du lien (HPRFIX, HPRPRO, HQTEPR) sinon saisis ; non codée : prix remis à zéro.
- SPCAPX : une seule valeur → prix proportionnel seul ; deux valeurs → prix fixe = V1 − T(Q1 / Q2) × V2 (tronqué
  à 2 décimales), proportionnel V2 pour Q2 ; prix fixe négatif → prix courants gardés.

## Réalisation
- `Moteur/SousTraitanceDevis.cs` : `SaisieSousTraitance`, `Regles`, `Lien`, `PrixASaisir`, `OperationNonCodee`,
  `Precalculer` (SPPREC : précalculs proposés à l'ouverture de la saisie), `PrixDeuxQuantites` (SPCAPX), `Creer`
  (contrôles), `Ajouter` (rubrique libre — hors rubrique — de l'étape d'ordre 0, créée si besoin, comme les lignes hors
  rubrique lues en base), `Supprimer` (rubrique libre vide et étape vide retirées).
- Référentiel : `FournisseursSousTraitance` (B500F, PTAG = ' '), les liens AZ00F pointent sur ces fournisseurs.
- Chargement : ligne S non codée (DDREF `fff999`) : opération construite avec le fournisseur et DDLBRF (auparavant :
  anomalie « opération non trouvée », désignation « (non codée) »).
- Session : `AjouterSousTraitance`, `SupprimerSousTraitance`, `SousTraitancesModifiees`, `SousTraitanceAjoutee` ;
  l'élément est noté dans `origineStructures` : toutes ses lignes D60002 sont réécrites à l'enregistrement (mécanisme
  du lot S3c-1) et restaurées à l'abandon ; modifications comptées. Ligne hors rubrique réécrite : DDAP = `R`.
- Écran : `FenetreSousTraitance.razor` (fournisseur avec liste filtrée, opérations du fournisseur + 999, libellé, règle,
  boîtes de la règle, prix du lien ou saisis, deux valeurs / deux quantités, commentaire) ; bouton « ＋ Sous-traitance »
  de l'onglet Fabrication ; ✕ sur les lignes S quand « Modifier les lignes » est coché ; ligne ajoutée surlignée.
  `colonnes.js` régénéré (DDLBRF, DDPXFP, DDPXF, DDQP ; 276 colonnes).
- Tests : `tests/NetPrint.Modules.Ventes.Tests/MoteurDevis/SousTraitanceDevisTests.cs`.

## Écarts et limites
- Fournisseur d'une non codée contrôlé dans B500F (DEV105 ne le contrôle pas).
- Opération codée : libellé du lien, non modifiable (DEV105 permet de le changer sur l'écran 2).
- La ligne ajoutée est rangée dans le groupe « Lignes hors rubrique » (pas à la position du curseur : la grille est
  groupée par étape / rubrique) ; séquence 0 comme DEV100, donc écrite en tête de l'élément (tri séquence / type /
  référence de la réécriture).
- Pas de tableaux (TABMAC) dans la proposition des boîtes : appliqués au calcul suivant, comme pour les autres lignes.
- Suppression de la dernière ligne d'une rubrique : la rubrique reste choisie en mémoire mais n'a plus de ligne
  D60002, donc n'est plus réécrite dans D60001R (SaveEtape repart des lignes), comme DEV100.

## À essayer
Société 8 ou 11 : ajouter une ligne codée (lien avec prix), une codée sans prix, une 999 avec deux valeurs ;
enregistrer, rouvrir (lignes et prix relus, désignation de la 999), comparer à DEV100 (option 5 sur le même devis).
Supprimer une ligne S d'une rubrique et une ligne ajoutée ; abandonner (lignes restaurées).

## Extension du 18/11 (après-midi) : lignes d'opération et de matière
Décision de Julien : ajouter aussi les lignes matière et opération, d'après DEV105 (écran « Ajouter » de NETPRINT A :
type de ligne O / M / S). Le point 1 du mail du 18/11 (stock et prix papier) attend le module Stock.
- `Moteur/LignesManuellesDevis.cs` : `SaisieOperation`, `SaisieMatiere`, `Regles(r, type)` (CCOMS à blanc ou égal au
  type), `ValeursProposees` (temps SOTPST / cadence SOCAST du lien, puis précalculs), `CreerOperation` (CTRDDO : 1213
  section, 1214 opération, 784 lien section / opération, 843 règle, temps / cadence du lien si à 0, boîtes 788-796),
  `CreerMatiere` (CTRDDM : 783 matière (supprimée refusée), 999999 non codée : libellé (45) et prix d'achat (1259),
  prix et coefficient de la fiche pour une codée, 843, boîtes).
- `LigneFabricationMatiere.Libelle` (AJOUT) : libellé d'une matière non codée (DDLBRF), lu au chargement (plus
  d'anomalie « matière 999999 non trouvée »), réécrit dans DDLBRF.
- Sous-traitance : prix d'un lien qui en a non modifiables (DEV10503 : F2PXFP protégé sans *IN48 / *IN49).
- Session : `AjouterOperation`, `AjouterMatiere`, `AjouterSousTraitance` → `AjouterLigne` ; `SupprimerLigne` pour
  toute ligne d'une rubrique ou hors rubrique (option 4 de DEV100 ; pas les lignes d'impression) ; `LigneAjoutee`,
  `LignesModifiees`.
- Écran : `FenetreLigneFabrication.razor` (remplace `FenetreSousTraitance.razor`) : type de ligne, puis section +
  opération, matière (liste filtrée, case « non codée »), ou fournisseur + opération ; règle ; boîtes proposées ; prix
  selon le type. Bouton « ＋ Ajouter une ligne… » de l'onglet Fabrication ; ✕ sur toute ligne supprimable.
- Tests : `MoteurDevis/LignesManuellesDevisTests.cs`, `SousTraitanceDevisTests.Prix_du_lien_non_modifiables`.
- Non repris : raccourcis de règle de NETPRINT A (Fixe, Tours/Feuille, Exemplaires), propres au client graphique.
