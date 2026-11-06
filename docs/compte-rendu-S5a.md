# Compte rendu — lot S5a : création d'un devis et élément vierge

Branche `ventes/saisie-devis-s5` (06/11/2026). Décisions de Julien : S5a = élément vierge + devis vierge (renouvellement,
réactualisation, modèle en S5b) ; client **et** prospect ; valeurs par défaut de la fiche client et du type de produit ;
n° attribué **à l'enregistrement** (comme la copie : abandon = aucun n° consommé).

## RPG porté
- **Écran 0** (DEV100 3222–3530) : date du devis, catégorie, sous-catégorie ; contrôles SPCLI / SPCAT / SPPROD dans
  l'ordre : client inexistant (3), prospect inexistant ou supprimé (4), client clôturé (74), qualité client 3 / 4 (66),
  prospect qualité 3 (70), catégorie (5), sous-catégorie (6), type de produit AA0002 (46). Qualité 2 (15, 69) :
  **avertissement** (DEV100 : F19 pour passer) → confirmation dans la fenêtre.
- **SPCRED** (10651) : hypothèse 1, version 0, date du jour (modifiable), E1OPT1 / E2OPT2 à N, n° SPATTR (getnum
  'ND' / 'DT') pris à l'enregistrement (`NumeroSuivantAsync`, déjà utilisé par la copie).
- **SPPROD** (*IN21) : DEPPLI, DECODH, DENCAH, DENCAR, DEPLI, DECAGL / DECAGD, DECADL / DECADD, DELIPC, DEEMBP, DEUNIT,
  DEQTBM depuis AA0002 (type de produit de la catégorie, sinon catégorie à blanc).
- **Conditions de livraison** (bloc « client changé » de l'écran 0, qui l'emporte sur SPPROD) : client : DECLAL = CMODTR
  sinon VDCLAL, DETRS = VDTRS sinon CTRANS, enlèvement E → ni port, ni transporteur, ni lieu, ni type d'adresse ;
  type d'adresse vide et à livrer → F, 1 lieu, 1 fraction, port franco. Prospect : VDCLAL, DTRANS sinon VDTRS, sans
  ajustement. Devis type : rien.
- **Monnaie** DEMON : CMON du client, sinon SMON de la société (prospect, devis type).
- Représentant, taux, fabricant (SOP13), interlocuteur « offre par défaut », quantité juste : `EnteteDevis.DefautsCopie`
  (déjà porté pour la copie, même logique que l'écran 0).
- **SPRECA** (9861) : taux du pied d'un nouveau devis, recalculés à chaque calcul : stockage et frais financiers
  ((fractions − 1) × mois × CFRSTO / CFRFIN / 2, zones 4,2), ristourne et escompte du client, majoration des conditions
  de règlement TFM(8 / 9 / 10) selon CNBJOU / CJOULE (prospect : DNBJOU / DJOULE, sans ristourne ni escompte), frais
  administratifs CFAD, manutention CFMA, commission W5TCO × 100 ; DETFG, DETMGM, DETMGC, honoraires à 0. Écrits dans
  D5000F à la création (DETCO … DEMTHO).
- **SPAVDF** (6476) + **F6** de l'écran 4 : élément vierge : DDFOND, DDDOUG, DDSENS, DDTFON, DDPROV, DDFOUB, DDTDG, DDFFXX,
  DDVIR = N, DDCON = 1, DDPAGE = VANBPA, DDPLI = VATYPL ; au moment de l'ajout : DDIDEM = VAIDEM (si > 0 et VDIDEM ≠ O)
  sinon liasses par carnet de l'en-tête, bandes CAROLL de l'en-tête ; imposition « 4 » (TPOPT1) : format de tirage =
  format fini de l'en-tête (Z-ADD 6,2 → 4,0), 1 pose.
- **SPSOR** : D5000F, D50002 (texte technique vide), D50009 (coefficients DEV042 de la catégorie, sinon « ** », sinon
  zéro), puis tout le reste par l'écriture existante ; prospect : AX00F.DNBDEV + 1.

## Conception
- **Ligne virtuelle** (`Donnees/LigneVirtuelleDb2.cs`) : `(SELECT CAST(? AS type) AS col, … FROM SYSIBM.SYSDUMMY1)`
  avec toutes les colonnes de la table (QSYS2.SYSCOLUMNS), à blanc / zéro sauf celles fournies. Elle remplace
  `D5000F a` (en-tête du nouveau devis) ou `D60001 a` (élément vierge) dans les requêtes de chargement existantes :
  aucun code de lecture dupliqué, jointures comprises (fiche client, catégorie, représentant, transporteur).
- `ChargementDevisDb2.Charger(…, creation)` : clé provisoire 0/0/0 (hypothèse 0 : n'existe jamais), `Taux` null.
  Tous les devis chargent aussi `DefautsTypeProduit` et `ElementVierge` (n° 0, hors du devis).
- Session en `ModeSaisie.Creation` : un élément vierge à l'ouverture ; `AjouterElement()` (aussi en modification,
  nouvelle version, copie, hypothèse) ; un élément vierge est une « copie de source 0 » : `ElementCopie.Vierge` porte ses
  colonnes SPAVDF, `CopierElementAsync` insère alors la ligne D60001 (clé + ces colonnes), puis l'écriture habituelle
  (zones, papier, machine, imposition, lignes réécrites, étapes, texte) la complète.
- Machine non saisie (élément vierge ; DEV100 ne contrôle pas une machine à blanc) : `machineImpression` = null au lieu de
  l'objet « Non trouvée » (plus d'anomalie « Machine  non trouvée » dans le référentiel).

