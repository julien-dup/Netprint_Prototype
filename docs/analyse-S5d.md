# Analyse préalable — lot S5d (F14, F17, mille plus du pied, petits écarts) — 06/11/2026

Décisions de Julien (06/11) : **tout dans S5d** (F14 + F17 + VM + E9IDEM + enseigne supprimée) ; F14 **modifiable** ; mille plus du pied **calculé et affiché seulement** (colonnes mille plus de D5000F non réécrites, pas de comparaison au contrôle du calcul).

## Petits écarts
- **E9IDEM** (SPCTR4 l. 14009) : `E9IDEM ≤ 0 → 1` avant les contrôles (nombre d'éléments identiques).
- **Enseigne supprimée** : déjà refusée de fait (référentiel `PRT320F ... ENTAG <> '*'`, contrôle 1450 dans `EnteteDevis.Controler`) ; le RPG (l. 3940) fait `CHAIN PRT320F1` (logique : à vérifier si elle exclut ENTAG '*'). Rien à coder sauf écart constaté.

## F14 — coefficients prix (ECR13 l. 5650–5680, DEV10025 l. 3764 du DDS)
- Fenêtre : EPCOE1…EPCO10 (4,3 chacun), EPBASE (1 car. : 1 = prix de revient, 2 = PRA). F12 = annuler (`savcoeffs` restauré), F5 = recharger depuis **DEV042** (`EECAT`, sinon `'**'` : CMBASE, CMCOE1…CMCO10). Aucun contrôle des valeurs.
- Écriture : D50009 par version (SPSOR l. 18752 : CHAIN puis WRITE si absent, sinon UPDATE). Chargement l. 11454. Création : déjà faite par `CreationDevisDb2` (INSERT … SELECT depuis DEV042 l. 183).
- Existant réutilisable : `ComplementsDevisDb2.LireCoefficientsAsync`, `ComplementsDevisService.CalculerCoefficients` (tableau des prix de la fiche).

## Mille plus du pied (VM)
- Cumul par ligne (SPPIED ~l. 9330–9370) : matière `VM(5) += TNRSM2 × TNKF × TNPXFP` (MULT(H)), sous-traitance `VM(6) += TNRSM2 × TNPXF` (si TNRSQT > 0), opération `VM(K=9+atelier) += TNRSM2 × (TNPMA+TNPMO)`, `VM(7) += TNRSM2 × TNPMA`, `VM(8) += TNRSM2 × TNPMO`. Papier VM(3)/VM(4) (SPUACH), port VM(29) = DPMP (SPCLAD, déjà calculé : `ResultatPort.PortMillePlus`).
- SPRECA (l. 9861…) : FG mille plus `VM(8)×TFM(2)`, `VM(7)×TFM(3)`, `VM(3)×TFM(1)`, `VM(6)×TFM(4)`, `VM(5)×TFM(5)` ; `TPRAMG = VM(29)+VM(4)+VM(5)+VM(6)+VM(9…18)` puis `VM(33) = TPRAMG / TAUPVC`, `VM(38) = VM(33)` ; second calcul `TPRAMG = VM(29)+VM(4)+VM(5)+VM(6)+VM(7)+VM(8)` → `VM(32) = / TAUPVM`, `VM(33) = / TAUPVC` ; `VM(37)` (PV remis mille plus) ≠ 0 → VM(38) … Lire la plage 9861–10110 complète (`grep -ai 'vm('`) avant de coder ; méthode B (10207–10310) non concernée.
- Moteur actuel : `CalculDev100.Pied` (l. ~407) ne calcule que V ; `ResultatPied` à compléter (PRA, PV mini, PV conseillé mille plus).

## F17 — coefficients de marge par poste (ECR13 l. 5640, SPKOEF l. 6239, SPKOEF2, DEV10023 / DEV10024)
- Postes (tableaux WPO/WLP/WCO/WCM/WQT/WKF, DIM 50, alimentés dans SPPIED l. 9370–9460) : 2 = « M » Matières (V(5)/VM(5), coef CMPMAT de AA000Z), 3 = « P » Papiers (V(4)/VM(4), qté R(4), coef par tranche TVP/TMP de AA000Z : V(4) ≥ TVP(5) → TMP(5), sinon premier X avec V(4) ≤ TVP(X)), 4 = « S » Ss-traitance (V(6)/VM(6), tranches TVS/TMS), 5 = « T » Transport (V(29)/VM(29), CMPTRA ; rafraîchi dans SPKOEF), 6+ = atelier + section (TNATE+TNSEC, libellé RSLB6 de C800F, coût (TNPMA+TNPMO)×TNRSQT, mille plus ×TNRSM2, qté TNRSQT, coef RSMARG de C800F). Coef d'un poste : d'abord **CPO/CKF** (D50003 du devis : DCREF / DCCOF1, chargé l. 11194 si SOP15 ≠ 'O'), sinon la valeur par défaut ci-dessus. AA000Z (DS l. 2548) : CMPMAT 167-170 (4,2), CMPTRA 171-174, CMPMAJ 175-178, TVP 179-203 (5×5,0), TMP 204-228 (5×5,2), TVS, TMS.
- Écran : par poste valeur `VLQ = PRQ × (1 + coef/100)`, `VLM = PRM × (1 + coef/100)` ; totaux F24PRA, F24PVR, F24PVRM ; F24PVU = F24PVR (forfait SNUM 999999999) sinon `F24PVR / E1QTED × SNUM` (Z156 15,6) ; coef moyen F24KF = F24PVR / (F24PRA + F24MAJ). Après modification : si SOP15 ≠ 'O' : V(37) = F24PVU, VM(37) = F24PVRM, SPRECA, F24MAJ = V(43).
- Validation (F9 dans la fenêtre) : F5PVR = F24PVU, F5PVRM = F24PVRM (PV remis du récap), coefs reportés dans CPO/CKF (ajout si poste absent) et WKF. F12 = sortie sans rien reporter.
- Écriture D50003 (SPSOR l. 18520) : suppression des lignes du devis puis une ligne par CPO non blanc (DCREF, DCCOF1).
- Branches SOP15 = 'O' (prix de cession) commentées dans le RPG : ignorer.

## Fichiers probables
`Moteur/CalculDev100.cs` (Pied, cumul VM), `Moteur/CalculDevis.cs`, `Moteur/RecapDevis.cs`, `Services/SaisieDevisService.cs`, `Donnees/ChargementDevisDb2.cs` (D50003, D50009), `Donnees/EnregistrementDevisDb2.cs` (UPDATE D50009, D50003 supprimé / réécrit, empreinte), `Donnees/ReferentielDevisDb2.cs` (AA000Z CMPMAT/CMPTRA/TVP/TMP/TVS/TMS, C800F RSMARG / RSLB6), `Ecrans/Devis/PageSaisieDevis.razor` (récap : boutons F14 / F17, colonne mille plus), nouvelles fenêtres `FenetreCoefficientsPrix.razor`, `FenetreMargesPostes.razor` (types publics / délégués, cf. FenetreFraisAnnexes).
