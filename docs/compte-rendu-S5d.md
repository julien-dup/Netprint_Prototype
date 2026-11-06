# Compte rendu — lot S5d (F14, F17, mille plus du pied, petits écarts) — 06/11/2026

Branche `ventes/saisie-devis-s5d` (depuis `main` après les PR #21 et #22). Analyse préalable : `docs/analyse-S5d.md`.

## Mille plus du pied (VM, méthodes A et F) — calculé et affiché seulement
- Cumuls (SPPIED) : papier `RM(1) = T3(E4NTRM × E4PDFP)`, `VM(2) = T2(prix au kg × RM(1))` (pas de gâche ni d'unité d'achat), dans VM(4) si le papier est compté, VM(3) hors provenance C / S, RM(4) poids ; matière `H2(H2(TNRSM2 × KF) × prix)` ; sous-traitance `H2(TNRSM2 × prix proportionnel)` si résultat > 0 ; opération `T2(TNRSM2 × (taux machine + MO))` (ateliers), machine VM(7), MO VM(8) ; port VM(29) = DPMP (`ResultatPort.PortMillePlus`).
- SPRECA (méthode A, branche ELSE de `CFTYPE = 'B'`) : FG mille plus `T2(T2(VM × TFM) / 100)` (zone 10,2 sans intermédiaire à 6 déc.) + manutention `RM(4) × taux` → VM(30) (sans frais administratifs) ; VM(40) = port + papier + matières + sous-traitance + ateliers ; VM(33) = `T2((VM(40) + VM(30)) / TAUPVC)` (sans honoraires), VM(38) = VM(33) ; VM(43) majorations et VM(44) frais commerciaux (sans montant d'honoraires) sur VM(38) ; VM(31) = VM(40) + VM(30) + VM(43) + VM(44) ; VM(32) = `T2(VM(31) / TAUPVM)` ; PUINI : VM(35) / VM(36) = `H2(VM / T6(1000 / diviseur))`, forfait inchangé.
- Code : `EntreesMillePlus`, `PiedMillePlus` (CalculDev100.cs), `ResultatPied.MillePlus`, `ResultatLigne.ValeurMp`, `PapierElement.PoidsMillePlus / ValeurMillePlus` ; cumul dans `CalculDevis.Executer`. Récap : colonne « Mille plus » (DEV10016 : F5PRAM = VM(40), F5MFGM = VM(30), F5MJM = VM(43), F5MCOM = VM(44), F5PRM = VM(31), F5PVMM = VM(35), F5PVCM = VM(36), F5PVRM). D5000F (colonnes mille plus) non réécrit ; pas de comparaison au contrôle du calcul. Recalcul à blanc (golden master) inchangé (pas de mille plus).

## F14 — coefficients prix (DEV10025, D50009)
- Fenêtre `FenetreCoefficientsPrix` depuis le récap : 10 coefficients (4,3 ; 0 à 9,999) et la base (1 PR, 2 PRA). « Recharger » (F5) : DEV042 de la catégorie, sinon « ** » (`ChargementDevisDb2.LireCoefficientsCategorie`) ; « Annuler » (F12) : rien n'est changé.
- Chargement : D50009 de la version (absente : zéros, comme `clear ecoeffs`) ; création : DEV042 de la catégorie (comme `CreationDevisDb2`).
- Enregistrement (si modifiés) : UPDATE D50009 de la version, INSERT si absente (SPSOR l. 18752). D50009 dans l'empreinte. Pas d'effet sur le calcul.

## F17 — marges par poste (SPKOEF, DEV10023 / DEV10024, D50003)
- Postes (`MargesPostes.Postes`, calculés par `CalculDevis`) : M matières (CMPMAT), P papiers (qté = poids acheté R(4) ; tranches TVP / TMP sur V(4)), S sous-traitance (tranches TVS / TMS sur V(6)), T transport (CMPTRA), puis atelier + section des opérations (libellé RSLB6, coef RSMARG de C800F ; cumuls tronqués au centime comme les EVAL). Coef du devis (D50003 DCREF / DCCOF1) prioritaire.
- AA000Z : CMPMAT / CMPTRA / TVP / TMP / TVS / TMS lus dans CFOPT3 (positions 167–278 de l'enregistrement, zones étendues ; `MargesPostes.LireParametres`). C800F.RSMARG ajouté au chargement des opérations (`Section.Marge`).
- Fenêtre `FenetreMargesPostes` (un tableau) : valeur = `T2(coût × (1 + coef / 100))`, totaux, PV remis par unité (`T2(T6(Σ / quantité) × diviseur)`, forfait = Σ), coefficient moyen = Σ valeurs / (coût + majorations V(43)). Valider : PV remis et PV remis mille plus reportés au récap, coefficients de tous les postes affichés retenus. Enregistrement (si modifiés) : DELETE D50003 du devis (hypothèse comprise) puis une ligne par poste (DCCOF2 = 0). D50003 dans l'empreinte.
- **Écart** : DEV100 affiche d'abord le coefficient moyen sans les majorations (F24MAJ à 0 avant la première Entrée) ; ici toujours avec V(43).
- Ignoré : branches « prix de cession » (SOP15 = 'O', commentées dans le RPG ; D50003 n'est chargée que si SOP15 ≠ 'O' : non testé ici).

## Petits écarts
- E9IDEM ≤ 0 → 1 (SPCTR4 l. 14009) : à chaque contrôle des éléments (`Imposer`).
- Enseigne supprimée : rien à faire, PRT320L1 sélectionne `ENTAG = ' '` → 1450, comme le référentiel du prototype.

## Tests
`tests/.../MoteurDevis/MargesPiedS5dTests.cs` : pied mille plus (méthode A, unité, forfait), tranches, valeur d'un poste, totaux, cumul d'une opération, priorité du coef du devis, zones étendues, CFOPT3, coefficients prix.

## À vérifier aux essais
- Colonne mille plus du récap comparée à DEV100 (DEV10016, colonne de droite) sur un devis réel.
- F17 : postes et coefficients par défaut identiques à DEV100 (libellés des sections, tranches papier).
- F14 : Recharger / Annuler, enregistrement D50009 ; F17 : enregistrement D50003, PV remis reporté.
