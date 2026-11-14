# Production : dossiers de fabrication, vue d'ensemble avant de démarrer (13/11/2026)

Demande de David (13/11) : « on a presque une chaîne commerciale complète, il manque le module ordre de fabrication / dossier
de fabrication ». Cette page rassemble l'analyse des programmes du périmètre (fiches détaillées dans
[`docs/production/fiches/`](production/fiches/)), ce que le prototype a déjà, les services de l'AS400 à transformer, le
découpage proposé et les questions ouvertes.

## 1. Périmètre

Dossier de fabrication = dossier AB001 de **type 1** (fabrication client) ou **2** (fabrication pour mise en stock). Les types 3
et 4 (commandes de négoce et de produit fini) sont déjà repris (module Ventes, Commandes).

| Programme | Rôle | Statut (David, 13/11) | Fiche |
|---|---|---|---|
| DOS500S | Liste des dossiers, création, copie, renouvellement | dans le périmètre | rétro-doc existante (`D:\docs\Netprint\retrodoc-saas\fiches\DOS500S.md`) |
| DOS500 | En-tête du dossier (AB001) et recopie du détail technique | dans le périmètre | [DOS500](production/fiches/DOS500.md) |
| DOS510 | Tableau de bord du dossier : en-tête + chapitres (table DOS005) + touches | dans le périmètre | [DOS510](production/fiches/DOS510.md) |
| DOS520 | Éléments du dossier (copie de l'écran 4 de DEV100) | dans le périmètre | [DOS520](production/fiches/DOS520.md) |
| DOS530 / DOS540 / DOS550 | Matières, sous-traitances, compléments de facturation | chapitres | [DOS530](production/fiches/DOS530.md), [DOS540](production/fiches/DOS540.md), [DOS550](production/fiches/DOS550.md) |
| DOS560 / DOS596 | Texte technique, texte libre | chapitres | [DOS560](production/fiches/DOS560.md), [DOS596](production/fiches/DOS596.md) |
| DOS570 | Données de fabrication (conditionnement, zones paramétrées DOS020) | chapitre | [DOS570](production/fiches/DOS570.md) |
| EXP040 | Plan de livraison (EXP020) | chapitre | [EXP040](production/fiches/EXP040.md) |
| DOS591 | Articles à fabriquer (AB0020) et dates du BAG par article | dans le périmètre | [DOS591](production/fiches/DOS591.md) |
| DOSREP | Répartition des articles sur les planches, réservation d'emballage | chapitre (sociétés 8, 11) | [DOSREP](production/fiches/DOSREP.md) |
| DOS595 / DOSMAQ / DOSAFC | BAG, maquettes, outillage | chapitres (selon société) | [DOS595](production/fiches/DOS595.md), [DOSMAQ](production/fiches/DOSMAQ.md), [DOSAFC](production/fiches/DOSAFC.md) |
| ARC100 | ARC d'un dossier de fabrication (texte stocké et retouchable) | chapitre | [ARC100](production/fiches/ARC100.md) |
| Réservations de stock | AJ001 / AJ002, cumul AK00F.PRQRES (STOCK03) ; saisie : WinDev ReservationsStocks (remplace STO100S) | dans le périmètre (projet récupéré et documenté le 13/11) | [ReservationStocks](production/fiches/ReservationStocks.md) |
| GammeDP2 (WinDev) | Gamme opératoire Direct Planning : **toutes les sociétés utilisent Direct Planning** (produit à part) | dans le périmètre | [GammeDP2](production/fiches/GammeDP2.md) |
| HistoriqueDossiers (WinDev) | Consultation commandes et OF (trois listes, consultation d'un OF en 19 onglets), lecture seule | référence de la consultation (P1) | [HistoriqueDossiers](production/fiches/HistoriqueDossiers.md) |
| JDF100CLP | Flux PAO (fichiers JDF / XML dans des dossiers surveillés) : **presque tous les clients sont sur Hybrid** | dans le périmètre, **à discuter** (§ 4) | [JDF100CLP](production/fiches/JDF100CLP.md) |
| DOS510xx | Éditions du dossier | **hors périmètre pour l'instant**, sauf DOS514 (articles à fabriquer, commune à toutes les éditions d'OF) et DOSREPP (répartition), repris au lot P6e (David, 14/11) | — |
| DOS590 | Charge machine | **hors périmètre : plus utilisé** | [DOS590](production/fiches/DOS590.md) |
| DOS597 | Cortège (plan de pagination) | **hors périmètre : plus utilisé** | [DOS597](production/fiches/DOS597.md) |
| DOSDIR | Gamme Direct Planning, ancienne chaîne (V1) | proposé hors périmètre (GammeDP2 la remplace) | [DOSDIR](production/fiches/DOSDIR.md) |

### Chapitres par société (table DOS005, lue sur NP11F le 13/11)

Les chapitres affichés par DOS510 ne sont pas dans le code : chaque société en liste jusqu'à 15 (programme, libellé,
indicateurs PDOP / PDOA). La case 14 « Gamme opératoire » n'a pas de programme : c'est GammeDP2.

