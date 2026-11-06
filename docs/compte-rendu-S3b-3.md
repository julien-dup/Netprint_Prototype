# Lot S3b-3 : récap, prix remis et hypothèses (livré, à compiler) — 05/11/2026

Suite de `compte-rendu-S3b-2.md`. S3b-1c et S3b-2 testés par Julien, toujours non commités.

## Analyse DEV100
- **Récap** : écran DEV10016 en méthodes A et F (DEV10015 en méthode B, ECR13C). Lignes PRA, frais généraux, majorations, frais commerciaux, prix de revient, PV mini, PV conseillé, PV remis ; colonnes pour la quantité, par unité de vente, mille plus. Zones saisies : unité de vente E2UNIT, monnaie E1MON, date du prix F5DATP, PV remis F5PVR (par unité) et F5PVRM (mille plus), observation prix F5OBSP.
- **Contrôles** : SPAUV (table 'UV', diviseur TNUM, 999999999 = forfait) → 746 si l'unité est inconnue ; date (PRTDAT) → 2 ; PV saisi sans date → 45 (la date du jour est proposée quand elle est vide, ECR13).
- **REC400** : PV remis pour la quantité = F5PVR × quantité / diviseur (tronqué à 2 déc.) ; forfait : F5PVR.
- **F9** : PV remis nul → date remise à zéro. En méthode A, le PV remis ne change pas le pied (seule la méthode B relance SPRECA). REC300 (commission réelle) n'est jamais appelé.
- **F5COEF** (PV remis total / PRA total V(45)) n'existe qu'en méthode B (V(45) n'est calculé qu'en méthode B).
- **D5000F** : DEPVR = PV remis par unité de vente, DEPVRM = mille plus (les montants « …M » sont des mille plus, pas une autre monnaie).
- **Hypothèse manuelle** (SPCHHY, option HY) : refus si l'hypothèse 9 existe, n° = dernière hypothèse de la version + 1 ; date du devis = aujourd'hui, PV remis, mille plus, date du prix, DETAG et coefficient remis à zéro.
- **Hypothèses automatiques** (F20 de l'écran 1, fenêtre DEV10022, SPHypos) : 5 quantités, « recalcul des cadences O/N », % de gâche variable par quantité ; contrôles : quantités en double (853), % de gâche sans quantité. Après l'enregistrement (SPSOR), DEV100 se relance pour chaque quantité avec l'option HA : SPCHHY avec HypoAuto = 'O' (quantité, gâche si saisie et si le devis en a une), calcul sans écran, enregistrement. Sans recalcul des cadences, la rubrique d'impression n'est pas reconstituée (SPMODR, IMPIMP).
- ⚠ L'index de la reprise était faux : **SPHYPO (l. 17726) concerne les hypothèses d'imposition (poses)**, pas les hypothèses de quantité (SPHypos l. 19633, SPCHHY l. 10914, boucle HA l. 5874).

## Décisions de Julien (05/11/2026)
- Récap : colonnes quantité et unité de vente seulement ; DEPVRM saisissable tel quel ; mille plus du pied reporté.
- Coefficient affiché ; F17 (coefficients par poste, SPKOEF) et F14 (coefficients de la catégorie) reportés.
- Hypothèse manuelle + hypothèses automatiques **sans** recalcul des cadences (option grisée).
- Accès comme DEV100 : manuelle depuis la liste (fenêtre Saisie, carte « Nouvelle hypothèse »), automatiques depuis la saisie (onglet En-tête), créées après l'enregistrement.

## Livré
- `Moteur/RecapDevis.cs` : `EtatRecap` (zones, application, différences, remise à zéro), REC400 et calcul inverse, coefficient, contrôles, règle de F9, contrôles et liste des hypothèses automatiques.
- Modèle : `PVRemisMillePlus` (DEPVRM), chargé.
- Session : origine du récap, PV remis remis à zéro en nouvelle version / hypothèse / copie, compteur de modifications, annulation, erreurs du récap et des hypothèses (raison de non-enregistrement), quantités et gâches des hypothèses automatiques, préparation d'une hypothèse automatique.
- Enregistrement : UPDATE de DEUNIT, DEPVR, DEPVRM, DEDTPA / M / J, DEOBSP ; empreinte élargie à ces colonnes.
- Création : `TypeCreation` (version, hypothèse, copie) ; hypothèse = même version, dernière + 1, seules les tables avec RHYPO recopiées (D50005 et D50009 sont de niveau version) ; nettoyage sans transaction limité aux tables de l'hypothèse.
- Service : mode `Hypothese` (refus si en commande ou si 9 hypothèses), `CreerHypothesesAutoAsync` (une hypothèse par quantité à partir de celle qui vient d'être enregistrée ; les créées sont gardées si une suivante échoue).
- Page : onglet **Récap** (pied, unité de vente, date, PV remis par unité ou pour la quantité, mille plus, observation, coefficient) ; bloc **Hypothèses automatiques** dans l'onglet En-tête ; mode `?mode=hypothese` ; notifications par hypothèse créée.
- Fenêtre Saisie : carte « Nouvelle hypothèse ».
- Tests `RecapDevisTests`.

## Écarts connus
- Coefficient : PV remis total / **prix de revient** (indicatif) au lieu de PV / PRA total de la méthode B.
- Saisie du total (absente de DEV100) : PV par unité = total × diviseur / quantité, arrondi au centime (le total recalculé peut différer d'un centime).
- Date vide avec un PV : date du jour à l'enregistrement (au lieu d'afficher la date du jour, puis 45 si l'utilisateur l'efface).
- Monnaie (E1MON) non affichée : euro.
- Hypothèse automatique : une livraison unique suit la nouvelle quantité ; avec plusieurs livraisons, l'hypothèse n'est pas créée (572 : répartition à refaire en manuel).

## Essais à faire
1. Compilation, tests `RecapDevisTests` (et `EnteteDevisTests`, `AdressesLivraisonTests`).
2. Ouvrir un devis enregistré par DEV100 : onglet Récap, unité, PV remis et date identiques à DEV100 ; « Aucune modification ».
3. Saisir un PV remis (par unité puis par total), une observation : enregistrer, vérifier dans DEV100 (écran du pied).
4. Changer l'unité de vente : PV mini et conseillé par unité changent.
5. Fiche du devis → Saisie → « Nouvelle hypothèse » : n° proposé, PV remis vide ; changer la quantité, créer ; vérifier dans DEV100.
6. Onglet En-tête : 2 quantités (une avec % de gâche), enregistrer : 2 hypothèses créées, quantités et gâche correctes ; quantités en double → 853.
