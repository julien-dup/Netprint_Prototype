# Lot S3b-2 : onglet En-tête (livré, à compiler) — 05/11/2026

Suite de `compte-rendu-saisie-devis.md` (section 16). Essais S3b-1c concluants (compilation, `AdressesLivraisonTests`, `CalculPortDb2Tests`, essais 15452 et copie), pas encore commités.

## Analyse DEV100 (écran 1 DEV10001, SPPROD, SPCHCO, FPIED)
- **Écran 0** (catégorie, sous-catégorie, chemin de façonnage) : protégé en modification (*IN93) → affichés seulement.
- **Zones de l'écran 1** (D5000F) : désignations DEDES1/2, date de demande DEDDEM, quantité juste DEOPT1, étude DEETUD, interlocuteur DECONT, norme DENORM, réf. imprimé DERFIM, adresse d'offre DENAEO, représentant DEREPR + commission DETXRP, fabricant DEINAT, format fini DELRFF/DEHAFF/DE3CFF + code hauteur DECODH, format ouvert DELRFA/DEHAFA, cahiers/feuillets DENCAH/DENCAR, liasses par carnet DELIPC, exemplaire ou pli DEPPLI/DEPLI, CAROLL DECAGL/DECAGD/DECADL/DECADD, gâche DETXGA, sens d'enroulement DEOPT3.
- **Affichage selon le type de produit** (AA0002, SPPROD) : ONEXPL, ONCODH, ONNCAH, ONNCAR, ONGACH, ONCARO, ONNLC, et dans TPOPT1 : format ouvert, sens, 3e côté ; TPPROD (7e car.) = '7' : pas de contrôle du nombre d'éléments.
- **Contrôles** (dans l'ordre de DEV100) : 528 quantité, 1005 désignation, 60 quantité juste O/N, 2500 étude (inconnue, en dossier ou soldée — toujours contrôlée, comme DEV100), 2 date, 2405 norme (NOR010F), 535 commission sans représentant, 1085 représentant inconnu ou inactif (B000L1), 520 fabricant (AI00L2 : ACFAB = 'O'), 525/526 format fini, 527 code hauteur, 570/571 format ouvert, 52 gâche, 541 cahiers, 530/531 pli, 1559 liasses, 543/546 CAROLL, 071 enroulement 1 à 8, 0007 adresse d'offre (carnet du client).
- **Nombre d'éléments** (contrôle de groupe de l'écran 4) : éléments saisis = cahiers + feuillets (× liasses si > 1) ; 1680 (trop, sauf type de produit 3), 1681 (pas assez) ; **F19 force le contrôle**. Dans DEV100, augmenter le nombre de cahiers ajoute des éléments **vides à saisir** (papier, machine, rubriques) : leur création viendra avec le lot S3c ; d'ici là, la case « Forcer » joue le rôle de F19.
- **Commission du pied** (FPIED, méthodes A et F) : W5TCO = ICOEF / 100 (tronqué à 4 déc.) × DETXRP (arrondi à 4 déc.), DETCO = W5TCO × 100. Le prototype garde DETCO enregistré tant que représentant et taux ne changent pas ; sinon recalcul avec le coefficient du nouveau représentant.
- **Copie** (SPCHCO puis écran 0) : représentant et taux de la fiche client (CREPRE, CTXCO ; prospect : DREPR), taux du représentant (ITXCOM) si nul en méthode A ou F ; fabricant = initiales du profil si SOP13 = 2 ou 3, sinon CINAT / DINAT ; interlocuteur = premier contact « envoi d'offre par défaut » (PRT051, CNOFFRED = 'O'), sinon celui du devis source ; adresse d'offre à 0 ; quantité juste = CDOPT4 du client.

## Décisions de Julien (05/11/2026)
- Cahiers / feuillets **modifiables** (contrôle 1680 / 1681, forçage F19 ; création d'éléments au lot S3c).
- Code hauteur en pouces : saisissable, mais **enregistrement bloqué** (pouces non portés dans le moteur).
- Copie : valeurs par défaut du client **comme DEV100**.
- Étude : contrôlée **toujours**, comme DEV100.

## Livré
- `Moteur/EnteteDevis.cs` : `EtatEntete` (zones, application au modèle, différences, zones lues par les précalculs), contrôles, commission du pied, valeurs par défaut d'une copie.
- Référentiel : représentants actifs, fabricants, normes ; drapeaux du type de produit ONEXPL, ONCARO, ONNLC, TPLBNL, TPPROD.
- Chargement : DECAGD, DECADD, DENAEO ; fiche client / prospect ; interlocuteurs (PRT051) ; initiales du profil (AI00F) ; étude (ETU010E).
- Session : zones d'origine, compteur de modifications, contrôles (raison de non-enregistrement), commission recalculée dans le pied, précalculs de tous les éléments refaits quand le format fini, les cahiers, feuillets ou liasses changent, annulation, forçage du nombre d'éléments.
- Enregistrement : UPDATE de D5000F (zones de l'écran 1 et DETCO), aussi pour une nouvelle version et une copie ; empreinte élargie à ces colonnes et aux conditions de livraison.
- Page : onglet **En-tête** (ouvert par défaut, comme l'écran 1), listes représentants / fabricants / normes / adresses d'offre, suggestions d'interlocuteurs, valeurs modifiées surlignées, erreurs.
- Tests `EnteteDevisTests`.

## Essais à faire
1. Compilation, tests `EnteteDevisTests` (et non-régression `AdressesLivraisonTests`, `CalculPortDb2Tests`).
2. Ouvrir un devis : onglet En-tête, aucune erreur sur un devis enregistré par DEV100 (sinon me donner le message : référentiel ou contrôle à revoir).
3. Modifier désignation, interlocuteur, norme : enregistrer, rouvrir, vérifier dans DEV100.
4. Changer le format fini ou la gâche : le prix bouge ; changer le représentant : la commission du pied change.
5. Copie : représentant, fabricant, interlocuteur repris du client.