| Chapitre | 8 | 9 | 11 | 22 | 28 | 29 | 31 | 56 |
|---|---|---|---|---|---|---|---|---|
| DOS500 En-tête | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| EXP040 Plan de livraison | ✓ | ✓ | ✓ | ✓ | ✓ | | | ✓ |
| DOS520 Éléments | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOS530 Matières | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOS540 Sous-traitances | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOS570 Données de fabrication | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOS560 Texte technique | ✓ | ✓ | ✓ | ✓ | ✓ | | ✓ | ✓ |
| DOS550 Facturation | ✓ | ✓ | | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOS595 Bon à tirer | | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| ARC100 Saisie ARC | ✓ | ✓ | | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOS596 Texte libre | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| DOSREP Répartition | ✓ | | ✓ | | | | | |
| DOSMAQ Maquette | ✓ | | ✓ | ✓ | | ✓ | | |
| DOSAFC Outillage | ✓ | | ✓ | | | ✓ | | |
| DOS591 Articles à fabriquer | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| *DOS590, DOS597, DOSDIR* | *hors périmètre* | | | | | | | |

Sociétés réelles de la base de test : 9, 11, 22 (David, 13/11). Sens des indicateurs PDOP / PDOA (obligatoire ? accès
automatique ?) : à confirmer dans DOS510 avant le lot P1.

### Décision de David (13/11) : deux listes, accès direct par n°

DOS500S et le WinDev HistoriqueDossiers mélangent commandes (types 3 et 4), OF (types 1 et 2) et « commandes simples » dans une
même liste (même table AB001, même suite de n°) : habituel pour les anciens, perturbant pour les nouveaux. **Retenu** :
- **deux listes séparées** dans les menus : « Commandes » (types 3 et 4, existe déjà) et « Dossiers de fabrication »
  (types 1 et 2), chacune avec les critères et colonnes de son métier ;
