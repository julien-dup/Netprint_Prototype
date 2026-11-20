# Compte rendu — retours de Dennis du 19/11 (recette de la saisie des devis)

Deux mails de Dennis Torgue du 19/11, transférés par Julien : « Devis Portail Netprint » (10 h 58) et « DEVIS PORTAIL
NETPRINT » (11 h 57). Essais sur la VM, société 29 (GRAPHIDECOR), devis 07426/0/1 et 07427/0/1 (client 411029 HERMES
SELLIER, catégorie 01 BOITE A COUVERCLE, sous-catégorie 03 Avec mousse). Le 07427 est la reprise dans le prototype du
devis 07424 de l'ancien NetPrint, qui sert de référence.

**État : les cinq points sont traités le 19/11 sur la branche `ventes/offre-recharger-chapitre` (à compiler et à essayer).**
Suivi dans le [reste à faire des Ventes](suivi-prod/a-faire/ventes.md) § 1.11. Tests : `MoteurDevis/RecetteDennis1911Tests.cs`.

## 1. Façonnage : il manque « Cadence chaîne » et « Emballage par » (cause des résultats à 0)
- Constat : dans l'onglet Fabrication, élément Façonnage, toutes les opérations des rubriques 227 HABILLAG.MAIN,
  228 MONTAGE MAIN, 230 FERMETURE/EMB, 243 MEP MOUSSE et 244 COLLAG MOUSSE ont une base et un résultat à 0,000 et
  une valeur à 0,00 (dans le 07427, la caisse et la palette de la rubrique 210 aussi).
- Ancien NetPrint : l'écran « Tableau de rubriques élément – FAÇONNAGE » porte en tête deux zones,
  **cadence chaîne (nb cents/h)** (1 dans le 07424) et **Emballage par** (90), en plus du poids total.
  Selon Dennis, c'est leur absence qui empêche le calcul.
- DEV100 : ce sont deux zones de l'**en-tête** (D5000F), affichées sur le tableau des rubriques du façonnage
  (DEV100FM, DEV100C6, indicateur 38) : **DENRCA** (E1NRCA, 2 chiffres ; libellé variable TPLBCA du type de produit,
  « cadence chaine (nb cents/h) » chez GRAPHIDECOR ; masquée si AA0002.ONNCAS = N, *IN88) et **DEEMBP** (E1EMBP,
  8 chiffres ; valeur par défaut VDEMB à la création). Contrôle 54 : DENRCA obligatoire à la validation du façonnage
  (l. 7514-7520).
- Le moteur les lisait déjà : critère **CA** des tableaux de calcul et précalculs **NCA / NCC** (DENRCA), critère **UC**
  et base « unités de conditionnement » CCCOND (DEEMBP, l. 12621-12628). Il manquait leur saisie et leur écriture :
  un devis créé dans le prototype les laissait à 0, d'où les cadences et les bases à 0.
- Fait :
  - onglet Fabrication, Façonnage : les deux zones sous la barre de boutons (libellé du type de produit), plus le
    poids total ; une modification relance le calcul (précalculs de tous les éléments si DENRCA change) ;
  - `EtatEntete.CahiersAssembler` / `EmballagePar` ; contrôle 54 dans les erreurs de l'en-tête quand le devis a un
    façonnage avec au moins une rubrique (enregistrement refusé tant que la zone est à 0) ;
  - écriture : `UPDATE D5000F SET … DENRCA = ?, DEEMBP = ?` avec les autres zones de l'en-tête ; colonnes ajoutées à
    l'empreinte ; type de produit : ONNCAS et TPLBCA lus ; `colonnes.js` régénéré (279 colonnes).
- Essai de Dennis (19/11, 16 h) : matières justes, **opérations toujours à 0** (aussi sur le 07424 ouvert dans le
  prototype). Cause : la règle 03 (société 29) est en base « exemplaires » (CCQTEX) et proportionnelle au nombre
  d'éléments identiques (CCFFM) ; SPPROP multiplie alors la base par E4IDEM. DEV100 met E4IDEM à **1** pour la
  pré-presse et le façonnage (l. 5120 et 5323) ; le prototype créait ces pseudo-éléments avec 0. Corrigé dans le
  constructeur de `ElementDevis` (31 / 32) ; le critère « ID » des tableaux vaut aussi 1 pour eux, comme DEV100.
