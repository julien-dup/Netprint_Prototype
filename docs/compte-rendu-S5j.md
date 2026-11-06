# Lot S5j — écriture des colonnes mille plus de D5000F

Depuis S5d le pied mille plus (VM) était calculé et affiché, pas écrit. DEV100 l'écrit par SPAlimVal (l. 6054) puis la DS positionnelle FENT → D5000F (ordre des zones F5… = ordre des colonnes 64 à 102).

| Colonne | DEV100 | Prototype |
|---|---|---|
| DEPRAM | VM(40) | `PiedMillePlus.Pra` |
| DEPRM | VM(31) | `PrixRevient` |
| DEPVMM / DEPVCM | VM(35) / VM(36) (par unité de vente) | `PvMiniUv` / `PvConseilleUv` |
| DEMCOM | VM(44) | `FraisCommerciaux` |
| DEMFGM | VM(30) | `FraisGeneraux` |
| DEMESM, DEMRIM, DEMFFM, DEMCRM | % × VM(38) | `Escompte`, `Ristourne`, `FraisFinanciers`, `MajorationReglement` |
| DEMFSM | % × VM(38) (méthode B : 2e formule si le taux est nul) | `FraisStockage` |
| DEMFMM | RM(4) × CFMA | `Manutention` |
| DEMFAM | jamais alimenté | 0 |

- `PiedMillePlus` : détail ajouté (méthodes A / C / F et B) ; `EcriturePied.MillePlus` ; `EnregistrementDevisDb2.AppliquerAsync` : UPDATE des 13 colonnes (enregistrement, nouvelle version, hypothèse, copie, renouvellement, création).
- DEPVRM (PV remis mille plus) reste écrit par le récap (S3b-3) ; DEAVRM (PV remis mille plus en euros, SPEURO) non repris.
- Test : `MoteurDevis/MillePlusS5jTests.cs`. À vérifier : enregistrer un devis, comparer les colonnes …M de D5000F avec la colonne « Mille plus » du récap.
