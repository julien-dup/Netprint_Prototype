# Lot S3c-2 — rubriques d'un élément (05/11/2026)

Branche : `ventes/saisie-devis-s3c` (suite de S3c-1, non fusionnée).

## Décisions de Julien
- Interface : **tableau O/N comme DEV100** (écran DEV10006, fichier AA000O), puis questionnaire des rubriques ajoutées (DEV10007).
- Périmètre : **éléments + pré-presse (31, tableau P) + façonnage (32, tableau F)**.
- Étapes : **comme DEV100** : DDORDP renuméroté de 10 en 10, D60001P / D60001R régénérés (SaveEtape).
- Contrôles portés : questionnaire, rubrique / lien machine, format de tirage, inter-rubriques.

## Ce qui est fait
- Onglet Fabrication : bouton « 🧩 Rubriques… » → `Ecrans/Devis/FenetreRubriques.razor` (reçoit des délégués, pas la session).
  - Tableau AA000O (SPTABR) : type produit + type de tableau (C / P / F) ; catégorie + sous-catégorie + section, puis sans
    sous-catégorie, sans catégorie, puis sans section ; pour F, d'abord avec le chemin de façonnage (DECHEF = TBCHEM).
    Case cochée = rubrique choisie (SPTARA) ; ★ = proposée par défaut (TBON) ; rubrique choisie hors tableau affichée en italique
    (retirable : écart, DEV100 ne la montre pas).
  - Contrôles du choix : 1649 (E300F), 1711 (lien C50001 : lié à la section, sinon non lié), 2501 / 2502 (format de tirage
    hors bornes TRLRMI…TRHAMX, éléments 1 à 30, transcription littérale), inter-rubriques DEV075E (type 1 → 557, types 2 et 3 → 911,
    observation TBOBS ajoutée au message).
  - Questionnaire des rubriques ajoutées : réponses par défaut (TRRVDn), 25 obligatoire, 26 / 27 bornes (si réponse ≠ 0),
    780 / 783 code matière (code recherche TRCRDn), 73 valeur hors E300B (liste déroulante quand il y a des valeurs possibles).
  - Les mêmes contrôles s'appliquent désormais à la saisie d'une réponse dans l'onglet Fabrication (refus + message).
- `Moteur/RubriquesDevis.cs` (nouveau) : tableau, cases, contrôles, application :
  - rubrique retirée : lignes supprimées, étape vide supprimée ; rubrique ajoutée : une étape (opération process TROPEP),
    détail du lien (lié à la machine, sinon non lié), réponses saisies, séquence et taux de gâche du lien ;
  - gâche fixe (SPDFAB, hors gâche automatique) : ± LCGACH × coefficient (réponse LCOPT1, sinon 1 ; × éléments identiques si
    frais fixes multipliés et LCOPT1 vide), / poses (LCEXPG 2) ou × 1000 / hauteur de tirage (3) ; retrait avec les anciennes réponses ;
  - cadence recalculée si une rubrique ajoutée / retirée porte une réduction de cadence ; puis TraiteElement.
- Session : `CasesRubriques`, `ControlerChoixRubriques`, `ControlerReponse`, `AppliquerRubriques`, `RubriquesModifiees` (comptée
  dans les modifications) ; `StructureImpression` garde aussi les étapes et rubriques d'origine (Annuler) ; `SaisirReponse` renvoie
  le message de refus.
- Écriture : élément dont les rubriques ont changé → lignes D60002 réécrites (mécanisme S3c-1) ; **DDORDP renuméroté comme SPSOR
  pour tous les éléments réécrits** (y compris changement de machine) ; ligne nouvelle : DDNSEQ / DDPGAV du lien ; élément sans
  ligne d'origine (pré-presse ou façonnage vide) accepté (clé prise du devis) ;
  **SaveEtape** : D60001P et D60001R de l'élément supprimés puis recréés par INSERT … SELECT depuis D60002 ⋈ E300F
  (TROPEP ≠ blanc), pour les éléments réécrits et ceux dont une réponse a changé.
- Référentiel : E300F TRLRMI / TRHAMI / TRLRMX / TRHAMX, C50001 LCEXPG, AA000O RSCAT + TBCHEM, DEV075E (nouveau cache).
- Tests : `MoteurDevis/RubriquesDevisTests.cs` (questionnaire, format, inter-rubriques, gâche).

## Écarts connus
- Codes 557 / 911 : texte du message PRTMSG2 non disponible ; message reconstitué + observation DEV075E.
- Bornes : comme DEV100, une borne maxi à 0 refuse toute réponse > 0.
- Gâche automatique (TPGACA = 'O') : pas de DS « gâche variable » (RGV) ; la gâche est recalculée par le moteur.
- Option hypothèse (HY, *IN26) : DEV100 ne cumule pas la gâche fixe ; ici elle est cumulée.
- Cadence : réductions LCCAD / LCPOUL via la formule du moteur (RecalculerCadence), pas CALCAD.
- D60001P : DPCOM et DPMACP remis à blanc (comme SaveEtape).

## Essais à faire
1. Compiler, tests (dont architecture).
2. Élément : Rubriques… → tableau affiché, cases cochées = rubriques actuelles ; ajouter une rubrique avec questions →
   questionnaire, défauts, erreurs 25 / 26 / 27 / 73 / 783 ; valider → lignes ajoutées, calcul.
3. Retirer une rubrique → lignes disparues, gâche fixe diminuée ; Annuler → retour exact.
4. Contrôles 1711 (rubrique non liée), 2501 / 2502, DEV075E (si paramétré).
5. Façonnage (32) vide → ajouter une rubrique, enregistrer (premières lignes D60002 de l'élément 32).
6. Enregistrer, rouvrir dans DEV100 : lignes, DDORDP, D60001P / D60001R ; rouvrir dans la saisie (recalcul identique).
7. Réponse modifiée seule → D60001R mis à jour.