- À vérifier par Dennis : 07427 (1 et 90) et 07424, comparés à l'ancien NetPrint.

## 2. Pas d'alerte quand le papier n'est pas à la norme du devis (FSC)
- Constat : le devis est à la norme FSC ; choisir un papier ou un carton non FSC ne déclenche aucun message.
- Ancien NetPrint : « Erreur 2407 : Le papier utilisé n'est pas à la norme du devis » à la validation de l'élément.
- DEV100 (SPCTR4, l. 13605-13620 et 13704-13716) : norme du devis (DENORM) non vide et différente de la norme de la
  sous-sorte du papier (AE0004.TNORM), sauf sous-sorte « ignorer la norme » (TIGNOR = O). C'est un avertissement :
  affiché une fois, la validation suivante passe.
- Fait : avertissement « le papier utilisé n'est pas à la norme du devis (FSC) (2407) » dans le cadre Papier de
  l'élément et dans la liste des anomalies en bas de page ; il ne bloque pas l'enregistrement. Sous-sortes : TNORM et
  TIGNOR lus (`SousSorte.CodeNorme`, `IgnorerNorme`) ; `SessionSaisieDevis.AvertissementsElements`.

## 3. Il manque l'analyse du papier
- Ancien NetPrint, écran « Détail de fabrication », cadre Papier : sorte, sous-sorte, grammage, format du papier,
  « coupé en », couleur, provenance, prix et unité, **quantité de papier** et nombre de feuilles
  (« 16 feuilles soit 16 Feuilles » pour l'élément 04 PAPIER COUVERCLE).
- Prototype : le cadre Calcul donne tours, mille plus, métrage, poids de la feuille, poids du papier de l'élément et
  papier acheté (kg), mais pas la quantité de papier en feuilles ni sa valeur.
- DEV100 (SR141F, l. 12857-12990) : tours total = utiles + gâche variable + gâche fixe ; feuilles de papier = tours
  total / « coupé en », à l'entier supérieur ; puis nombre de conditionnements (rames de 500, 1/2 rame, 1/4 rame,
  feuilles, paquets de n) à l'entier supérieur.
- Fait : `Moteur/AnalysePapier.cs`. Le 19/11, l'analyse était dans le rappel de l'onglet Fabrication ; à la demande
  de Julien (20/11), elle est devenue un cadre **« Analyse du papier »** de l'onglet Éléments, entre le cadre Papier
  et le cadre Calcul, comme l'ancien détail de fabrication : papier (sorte, sous-sorte, grammage, coloris), format et
  « coupé en », provenance (et n° du fournisseur), prix et unité, quantité ; feuilles à rouler (utiles, gâche
  variable, gâche fixe, total) avec leur poids ; « 16 feuilles de papier soit 16 feuilles » (ou rames…).
  Papier en bobine : non repris (nombre de bobines selon la perte TPPERB). Nom du fournisseur non affiché (B500F non
  lu par la saisie).

## 4. Placer « Coupé en » ailleurs
- « Coupé en » a été déplacé le 18/11 du cadre Imposition au cadre Impression ([compte rendu du 18/11](compte-rendu-recette-18-11.md), point 2).
  Dennis demande de le mettre à côté des formats (sa flèche va vers le cadre Formats, sous Tirage / Ouvert). Dans
  l'ancien écran, il est à côté du format du papier.
- Fait : « Coupé en » passe dans le cadre Formats, sous Tirage et Ouvert. À confirmer avec Dennis.

## 5. La barre de défilement horizontale de la grille de fabrication est peu accessible
- Avec « Modifier les lignes », la grille dépasse la largeur de l'écran ; la barre de défilement horizontale est en bas
  de la grille, souvent hors de l'écran.
- Fait (CSS) : la grille de fabrication est bornée à la hauteur de l'écran (`max(260px, 100vh - 560px)`) pour que sa
  barre horizontale reste visible sans faire défiler la page. Réglage à ajuster après essai sur l'écran de Dennis.
