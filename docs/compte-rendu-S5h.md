# Lot S5h — tableaux de calcul des lignes (TABMAC, « multi-cadence »)

Le moteur repris de Devis2017 ne lisait que les tableaux de la référence exacte, plus un mélange de tableaux génériques (QTE, CAD, DIV, ***) appliqués sans distinction. DEV100 inclut `NP11/TABMAC.rpgle` (674 lignes : TABMAC, SPLETC, SPRCHR), appelé à la valorisation de chaque ligne (DEV100 l. 8633).

## Ce que fait TABMAC
- Règle avec recherche en tableaux (CCTAB = 'O') : tous les tableaux H000F de la référence de la ligne (clé RSOC + RREF + RREGLE + TMSEQ).
- Aucun et ligne opération (CCOMS = 'O') : tableaux de la section **CAD** (cadence), **RED, R01 à R05** (réduction en % dans le nombre : cadence × (100 − n) / 100), **SEU** (cadence × n / 100), la plus petite des deux ; **LIM** (limite, la plus petite) ; cadence d'origine si 0 ; **DIV**, **QTE** (valeur gardée si 0) ; puis le premier tableau générique `*** + opération`, sinon `section + ***`.
- SPLETC : abscisse (sauf tableau spécial) et ordonnée selon TMRCHX / TMRCHY (`=`, `>` = première ≥, `<`) ; **ordonnée `<` = dernière strictement inférieure** (Devis2017 prenait la première supérieure) ; tableau spécial : la ligne d'ordonnée porte cadence, quantité, temps, nombre, diviseur (TMCAD… = 'O') ; recherche en erreur : 1, écrit seulement si la zone vaut 0 ; résultats F / P = prix (matière, sous-traitance).
- Hypothèse automatique sans recalcul des cadences (cRecCad = 'N', lot S5g) : tableaux de cadence ignorés, cadence d'origine.

## Portage
- `Moteur/TableauxMachine.cs` : `ValeursTableau`, `RangAbscisse`, `RangOrdonnee`, `Lire` (SPLETC), `Enchainer` (chaîne CAD → QTE), tailles des zones (TNCAD 6,0, TNNBR 3,0, TNTPU 4,2, TNQT 11,3, DDDIV 8,0, prix 7,2).
- `MoteurDevis.TraitementTableaux` réécrit ; `CadencesFigees` ; `RecalculerCadence` = CALCAD seul (le tableau CAD est lu à la valorisation).
- `TableauCalcul` : `Sequence` (TMSEQ), `ResultatCadence` … `ResultatDiviseur` (TMCAD … TMDIV) ; chargement trié par TMSEQ ; `ReferentielDevis.TableauxCalculDe` / `PremierTableauCalcul`.
- `CalculDevis.Executer(…, cadencesFigees)` ; la saisie le passe en hypothèse automatique sans recalcul des cadences.

## Décisions et écarts (06/11/2026)
- Port complet, y compris l'ordonnée `<` du RPG : **des montants de devis existants peuvent changer** (tableaux à ordonnée `<`, tableaux spéciaux, chaîne RED / SEU / LIM).
- Réductions à partir de la cadence d'avant tableaux (`LigneFabrication.CadenceAvantTableaux` / `CadenceApresTableaux`, non enregistrées) : la saisie recalcule à chaque modification, sans cumul ; un devis chargé subit un passage, comme une valorisation DEV100.
- Repris tel quel : le nombre de R05 s'applique comme seuil si SEU est absent.
- Non repris : mode « ligne forcée » (TNMDIF = '*' : tableau relu seulement si un critère a changé). Les tableaux de gâche (SPGAcetape) gardent la lecture Devis2017.

## Tests
`tests/NetPrint.Modules.Ventes.Tests/MoteurDevis/TableauxMachineS5hTests.cs`. À vérifier sur la base : recalcul à blanc (golden master) avant / après sur des devis avec tableaux.