## Fichiers
- Nouveaux : `Moteur/CreationDevis.cs` (DemandeCreation, DonneesCreation, TiersCreation, DefautsTypeProduit,
  ParametresTauxPied ; Controler, Entete, Livraison, Element, Ajout, Colonnes, TauxPied), `Donnees/LigneVirtuelleDb2.cs`,
  `Ecrans/Devis/FenetreNouveauDevis.razor` (écran 0), tests `MoteurDevis/CreationDevisS5aTests.cs`.
- `ChargementDevisDb2` : `Charger(…, creation)`, `LireCreation`, `LireDefautsTypeProduit`, `ChargerElementVierge`,
  `RequeteEntete(source)`, `RequeteElements(source)`, machine à blanc.
- `DevisCharge` : `DefautsTypeProduit`, `ElementVierge`.
- `SaisieDevisService` : `ControlerCreationAsync`, `OuvrirCreationAsync`, enregistrement → `CreerNouveauAsync` ;
  session : `ModeSaisie.Creation`, `AjouterElement`, `EstVierge`, `ElementsAjoutes`, taux du pied SPRECA,
  `TiersCreation`, `ValeursCreation` ; Annuler garde les éléments vierges d'un nouveau devis.
- `EnregistrementDevisDb2` : `ElementCopie.Vierge`, élément vierge inséré, `EcritureDevis.TauxPied` (2 ter bis).
- `CreationDevisDb2.CreerNouveauAsync`.
- Écrans : bouton « ＋ Nouveau devis » de la consultation → `FenetreNouveauDevis` → `/ventes/devis/nouveau?type=&gen=&cli=
  &prosp=&cat=&scat=&date=` (PageSaisieDevis, bouton « 💾 Créer le devis ») ; onglet Éléments : « ＋ Ajouter un élément ».

## Écarts / points à arbitrer
- Chemin de façonnage DECHEF (écran 0, contrôle 78) non saisi à la création (reste modifiable plus tard ? non porté).
- Enseigne (*IN49, PENSEI → E2ENS) non portée.
- Représentant imposé (profil représentant) : non contrôlé à la création.
- Qualité 2 : avertissement confirmé dans la fenêtre (DEV100 : F19).
- Devis type : quantité juste reprise d'aucun client (vide → contrôle 60, comme DEV100).
- Le nombre d'éléments de l'en-tête (cahiers + carbones, défauts AA0002) déclenche 1680 / 1681 tant que les éléments ne
  sont pas ajoutés (ou F19 « forcer »), comme DEV100.
- Élément sans papier ni machine : le calcul et l'imposition signalent ce qui manque ; l'enregistrement est refusé tant
  que l'élément est en erreur.
