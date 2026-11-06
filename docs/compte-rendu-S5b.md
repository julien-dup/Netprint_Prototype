# Compte rendu — lot S5b : renouvellement, réactualisation, création depuis un modèle (06/11/2026)

Branche `ventes/saisie-devis-s5b` (à partir de `main` après la PR #17).

## Décisions de Julien
- Les trois points dans le même lot.
- Prix du papier « du jour » relu comme DEV100 ; taux horaires actuels imposés dans les modes qui créent ou recalculent.
- Renouvellement lancé depuis la carte « Renouveler » de l'appli Devis, sur un devis en commande (dossier retrouvé seul).
- Modèle choisi dans « ＋ Nouveau devis » (origine « À partir d'un modèle », recherche MOD010).

## Ce que fait DEV100 (relu dans DEV100.rpgle)
- **Aiguillage** (3167–3182) : `7` → SPCHGD avec *IN29 (réactualisation) ; `RN` → SPRNVL (*IN28) ; `CM` → SPCREmod (*IN10).
- **SPRNVL** (11607) : SPCHGD, puis E2DOSP / E2CLEP / E2MODP = dossier, clé, modèle reçus (CDOSS, CDCLE, CMODEL), nouveau n°
  (SPATTR), DETAG à blanc, représentant et commission à 0, hypothèse 1, date du jour, fabricant (EEINAT) et monnaie
  (E1MON) à blanc ; l'écran 0 les reprend de la fiche (CREPRE / CTXCO, CINAT ou profil si SOP13 = 2 ou 3, CMON ou SMON).
  Livraisons gardées ; SMODIF = 'O' (port recalculé, 4062).
- **Réactualisation** : SPCHGD sur le devis lui-même ; refusée si DETAG = '*' (RETLST 4, sauf CFORCE) ; écrit en place.
- **Prix du papier** (11344) : TFP à '0' en copie (25), renouvellement (28), réactualisation (29) ; **pas en version**
  (ligne *IN27 en commentaire : « en version on conserve les prix de papiers ») ni en hypothèse. SPRPAP (6660) : papier
  codé (≠ 999999), ni « * » ni fourni par le client : prix à zéro puis relus dans B7000 (FFRN1, FUA1, FDA1, FPA1, FCO1,
  FCON1, FLI1, FSSTOK) ; fiche absente : HSTK = 'N', prix nuls.
- **Taux horaires** (11578) : TDF / TVD à '0' (SPDFAB) en copie, hypothèse, version, renouvellement, réactualisation.
- **SPCREmod** (10690) : voir l'en-tête de `Moteur/ModeleDevis.cs`.

## Réalisation
- `Moteur/ModeleDevis.cs` (nouveau) : `ModeleDevis`, `ElementModele`, `OutilModele`, `CreationModele` (Controler,
  Demande, Entete, Element, Colonnes).
- `Moteur/PapierMachineDevis.cs` : `PrixDuJour` (SPRPAP avec TFP à '0').
- `Moteur/CreationDevis.cs` : `DemandeCreation.Modele`.
- `Donnees/ChargementDevisDb2.cs` : `LirePapiersParCode` (B7000F par RPAPIE), `LireModele` (MOD010 premier indice,
  MOD020 < 31, FOU001P par ONOUT).
- `Donnees/CreationDevisDb2.cs` : `TypeCreation.Renouvellement`, `DossierCommande`, `DossierAsync` (AB001 : RDOSS,
  CCDCLE, CCMODL par CCDEV / CCVERS / CCHYP), remises DEDOSP / DECLEP / DEMODP / DEMON ; livraisons recopiées comme une
  version ; AX00F.DNBDEV + 1 pour un prospect.
- `Donnees/EnregistrementDevisDb2.cs` : élément vierge avec outil → ligne D6001C (DDNOUT).
- `Services/SaisieDevisService.cs` : modes `Renouvellement` et `Reactualisation` ; réactualisation verrouillée et
  enregistrée en place ; `ActualiserPrixPapier` (copie, renouvellement, réactualisation : une modification de la saisie,
  écrite à l'enregistrement) ; `TauxActuels` coché d'office en copie, version, hypothèse, renouvellement, réactualisation ;
  renouvellement : reprises de la fiche client (DefautsCopie), PV remis à zéro, port recalculé ; `AppliquerModele`.
- Écrans : cartes « Renouveler » / « Réactualiser » (FenetreSaisie), titres, badge et boutons (PageSaisieDevis, paramètres
  `mode=renouvellement|reactualisation`, `modele=`), origine « À partir d'un modèle » (FenetreNouveauDevis), liste de
  choix `ListeChoix.Modele` (Noyau).
- Tests : `CreationDevisS5bTests.cs` (prix du jour, outil et troncatures, contrôles, en-tête).

## Valeurs des tests (à la main)
- Outil 3 × 4, laize utile 310, pas 101,600, bord 8 : poses 12, laize 310 + 8 + 8 = 326, hauteur 406,4 → 406.
- Outil 40 × 30, laize 9995, pas 400,500, bord 5 : poses 1200 → 200 (3,0) ; 9995 + 5 = 10000 → 0, + 5 = 5 (4,0) ;
  12015 → 2015 (4,0).

## Écarts / à vérifier à l'essai
- Modèle inexistant : message (DEV100 enchaîne sur une création vierge).
- Renouvellement : l'affichage des infos de la fabrication précédente (AB0019R2) n'est pas porté.
- Version : comportement inchangé pour le papier (conforme au RPG), mais les taux horaires actuels sont désormais cochés
  d'office (comme les copies et hypothèses, hypothèses automatiques comprises) ; décochable.
- Prix du jour : affichés comme modifications (Annuler revient aux prix enregistrés).
- Modèle : M2SENS, M2PLI, M2IDEM, outils supplémentaires, machines 2 à 4, libellés couleur et épaisseur non repris (SPCREmod
  ne les reprend pas non plus) ; machine refusée par le contrôle : élément gardé sans elle (message).