- **accès direct par n°** : un n° de dossier saisi dans la recherche unique (ou dans le n° de l'une des deux listes) ouvre
  la bonne fiche, commande ou dossier de fabrication, selon le type (ce qui compte pour les anciens) ;
- liens croisés commande ↔ OF dans les deux fiches (AB0020) et, pour un client, la vue client montre les deux.

**Vocabulaire à fixer** (fiche [HistoriqueDossiers](production/fiches/HistoriqueDossiers.md)) : le WinDev appelle
« commandes simples » les dossiers de **type 1** (fabrication pour un client : quantité et prix dans l'en-tête AB001) et « OF »
les dossiers de **type 2** (fabrication pour le stock, une ligne par article AB0020) ; « Cdes PFS » = types 3 et 4. La liste
« Dossiers de fabrication » réunit les types 1 et 2 : quel libellé montrer pour chacun ? La consultation d'un OF du WinDev
(19 onglets : commandes servies, production, planning, BAG, infos techniques, support et matière, qualité, achats,
répartition, retirage, spécification, historique, outillage, livraisons, process, conditionnement, consignes, tirages,
production par élément) est la référence de la fiche du dossier en lecture (lot P1).

## 2. Ce que le prototype a déjà

| Besoin du dossier | Déjà dans le prototype | Réutilisation |
|---|---|---|
| Éléments (DOS520) : imposition, formats, pouces | Moteur du devis (`ImpositionDevis`, `FormatOuvertPli`, `PoucesDevis`) ; 47 % du code de DOS520 identique à DEV100 | **Directe** : le moteur prend ses données dans `ZonesImposition`, à alimenter depuis AB003 / AB001 |
| Tours, gâche, poids (CALNTR de DOS520) | Calcul du devis | À adapter : quantité unique du dossier (CCQTEC), gâche CCGACT, unité de stock |
| Matières, sous-traitances | Référentiel du devis (`Matiere`, `GetOperationSousTraitance`) | Directe pour les contrôles |
| Compléments de facturation (AB004) | Facturation (lecture et marque AB004), `ReglesEnPlus` (logistique) | Presque mêmes règles (écarts listés dans DOS550) |
| Texte technique (AB0011) | Saisie des commandes (NEG510) | Même saisie, sans les cases ARC / BL / facture |
| Texte libre (AB0014) | `FenetreTexteLibre`, `LigneTexteLibre`, décodeur de canevas de l'ARC | Forte ; manquent les lignes répétées par élément |
| Plan de livraison (EXP020) | Retour de BL, livraisons à effectuer, `AdressesLivraison` | Règles d'adresses identiques ; **attention** : EXP040 renumérote les lignes à chaque enregistrement alors que le retour de BL vise une ligne par son n° |
| ARC d'un dossier (ARC100) | `EditionArcService` (ARC calculé des commandes), messagerie, journal ENV100 | Partielle : ARC100 stocke un texte retouchable |
| BAG (DOS595, DOS591) | BAG affiché en lecture seule au lancement en fabrication (CloudFlow) | Un service BAG natif commun DOS591 / DOS595 |
| Lancement en fabrication, demandes d'OF | Module Production minimal (demandes d'OF depuis une commande, clé GETDOSSIER) | Base du module |
| Éditions PDF | Socle Documents (QuestPDF) | Pour les éditions, quand elles entreront dans le périmètre |

## 3. Tables du dossier

En-tête **AB001** (+ AB001FA). Détail technique recopié par DOS500 depuis le devis, le dossier précédent ou la fiche modèle :
AB0011 (texte technique), AB0014 (texte libre), AB0015 (cortège), AB0016, AB002 (matières), **AB003** (éléments, même dessin
que D60001 avec le préfixe F3), AB0031 (= D60003), AB003B, AB003C (= D6001C), AB006 (sous-traitances), AB007 / AB0071
(données de fabrication), AB008, EXP020 (plan de livraison), AB0020 (articles à fabriquer), AB009 (BAG), ABREPE / ABREPD
(répartition), ABMAQ, AFC020, ABDIRP / AB0017 (gamme Direct Planning), AJ001 / AJ002 (réservations), DOS040 (historique des
modifications par chapitre), ARC100F / ARC105F (ARC).

**Point commun à presque tous les chapitres** : à la validation, toutes les lignes du chapitre sont supprimées puis réécrites,
sans transaction, sans contrôle « dossier soldé » (sauf DOS520), et une ligne d'historique DOS040 est ajoutée. Dans le
prototype : écriture dans une transaction, n° de ligne stables quand d'autres tables s'y réfèrent (EXP020, AB0020 → ABREPD /
AFC020 / AB009), refus de modifier un dossier soldé (à confirmer).

## 4. Services qui tournent sur l'AS400 : à transformer (pour discussion)

David (13/11) : « il faudra qu'on discute de comment on transforme tous les services qui tournent sur l'AS400 ». Inventaire :

| Service | Aujourd'hui | Options pour le SaaS |
|---|---|---|
| **Export vers le flux PAO** (JDF100CLP → JDF102B Hybrid, JDF109 Packz, JDF106 / 107 Esko, JDF108 Eticoncept) | Fichiers XML écrits par l'IBM i dans des dossiers surveillés de l'IFS (chemins dans JDF005), lancés par DOS510 (commande 8) | (a) même XML, écrit par un service .NET dans un dossier partagé surveillé par Hybrid ; (b) **API REST de CloudFlow** (création du travail, sans fichier) ; ne reprendre d'abord que l'export **Hybrid** (presque tous les clients) |
| **Retour du flux PAO** (JDF200CLP7 → JDF201V7) | Travail permanent qui relit un dossier toutes les 60 s ; écrit les statuts BAG (AB009), le lien Proofscope (SPF010.APROOFS), les images (SPF019), l'avancement (AB001.CCOP12) ; renvoie le fichier de production quand le dernier BAG est validé | Service de fond .NET (lecture du dossier ou **webhooks / API CloudFlow**) ; corriger : fichier en erreur relu indéfiniment, erreurs absorbées |
| **Direct Planning** (GammeDP2 → DIRCALNAV → DIRCALV2, DIR100V2 / DIR101V3) | Recalcul des dates par l'IBM i, puis CSV déposé dans un répertoire lu par Direct Planning (DIR001.DP2CHE) ; marqueurs DIR010 / DIR012 / DIR200 | Réécrire le calcul des dates et l'écriture du CSV en natif ; à terme, API de Direct Planning si elle existe |
| **Événements et messages** (TRTMSG, EVE100, EVE300) | Événements AB0019 (RBAT, EEPR, RMAQ…), relances (9001, 9012, 9013), e-mails par SNDEMAIL (destinataires DOS030) | Service natif d'événements et de notifications (messagerie SMTP du prototype, déjà en place pour ARC, BL, factures) |
| **Stock** (STOCK03, STOCK04, STO141B) | Recalcul des réservés / disponibles, conversions d'unités | Réécriture native avec le module Stock (déjà noté pour les BL et OPR) |
| **Compteurs** (GETDOSSIER, GETNUM « NK », « IC », « RV ») | Programmes IBM i | Le prototype lit déjà certains compteurs en natif (n° de devis) ; même approche |
| **Éditions en lot** (PRTBCH00, DOS510CLP, ARC100 / 103 / 106) | Travaux batch qui impriment ou envoient par e-mail | Éditions PDF natives (QuestPDF) + messagerie ; impression directe : voir la réflexion « impression depuis le serveur » (PRT820P1) |

## 5. Découpage proposé

| Lot | Contenu | Taille |
|---|---|---|
| **P1** | Liste des dossiers de fabrication (DOS500S types 1 et 2 : critères, vues, options) et fiche du dossier en lecture (DOS510 : en-tête, chapitres de la société lus dans DOS005, contenu de chaque chapitre en lecture seule) | moyen |
| **P2** | En-tête : création depuis un devis, un dossier précédent ou une fiche modèle, modification, copie, renouvellement (DOS500), avec la recopie du détail technique ; compteurs natifs | gros (≈ 3 × DOS505) |
| **P3** | Éléments (DOS520) avec le moteur d'imposition du devis ; tours, gâche, poids du dossier ; plan d'imposition et machines possibles (DEV101 / DEV104, absents du prototype) | gros |
| **P4** | Petits chapitres : matières (DOS530), sous-traitances (DOS540), compléments de facturation (DOS550), texte technique (DOS560), texte libre (DOS596), données de fabrication (DOS570) | moyen (six écrans simples) |
| **P5** | Plan de livraison (EXP040), n° de ligne stables. **Reporté** (David, 14/11) : ne concerne que les fabrications simples (type 1), pas les OF | petit à moyen |
| **P6** | Articles à fabriquer (DOS591), répartition (DOSREP), réservations de stock AJ001 / AJ002 (d'après le WinDev ReservationsStocks) et recalcul natif des réservés | gros |
| **P7** | BAG (DOS595) en saisie, y compris les zones envoyées à CloudFlow (clients sans CloudFlow), maquettes (DOSMAQ, utilisé par un client), outillage (DOSAFC, **primordial** : plusieurs clients) ; ARC du dossier (ARC100), fabrications simples seulement (David, 14/11) | moyen. Remarque de David (14/11) : la base de test ne montre pas l'usage des autres clients, rien n'est écarté sur cette seule base (liste à reprendre dans `points-en-attente.md`) |
| **P8** | Gamme opératoire Direct Planning (GammeDP2, calcul des dates, CSV) | moyen à gros, **après la discussion du § 4** |
| **P9** | Flux PAO Hybrid (export et retours) | gros, **après la discussion du § 4** |

P1 d'abord : il donne une vue de tous les dossiers réels (sociétés 9, 11, 22) sans rien écrire, et sert de base aux saisies.

### Lot P2 : découpage retenu (13/11, d'après les données réelles)

Mesuré sur les sociétés 9, 11 et 22 depuis 2023 : 34 700 OF (type 2) pour 3 commandes simples ; 85 à 90 % liés à un devis ;
commission partout en méthode A. Les OF naissent surtout des demandes d'OF du lancement en fabrication (AB001T), ouvertes
ensuite par DOS500 (origine `L`).

| Sous-lot | Contenu | État |
|---|---|---|
| **P2a** | Modification de l'en-tête (option 02), marqueurs DIR100, agenda EVE100, facturation automatique d'une commande simple | fait (branche `production/p2a-entete`) |
| **P2b** | Ouverture d'un OF demandé (origine `L`, fenêtre DOS50004 : une source parmi dossier précédent, devis, dernier dossier d'un modèle, fiche produit) avec recopie **depuis le devis** (SPValDev) | fait (13/11) |
| **P2c** | Recopie depuis le dossier précédent ou le dernier dossier d'un modèle (SPValDos), recalcul des éléments (SPRECE) ; fiche produit (SPValMod) | fait (14/11) |
| **P2d** | Copie, renouvellement, création pure (options 03, RN, origine ` `/C/D/T) ; valeurs AB001FA par défaut | copie et renouvellement faits (14/11). **Reportés** : valeurs AB001FA (facturation automatique : fabrications simples seulement, David 14/11) ; création sans source faite au lot P2f (14/11) |
| (P8) | Export Direct Planning à la modification de la date (DIRCAL / DIRCALV2 + CSV IFS, R40) | avec la gamme |

### Lot P6 : stock du dossier, découpage retenu (14/11, d'après les données réelles)

Analyse : fiches `docs/production/fiches/DOS591.md`, `DOSREP.md`, `ReservationStocks.md`, complétées par les mesures du 14/11.
Réservations (AJ001 / AJ002) : environ 150 par mois en société 9, 60 en 11, 300 en 22, presque toutes faites par le WinDev
ReservationsStocks depuis les éléments (papier, sociétés 9 et 22) ou les matières (société 11) du dossier. Réservé AK00F.PRQRES =
Σ(RDQRES − RDQSOR) des lignes ouvertes : 0 écart mesuré avec la formule de STOCK03. AJ001, AJ002, ETU010E, ABPRC journalisées
sur NP11F le 14/11 (`db/db2/20261114-2300_journalisation_reservations.sql`).

Décisions de David (14/11) : disponible insuffisant = avertissement seulement ; AB0020.LATYPE = 'S' = affectation du stock
restant d'une fabrication à une nouvelle commande ; les réservations ont des lignes qui renvoient aux lignes papier / matières
du dossier (origine des réservations « 01 / 02 » de la société 11 sans ligne de dossier : inconnue). Choix retenu sans
décision : suppression d'une réservation → l'élément redevient à réserver ; solde → lien gardé.

| Sous-lot | Contenu | État |
|---|---|---|
| **P6a** | Recalcul natif du réservé (STOCK03) et de l'attendu (STOCK04) dans un service partagé, dans la transaction de l'appelant ; remplace les appels IBM i de Ventes (STOCK03) et Logistique (STOREVNAV, sauf MAJPMP) | réservé fait (14/11 : `Noyau.Stock.ReserveStock`, 0 écart sur 300 positions, Ventes branché) ; attendu (STOCK04) avec P6b ; STOREVNAV de la Logistique gardé (MAJPMP) |
| **P6d** | Réservations de stock natives (ReservationsStocks) : liste, création depuis les éléments / matières du dossier, modification, solde, réactivation, suppression ; n° « RV » sans doublon ; disponible en avertissement | fait (14/11) : bouton « 🗃 Réservations de stock » du dossier ; cycle complet testé sur la société 22 |
| **P6b** | Articles à fabriquer (DOS591, AB0020) : n° stables, contrôles, solde / réactivation / suppression, dépôt, chargement d'une commande, attendu recalculé (`Noyau.Stock.AttenduStock`, STOCK04 natif : 0 écart sur 177 positions) | fait (14/11) |
| **P6c** | Répartition : répartition automatique de DOS520 (manque de P3, sociétés 9 et 22), puis écran DOSREP (société 11) | répartition automatique faite (14/11) : à l'enregistrement des éléments, un dossier d'un élément et d'un article stocké reçoit sa planche 1 (poses, code planche F3SENS, forme = outil ou 999999, process de l'article) ; ABREPD sur la ligne de l'article (DOS520 prenait la 1re ligne ABREPD du dossier). Mesures : 95 % des OF concernés ont une répartition en société 9, 79 % en 22. Écran DOSREP fait (14/11) : planches, poses des articles, calculs, étude, process, une transaction ; calculs identiques à DOSREP sur 283 des 300 dernières répartitions de la société 11 ; édition DOSREPP non reprise (société 11 depuis 2025 : 732 répartitions, 162 sur plusieurs planches, jamais au-delà de 10, process 438, étude 298, 274 à plusieurs articles ; TABREPE vide ; PIGNOR = O et PUBOX = 2 partout) |
| **P6e** | Éditions PDF du dossier : articles à fabriquer (DOS514P, commune à toutes les éditions d'OF) et répartition (DOSREPP, types DNOR / DKE2) | fait (14/11) : PDF natifs, boutons de la fiche et des écrans Articles à fabriquer / Répartition, droit « Édition ». Mesures sur la base (OF depuis 2025) : données de fabrication de la nature imprimées pour les sociétés 9 et 22 (TTPRED = 1), une page par article pour la seule société 31. Complété le 14/11 (remarque de David : la base de test ne représente pas tous les clients) : fers à dorer / gaufrer de l'outillage, modèle (SOP22 = N), LIMITE P1 (POPT07 = O), conditionnement (PIGNOR ≠ O) et dorure du devis de DOSREPP |
| **P6f** | Répartition complète (DOSREP) : matière d'emballage saisie et réservée (PIGNOR ≠ O), contrôle forme / BOX (PUBOX = 1), répartition préparée TABREPE | fait (14/11) |
| **P7a** | Outillage du dossier (DOSAFC : AFC020, ABCONTB), primordial pour plusieurs clients (David, 14/11) | fait (14/11) : écran « Outillage », pré-remplissage selon DOS006.PUBOX, contrôles des outils FOU010 par destination, e-mails BAG, une transaction ; reste la fiche de composition AFC010 |
| **P7b** | BAG d'un article (DOS595 : AB009, ABCONTB) en saisie, pour les clients sans CloudFlow comme pour les autres | fait (14/11) : cycles, interlocuteurs, agenda 9001 / 9012 / 9013, événements RBAT / EEPR, marqueurs BAT, historique ; e-mails internes TRTMSG faits au lot P7f ; lettre BAT abandonnée |
| **P7c** | Maquettes du dossier (DOSMAQ : ABMAQ), utilisé par un client | fait (14/11) : envoi, retour, relance, événements EEPR / RMAQ, marqueurs MAQ, sans limite de 5 maquettes |
| **P7d** | Sous-traitances du dossier (DOS540 : AB006), jumelle des matières | fait (14/11) : fournisseur et opération codés ou non codés, quantité, textes, n° de ligne stables |
| **P7e** | Fiche de composition (AFC010), depuis l'outillage quand il est porté par la fiche (PUBOX = 1) | fait (14/11) : client, statut, recto seul, noms de CTP, fiche de référence, découpe, désignation, observations ; proposée depuis l'article |
| **P8a** | ARC d'un dossier de fabrication simple (ARC100 : ARC100F, ARC105F), type 1 seulement (David, 14/11) | fait (15/11) : texte généré depuis les canevas (chapitres 1 à 5, variables du texte libre et d'ARC100) ou rechargé, retouche, régénération (tout / adresse), reprise du dossier précédent, confirmation des prix (AB001, chapitre 4 régénéré), enregistrement en une transaction, PDF et envoi par e-mail |
| (à reprendre, cf. remarque du 14/11) | ~~Réservation d'emballage de DOSREP~~ (faite au lot P6f), commande du papier d'un dossier (STO140, à faire avec un module Achats), fenêtre de réservation de DOS520 faite (lot P3e : proposition d'ouvrir les réservations, sauf PSOPT3 = O), lots en réservation, purge PET | — |

### Lot P4 : petits chapitres, découpage retenu (14/11, d'après les données réelles)

Modifications après la création depuis 2025 (DOS040) : TX texte libre (DOS596) 2 933 sur 1 955 dossiers, FA données de
fabrication (DOS570) 2 400 sur 1 863, MA matières (DOS530) 203 sur 172, TT texte technique (DOS560) 78 sur 59 ; DOS540
(sous-traitances) n'écrit pas d'historique ; compléments de facturation (DOS550, AB004) : aucun dans les dossiers depuis 2025.

| Sous-lot | Contenu | État |
|---|---|---|
| **P4a** | Texte libre (DOS596, AB0014) : lignes de 74 caractères, gras, insertion, suppression, texte collé ; historique « TX ». Corps de l'ARC (F17) et de l'offre (F18) repris au lot P4e (14/11) ; texte proposé à un dossier sans texte (texte du devis, sinon canevas du chapitre 9 avec ses 114 variables et ses lignes répétées par élément, brochure ou liasse) au lot P4f (14/11) | fait (14/11) |
| **P4b** | Données de fabrication (DOS570) : emballage (AB007), foliotage (AB001.CCFOLI, CCEMBP recopié), variables de la nature de dossier (AB0071, libellés DOS020) ; historique « FA » | fait (14/11) |
| **P4c** | Matières (DOS530, AB002) : matières codées (C000F) ou non codées, fournisseur, quantité, lignes de texte ; ligne réservée verrouillée ; n° stables ; historique « MA » | fait (14/11) |
| **P4d** | Texte technique (DOS560, AB0011) : 8 lignes de 40 caractères, impression sur ARC / BL / facture, historique « TT ». Sous-traitances (DOS540, AB006) : reprises au lot P7d (remarque de David du 14/11 : la base de test ne représente pas tous les clients) | fait (14/11) |

### Lot P3 : éléments du dossier (DOS520), découpage retenu (14/11)

Usage mesuré : depuis 2025, éléments modifiés après le jour de création sur ~2 300 dossiers (3 551 lignes DOS040 « PA »,
sociétés 9, 11, 22). DOS520 ne contrôle pas de droits : ceux de la modification d'un dossier (DOS500C, AOPT03).

**Partage du moteur d'imposition** : le moteur du devis (`ImpositionDevis`, `FormatOuvertPli`, `PoucesDevis`, `CalculDev100`)
reste dans le module Ventes ; il est exposé par un service de `Ventes.Contrats` (comme la facturation automatique F13),
implémenté par Ventes et appelé par Production. Un seul moteur, pas de copie.

| Sous-lot | Contenu | État |
|---|---|---|
| **P3a** | Écran « Éléments » du dossier : liste, modification d'un élément (désignation, papier, sorte, grammage, coloris, formats, machine, poses, couleurs, gâches, idem, pages), ajout, suppression ; contrôles du tronc commun de SPCTR4 (sorte, papier, machine) ; recalcul des tours, mètres et quantité en unité de stock (CALNTR) ; une transaction ; historique DOS040 « PA » ; dossier soldé en lecture seule. ÉCART : n° d'élément stables (DOS520 supprimait et renumérotait tout) | fait (14/11, PR #70) |
| **P3b** | Imposition par le moteur du devis (`IImpositionElements` de `Ventes.Contrats`) : formats ouvert / tirage / papier, poses, recherche du papier, refente, contraintes de la machine ; zones d'imposition de l'élément (fond perdu, dépassant, bascule, poses L × H, sens, bord / pince / fin de pression, 3e côté) | fait (14/11) |
| **P3c** | Outils (AB003C : outil ou forme de découpe selon le type de produit, outils supplémentaires) et libellés des couleurs recto / verso (AB0031) ; informations complémentaires (DOS52091) faites en P3b (fond perdu, dépassant, bord / pince / fin de pression) ; plaques (AB003B) faites en P3a. Bandes caroll, frais fixes multipliés, verso identique : jamais renseignés, non repris ; poids détaillé (DOS52009 : tours, kg, mètres, m², total avec la tolérance) affiché pour chaque élément | fait (14/11) |
| **P3d** | Affichage de l'outil (fiche FOU001P) ou du PDF de la forme de découpe (FDD010) depuis l'élément (David, 14/11 : vraie plus-value). Machines possibles (DEV101) et plan d'imposition (DEV104) : plus utilisés, non repris | fait (14/11) : schéma SVG repris de POutil.exe, PDF depuis les paramètres SAASPARDEF / SAASPARVAL (PRODUCTION / PDFOUTILS, PDFFORMES, PDFFORMEETU) |
**Modes d'imposition mesurés (AA0002.TPOPT1, 4e car.) :** sociétés 8, 22, 29 et 11 (sauf catégorie 90) en mode « 2 » ou
« 3 » : l'utilisateur renseigne formats et poses, seule la refente est calculée (des poses effacées sont refusées, 805) ;
calcul complet (mode « 1 ») en société 9 (continu, type de produit 2) et 11 (catégorie 90).

| (P6) | Réservation et commande du papier (STO100 / STO140 en natif, F3WRES / F3WCDE), répartition planche ABREPE / ABREPD | avec les articles et réservations |

**P2b, détail** (DOS500 l. 3962-4362 et SPValDev l. 6056-6427) :
1. Conversion des quantités papier (STO141B) depuis des feuilles (`UN`) ou des mètres (`ML`) vers l'unité de stock du papier
   (B7000F.FSUS) : à porter dans le **Noyau** (le moteur du devis n'a que les conversions depuis le kilo).
2. En-tête repris de la demande (AB001T : client, enseigne, désignations, dates, quantité, prix, norme, sous-traitance),
   type forcé à 2, **n° et clé de la demande gardés** ; BAT, maquette, BAT machine à N ; catégorie de la demande sauf fiche
   produit ; puis complété par la source choisie.
3. Recopie depuis le devis : texte technique D50002 → AB0011 ; constantes AB007 (emballage du devis en carton) ; plan de
   livraison D50001 → EXP020 (devis client à livrer) ; éléments D60001 → AB003 (+ outil D6001C, coloris D60003 → AB0031 si
   DOS005.PDMODC = 1, annexe AB003B, feuilles ou mètres convertis, plaques comptées sur les matières `M` de la section
   AA000J) ; matières D60002 `M` → AB002 (regroupées, si C000F.GREDOS = O) ; sous-traitances `S` → AB006 ; textes D50004 →
   AB0014 ; devis marqué « passé en commande ».
4. Validation de l'ouverture (R45) : AB001 écrit, AB001T supprimé, date de fin de fabrication des articles (AB0020) = date
   de livraison, quantité en commande des articles stockés (AK00F.PRQCDE) augmentée ; DIR100, DOS040, audit, comme P2a.
   Recalcul du stock (STOCK04, appel IBM i) : à remplacer par la mise à jour native des cumuls concernés.
5. Écran : liste des OF à ouvrir (AB001T) dans « Dossiers de fabrication » et dans la fiche commande (carte Fabrication),
   bouton « Ouvrir l'OF ».

## 6. Questions ouvertes

Regroupées depuis les fiches (le détail et les références sont dans chaque fiche) :

1. **Réservations** : questions du § 9.12 de la fiche (réservations sur client sans dossier, disponibilité bloquante ou non, tolérance, liens au dossier défaits au solde). Le bouton « Solder » de
   ReservationsPlanning solde une réservation de stock du même n° : est-il utilisé ? Garde-t-on les 5 caisses de marge de DOSREP ?
2. **DOS500** : RAUCLEF (clé du dossier) est absent des sources NP11 : existe-t-il en production, sinon même règle que
   DOS505 ? Quelles origines sont utilisées (devis type, dossier temporaire, fiche modèle, renouvellement) ? Méthode de
   commission par société ? L'export Direct Planning lancé par DOS500 (CSV, DIRCAL, DIR100) est-il encore utilisé ?
3. **DOS510** : sens des indicateurs PDOP / PDOA de DOS005 ; reprend-on F17 (rechargement depuis le devis) et F9 (chargement
   depuis la fiche modèle) ? Qui pose le verrou PRTLCK « DOSSIER » ?
4. **DOS520** : libellés des provenances F3PROV (S et N déclenchent réservation et commande de papier) ; qui alimente F3SECS ;
   quel programme copie les éléments du devis (D60001) vers le dossier (AB003) ?
5. **DOS591** : garde-t-on la restriction aux dossiers de type 2 ? Sens de AOPT1, AOPT6 et PDTYPE = « PET ».
6. **BAG et maquettes** : quelles sociétés saisissent encore le BAG et les maquettes à la main, hors CloudFlow ? Les marqueurs
   DIR100 et les e-mails TRTMSG (DOS030) sont-ils encore utilisés ? Qui appelle DOSAFC ?
7. **ARC du dossier** : texte stocké et retouchable (ARC100) ou calculé comme pour les commandes ? La confirmation des prix
   (écriture dans AB001) y reste-t-elle ?
8. **Chapitres** : interdire la modification d'un dossier soldé ? DOS550 sert-il encore (AB004 vide en test) ? Le canevas
   chapitre 9 du texte libre est-il paramétré, ou le texte vient-il du devis ?
9. **Flux PAO** (§ 4) : dossiers surveillés ou API CloudFlow ? Valeurs de JDF005 par société ; format XML imposé par le
   workflow CloudFlow (XSD ou exemple réel) ?
