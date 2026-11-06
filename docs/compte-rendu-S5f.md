# Lot S5f — pied du devis, méthodes B et C (AA000Z.CFTYPE)

Point non porté jusqu'ici : seules les méthodes A et F calculaient le pied (B / C : « méthode non portée », enregistrement refusé).

## Source (DEV100.rpgle sans CR)
- SPRECA 9861 : taux de stockage / financiers / règlement (communs, déjà portés S5a) ; W5TCO = 0 hors A / F ; C : REC200 (lecture F500F) ; CALTOX 10478.
- Méthodes A et C : 9939–10050 (FG par poste) ; C : REC250 10533 (tranche de TPRAPG dans TVL → TYMIN / TYCON ; tranche de TCN1 dans TMA → TYCOM ; W5TCO = ICOEF × TYCOM), CALTOX avec TMN1 / TCN1, PV mini 10397.
- Méthode B : 10055–10345 : TPRAPG = sous-total PRA + majoration quantité juste (E1OPT1, SPCMAJ 16259, DEV041F) + manutention + frais administratifs ; frais de stockage 2e formule (E2OPT2 : TPRAPG × E2MOIS / 100 × CMFS(E2FATL)) ; PV mini (sauf SOP15) et PV conseillé sans commission ; V(38) = PV remis ramené à la quantité, sinon PV conseillé ; commission : ratio V(38) / (TPRAPG + V(38) × taux total) dans T1 / T (AA000Z TRP / TCM) × ICOEF ; récap DEV10015 : FG = TFM(1) % de V(38), majorations (sur V(38)) + TPRAP2 + F5CMAJ, frais commerciaux, PRA total V(45), PR total V(31).
- Récap : 5581 (DEV10015 en B, DEV10016 sinon) ; 5711 : en B, saisie du PV remis → V(37) et nouveau SPRECA.
- F500F : fichier décrit dans le programme (192 car., clé 8 car. RSOC + n° d'enregistrement + type de produit + catégorie) ; enregistrement 1 : TVL (15 × 7,0), TMA (15 × 4,4) ; enregistrement 2 : TYMIN, TYCON, TYCOM (15 × 4,4).

## Portage
- `Moteur/MethodesPied.cs` : `EntreesMethodesPied` (ICOEF, PV remis, quantité juste + coefficient, stockage 2e formule, CMFS1-3, SOP15, table TRP / TCM, tranches F500F), `TranchesMethodeC`, `CoefficientsQuantite`, `DetailMethodePied` (commission recalculée, V(38), F5CMAJ, stockage 2e formule, PRA total) ; `Entrees(devis, referentiel)`, `CoefficientQuantiteJuste`, `Rang` (REC250), `TauxTableCommission`, `Tranches` (lecture F500F), `LireCoefficientsStockage`.
- `CalculDev100.Pied` : C dans la branche A (marges et commission des tranches) ; `PiedMethodeB`. `EntreesPied.Methodes`, `ResultatPied.Detail`.
- Référentiel : `CoefficientsQuantite` (DEV041F, chargé si B), `TranchesMethodeC` (F500F, chargé si C), `ParametresGeneraux.CoefficientsStockage` (CFOPT3 positions 113–124) et `PrixCession` (AA0007.SOP15).
- `CalculDevis` / `RecalculABlanc` : `MethodesPied.Entrees`. Enregistrement : en B / C, DETCO = commission recalculée par le pied.
- Récap (`PageSaisieDevis.razor`) : en B, lignes de DEV10015 (sous-total PRA, majorations, PRA total, frais généraux, frais commerciaux avec le taux de commission, PR total).

## Écarts
- B : majoration quantité juste mille plus (F5CMAJM) nulle : le RPG la calcule sur un TPRAMG pas encore alimenté (reste du calcul précédent).
- B : ratio hors table (aucun seuil ≥ ratio) : commission 0 ; le RPG garde le taux du calcul précédent. Idem C : F500F absent → marges et commission nulles.
- La société d'essai est en méthode A : **aucune comparaison possible avec DEV100** ; valeurs des tests calculées à la main.

## Tests
`tests/NetPrint.Modules.Ventes.Tests/MoteurDevis/MethodesPiedS5fTests.cs`.
