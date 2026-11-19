# Journal — Production

_Page générée par `outils/journal.py` à partir de l'historique Git : ne pas la modifier à la main. Les fusions sont rangées d'après le nom de leur branche ; tout ce qui n'est pas rangé est dans « Commun »._

## Branches en cours (pas encore fusionnées)

Aucune.

## Semaine du 16/11 au 22/11/2026

- **2026-11-17** · #120 `production/reservation-bouton-aligne` — David
    - Réservations : bouton « Ajouter une ligne » aligné sur les zones
- **2026-11-17** · #118 `production/onglet-bat-commande-simple` — David
    - Dossier : onglet Bon à tirer pour les fabrications simples seulement
- **2026-11-17** · #117 `production/repartition-alignement-etude` — David
    - Répartition : recherche de l'étude et en-tête de planches aligné
- **2026-11-17** · #116 `production/lisibilite-repartition` — David
    - Répartition par planche : grille lisible et colonnes de planche à la demande
- **2026-11-16** · #107 `production/recette-fiche-2` — David
    - Production : verrou PRTLCK du dossier et suite de la recette du 16/11
- **2026-11-16** · #104 `production/ergonomie-fiche` — David
    - Production : fiche du dossier à onglets, un chapitre = un onglet de saisie
    - Production : en-tête et fiche d'un OF, remarques de David du 16/11
    - Production : « Enregistrer tout » sur la fiche, grilles de saisie lisibles
    - Production : liste des dossiers et fiche, suite de la revue du 16/11

## Semaine du 09/11 au 15/11/2026

- **2026-11-14** · #93 `production/p8a-arc-dossier` — David
    - Production : ARC d'un dossier de fabrication simple (lot P8a, ARC100)
    - Production : corrections de revue du lot P8a (ARC du dossier)
- **2026-11-14** · #92 `production/p7f-messages-evenements` — David
    - Production : e-mails internes des événements BAG et maquettes (lot P7f, TRTMSG)
- **2026-11-14** · #91 `production/p4f-canevas-texte-libre` — David
    - Production : outillage d'un dossier (lot P7a, DOSAFC)
    - Production : BAG d'un article (lot P7b, DOS595)
    - Production : maquettes d'un dossier (lot P7c, DOSMAQ)
    - Production : sous-traitances d'un dossier (lot P7d, DOS540)
    - Production : fiche de composition (lot P7e, AFC010)
    - Production : répartition complète (lot P6f, DOSREP)
    - Production : papier des éléments à réserver après l'enregistrement (lot P3e, DOS520 R12)
    - Production : création d'un dossier sans source (lot P2f, DOS500 origine à blanc)
    - Production : corps de l'ARC et de l'offre dans le texte libre (lot P4e, DOS596 F17 / F18)
    - Noyau : canevas de texte partagés (ARC010F / ARC015F) ; ARC réservé aux fabrications simples
    - Production : texte libre proposé depuis le devis ou le canevas du chapitre 9 (lot P4f, DOS596 SPCRE)
    - Production : corrections de revue du lot P4f (texte libre proposé)
- **2026-11-14** · #79 `production/p6e-editions` — David
    - Production : éditions d'un dossier, articles à fabriquer et répartition (lot P6e, DOS514 / DOSREPP)
    - Production : mesures d'usage du lot P7 (BAG, maquettes, outillage, ARC du dossier)
    - Production : éditions DOS514 / DOSREPP complètes (outillage, modèle, LIMITE P1, conditionnement, dorure)
- **2026-11-14** · #78 `production/p6c-repartition` — David
    - Production : répartition automatique des éléments (lot P6c, fin de DOS520)
    - Production : répartition des articles par planche (lot P6c, DOSREP)
- **2026-11-14** · #77 `production/p6b-articles` — David
    - Production : articles à fabriquer d'un OF et attendu natif (lot P6b, DOS591)
    - Production : pastille BAG des articles à fabriquer (lot P6b, SPBAG)
- **2026-11-14** · #76 `production/p6d-reservations` — David
    - Production : réservations de stock d'un dossier (lot P6d, ReservationsStocks)
- **2026-11-14** · #75 `production/p6-stock` — David
    - Plan Production : plan de livraison, facturation automatique et création sans source reportés
    - Production P6 : plan du lot stock, journalisation des réservations sur NP11F
    - Stock : réservé natif d'une position (lot P6a, STOCK03 recodé)
- **2026-11-14** · #74 `production/p4-chapitres` — David
    - Production : texte libre du dossier (lot P4a, DOS596)
    - Production : données de fabrication du dossier (lot P4b, DOS570)
    - Production : matières du dossier (lot P4c, DOS530)
    - Production : texte technique du dossier (lot P4d, DOS560)
- **2026-11-14** · #73 `production/p3d-outils` — David
    - Production : outil et forme de découpe d'un élément (lot P3d)
    - Production P3d : corrections de la revue (PDF, développé, géométries)
    - Points en attente : paramètres PDF de la Production appliqués sur NP11F
    - Production P3d : garde du répertoire des PDF indépendante du système
- **2026-11-14** · #72 `production/p3c-complements` — David
    - Production : outils et couleurs d'impression des éléments (lot P3c)
    - Production : poids détaillé des éléments (lot P3c, DOS52009)
    - Production : une seule forme de découpe par élément, sans outil supplémentaire
- **2026-11-14** · #71 `production/p3b-imposition` — David
    - Production : imposition des éléments par le moteur du devis (lot P3b)
- **2026-11-14** · #70 `production/p3-elements` — David
    - Production : éléments du dossier (lot P3a, DOS520)
- **2026-11-14** · #69 `production/p2e-entete-complet` — David
    - Production : en-tête complété (date souhaitée, date confirmée, 1 réf. par montage) et ouvert après création
    - Socle : connexion avec le profil IBM i saisi (« Missing system name »)
    - Socle : connexion IBM i, chaîne lue par le builder et réécrite selon les règles ODBC
    - Production : date de mise à disposition / de livraison exigée avant toute création de dossier
    - Production : OF d'après un devis, et pas de livraison pour un OF
    - Production : tours de papier arrondis au-dessus, comme le devis
- **2026-11-14** · #67 `production/p2d-copie-renouvellement` — David
    - Production P2d : copie et renouvellement d'un dossier de fabrication
- **2026-11-14** · #66 `production/p2c-dossier-precedent` — David
    - Production P2a : modification de l'en-tête d'un dossier de fabrication
    - Production P2a : marqueurs Direct Planning et agenda du BAT à l'enregistrement
    - Production P2a : facturation automatique d'une commande simple (F13)
    - Production : découpage du lot P2 et plan de P2b (ouverture d'un OF demandé)
    - Noyau : conversions de quantités de papier (port de STO141B, depuis UN et ML)
    - Production P2b : ouverture des OF demandés avec le détail du devis
    - Production P2c : ouverture des OF demandés depuis le dossier précédent
    - Production : ouverture des OF en une seule transaction (tables du détail journalisées)
    - Production : tests d'écrans bUnit
    - Docs : points en attente réparés (lignes P2a, P2b, droits et lancement perdues au commit P2c) et lot P2c
    - Production P2c : ouverture des OF demandés depuis la fiche produit
- **2026-11-14** · #60 `production/p1-consultation` — David
    - Production : analyse des dossiers de fabrication (fiches et vue d'ensemble)
    - Production : réservations (WinDev ReservationsStocks), consultation HistoriqueDossiers, décision des deux listes
    - Production P1 : liste des dossiers de fabrication et fiche en lecture
    - Production P1 : contenu des chapitres du dossier en lecture
