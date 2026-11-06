# Compte rendu — lot S3c-3 : copie / suppression d'éléments, texte libre, frais annexes

Branche `ventes/saisie-devis-s3c` (à la suite de S3c-2, 041ccba). Décisions de Julien (05/11/2026) : copie seule (pas d'élément vierge), copie de l'état en cours, renumérotation des éléments à l'enregistrement, texte libre et frais annexes dans ce lot.

## DEV100 (références)
- F8 écran 4 (4925) : copie complète de l'élément courant, désignation « copie … », 30 éléments au plus.
- Option 3 écran 4 (4587) : suppression de l'élément après confirmation.
- SPSOR (18580–18620) : suppression puis réécriture de D60001 / D6001C / D60003 / D60002 / D60004 ; RELMT renuméroté 1 à n (W4LIG).
- Contrôle 1680 / 1681 (5060) : déjà porté (S3b-2), suit le nombre d'éléments en mémoire.
- Texte libre SPTEXTE / SPVAL42 (19144, 19915) : D50004 (devis, 300 lignes), D60004 (élément, 50 lignes), 74 car., F14DB / F24DB « double brillance ».
- Frais annexes Spfrais / Spctl19 (19429–19615), écriture 18698–18735 : D50005 par devis + version (clé KLDEV2, sans hypothèse), 10 lignes ; contrôles : article ou désignation (60), quantité (61), PU (62), article SPF010 inconnu (63) ; PV = (1 + marge/100) × PU × qté, tronqué (Z-ADD).

## Réalisation
- `Moteur/ElementsDevis.cs` : `Copier` (Clone de Devis2017 complété : n° de ligne, gâches d'étape, indicateurs de calcul, TailleFondPerdu, FraisFixesMultiplies, PapierStocke, DateAchat, Conditionnement, support recopié, texte), `Normaliser` / `TextesIdentiques` du texte libre.
- `Moteur/FraisAnnexesDevis.cs` : `LigneFrais`, `PrixVente`, `Controler` (Spctl19), `Identiques`.
- `SupportDevis.Copie()` (MemberwiseClone : le choix du papier modifie le support en place).
- Session : `CopierElement` (n° suivant, boîtes saisies de la source reprises, taux horaires enregistrés de la source via `IdEnregistre`), `SupprimerElement` (au moins un élément), `SaisirDesignation`, `ModifierTexte` / `TexteModifie`, `FraisAnnexes` / `AppliquerFrais` ; `Annuler` retire les copies et rétablit les éléments supprimés, désignations, textes et frais ; `ModificationsElements` dans `NombreModifications`.
- Service : `AppliquerFraisAsync` (désignations SPF010 par `ChargementDevisDb2.LireArticles`).
- Chargement : frais D50005 dans `DevisCharge.FraisAnnexes`.
- Écriture (`AppliquerAsync`, même transaction) :
  1. copies : INSERT … SELECT de l'élément enregistré source (D60001, D6001C, D60003, D60002) sous le nouveau RELMT, puis zones de l'élément (papier, machine, DDDESI toujours écrits), lignes réécrites (`ReecrireLignesAsync`, DDLIG d'origine retrouvés) et étapes régénérées (SaveEtape) ;
  2. suppressions : DELETE dans les 7 tables de l'élément (D60001, D6001C, D60003, D60002, D60004, D60001P, D60001R) ;
  3. DDDESI écrit si la désignation a changé ;
  4. texte libre : DELETE + INSERT (D50004 / D60004), lignes 1 à la dernière non vide ; copies : toujours ;
  5. frais annexes (si modifiés) : DELETE + INSERT D50005 de la version ;
  6. renumérotation 1 à n en deux temps (RELMT + 40, puis − 40) dans les 7 tables.
- Écran : onglet Éléments → barre Désignation, « ⧉ Copier l'élément », « ✕ Supprimer l'élément » (confirmation), « 📝 Texte libre… » ; onglet Récap → « 📝 Texte libre du devis… », « 💶 Frais annexes… » (total affiché). Fenêtres `FenetreTexteLibre.razor`, `FenetreFraisAnnexes.razor` (délégués, types publics).
- Tests : `tests/…/MoteurDevis/ElementsDevisS3c3Tests.cs`.

## Écarts / limites
- Pas d'élément vierge (décision) ; la copie est ajoutée en fin de liste (DEV100 : premier emplacement non renseigné).
- N° en mémoire non réutilisés avant l'enregistrement : si le n° 30 est atteint, enregistrer puis recopier.
- Texte libre et frais : hors empreinte de contrôle optimiste (une modification concurrente serait écrasée).
- D50005 est par version : modifier les frais depuis une hypothèse les change pour toute la version (comme DEV100).
- Pas de recherche F4 des articles (SPF010R) ; pas de pré-remplissage du PU depuis APRVT (DEV100 ne le fait pas au contrôle).
- Lignes de texte : les blancs de tête sont écrits mais la lecture (trim) les retire.
- Texte libre de la pré-presse / du façonnage (D60004 RELMT 31 / 32) non géré.

## Essais à faire (Julien)
1. Copier un élément modifié (papier / machine / boîte) → bandeau de prix ; enregistrer ; rouvrir : élément « copie … » identique, lignes et rubriques, n° consécutifs.
2. Supprimer l'élément 1 d'un devis à 3 éléments → enregistrer → éléments 1 et 2 (anciens 2 et 3), lignes / étapes / texte suivis ; contrôle 1680 / 1681 si les cahiers ne suivent pas.
3. Copier puis supprimer la source dans la même saisie → la copie est bien écrite.
4. Annuler après copie / suppression → retour à l'état d'origine.
5. Texte libre du devis et d'un élément (gras, ligne insérée) → enregistrer → consultation (FEN_VisuTexteLibre).
6. Frais annexes : article SPF010 connu / inconnu, ligne sans quantité ou sans PU, PV calculé ; enregistrer → onglet Frais de la consultation.
7. Nouvelle version / copie / hypothèse avec une copie d'élément.
