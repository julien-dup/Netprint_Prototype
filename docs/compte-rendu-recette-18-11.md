# Compte rendu — retours de Dennis du 18/11 (12 h 19), points 2, 3 et 4

Mail « Analyse devis "Portail Netprint" » du 18/11 12 h 19 (transféré par Julien), comparaison avec l'ancien client
NETPRINT A. Points traités le 18/11 (sur la branche `ventes/sous-traitance-devis`, avec le lot sous-traitance) :

## 4. Pré-presse en premier (onglet Fabrication)
Sélecteur des éléments de l'onglet Fabrication : pré-presse (31), puis éléments 1 à n, puis façonnage (32), comme les
lignes P puis F de la description des éléments. `PageSaisieDevis.ElementsSelecteur`.

## 2. « Coupé en »
C'est E9NBFT de DEV100 (écran 4, DDNBFT) : feuilles au format de tirage dans une feuille de papier (refente). La zone
existait sous le libellé « Feuilles au format de tirage » dans le cadre Imposition ; elle passe dans le cadre
Impression sous le libellé « Coupé en ». Calcul déjà conforme à DEV100 (`ImpositionDevis`) : calculée par l'imposition
si elle vaut 0, gardée si saisie (forçage) ; toujours calculée et non saisissable si le type de produit calcule
l'imposition (oCalcImpo = '1', *IN16, DSPATR(PR) dans DEV100FM) : affichée en lecture dans ce cas.

## 3. « Provenance » du papier
E9PROV de DEV100 (DDPROV) : liste fixe (DDVLLSR, liste 60) N fournisseur, S stock, F fabrication spéciale, C fourni par
le client ; contrôle 566 (autre valeur refusée), à blanc pour un élément sans papier. Effets déjà portés : C = papier
non valorisé, S / C = frais généraux papier (`BaseFraisGenerauxPapier`), F = recherche du papier de l'imposition.
- Saisie : liste dans le cadre Papier de l'écran Éléments (`SessionSaisieDevis.ChangerProvenance` : support et élément,
  nouveau calcul) ; valeur d'origine signalée.
- Écriture : `EcritureElement.Provenance` → `UPDATE D60001 SET DDPROV`, si changée (ou copie, sauf à blanc) ; DDPROV
  ajoutée aux colonnes de l'empreinte (contrôle des accès concurrents).
- `ImpositionDevis.Zones` : provenance du support, sinon celle de l'élément si celle du support est à blanc (avant :
  seulement si nulle) ; `ImpositionDevis.Appliquer` la reporte (restaurée à l'abandon).
- Tests : `MoteurDevis/ProvenancePapierTests.cs`. `colonnes.js` régénéré (DDPROV, 277 colonnes).

## Restent du mail
1. Consultation du stock et des prix du papier depuis la fiche (prix de la fiche ou prix moyen du stock) : à étudier.
5. Sous-traitance : `docs/compte-rendu-sous-traitance.md` ; l'ancien écran « Ajouter » permet aussi les lignes matière
   et opération et propose des raccourcis de règle (Fixe, Tours/Feuille, Exemplaires) : extension à décider.
