# Journal — Commun (Socle, Noyau, documentation)

_Page générée par `outils/journal.py` à partir de l'historique Git : ne pas la modifier à la main. Les fusions sont rangées d'après le nom de leur branche ; tout ce qui n'est pas rangé est dans « Commun »._

## Branches en cours (pas encore fusionnées)

Aucune.

## Semaine du 16/11 au 22/11/2026

- **2026-11-17** · #110 `correctif/test-attendu-stock` — David
    - Test attendu STOCK04 : positions périmées par un solde d'OF
- **2026-11-16** · #108 `docs/backlog-consultation-dossier` — David
    - Points en attente : consultation d'un dossier façon HistoriqueDossiers (backlog)
- **2026-11-16** · #103 `docs/avancement-16-11` — David
    - Avancement au 16/11 : Production P1 à P8a, audit technique, envois et impressions
    - Avancement : lot O2 des offres (PR #102, 16/11)

## Semaine du 09/11 au 15/11/2026

- **2026-11-15** · #99 `noyau/file-travaux` — David
    - Socle : file des travaux de fond ; les e-mails des événements de dossier y passent (audit, lot 5a)
- **2026-11-15** · #98 `correctif/audit-lot4-dates` — David
    - Filtres de date : borne sur l'année pour s'appuyer sur les index (audit, lot 4)
    - Index SAASAB01D sur la date d'ouverture de AB001 (listes des commandes et des dossiers par date)
- **2026-11-15** · #97 `correctif/audit-lot3-grilles` — David
    - Listes virtualisées : BL, factures, dossiers, articles, clients, livraisons (audit, lot 3)
- **2026-11-15** · #96 `correctif/audit-lot1` — David
    - Socle : point unique d'ouverture des connexions DB2 (plafond, requêtes hors du fil de l'écran)
- **2026-11-15** · #94 `correctif/audit-lot1` — David
    - Correctifs de l'audit technique, lot 1 : double clic, arrondis, échecs muets, prérendu, filet d'erreur
- **2026-11-15** · #101 `noyau/essai-charge` — David
    - Essai de charge : outil qui pilote des navigateurs sans affichage (audit, lot 6)
    - Essai de charge : relevés sous IIS et adresse https dans le mode d'emploi
    - Essai de charge : choix des écrans du parcours (--ecrans)
    - Essai de charge : mesures écrites au fil de l'eau
    - Points en attente : essai de charge à 50 utilisateurs à finir
- **2026-11-13** · #58 `docs/avancement-13-11` — David
    - Avancement : état au 13/11 (fusions #52 à #54, import de commande, entrée unique Facturation, site de documentation)
    - Avancement : fusions #55 à #57 (récapitulatif PDF du devis sans l'IBM i, offres O0 et O1)
- **2026-11-13** · #53 `docs/site-documentation` — Claude
    - Documentation : site MkDocs, page d'avancement et journal de bord généré depuis Git
- **2026-11-11** · #42 `docs/restes-comptes-rendus` — David
    - Points en attente : restes des comptes rendus (devis, portail, design)

## Semaine du 02/11 au 08/11/2026

- **2026-11-02** · Saisie : bouton Nouveau devis et fenêtre des actions — Julien _(commit direct)_
- **2026-11-02** · Fusion axilog-net : événements EVE300 + fenêtre Saisie — Claude, David
    - Outillage pour travailler à deux sur la solution
    - Ajout de CLAUDE.md : consignes pour Claude Code (règles, base de test, rétro-doc de référence)
    - Commandes : liste des commandes clients (négoce et produit fini)
    - Commandes : fiche d'une commande (lecture seule) et référentiels PRTMSG / DDVLLSP
    - Commandes : corrections de la revue de la fiche commande
    - Commandes : création et modification de l'en-tête (DOS505)
    - Commandes : corrections de la revue de la saisie d'en-tête
    - Commandes : moteur de prix et saisie des lignes (NEG520 / CTL520 / MAJ520), services
    - Commandes : saisie des lignes dans la fiche de la commande
    - Commandes : corrections de la revue de la saisie des lignes
    - Commandes : solder, réactiver, supprimer une commande (options SO, RE et 4 de DOS500S)
    - Commandes : corrections de la revue des actions sur la commande
    - Commandes : appels de livraison protégés, points en attente par module
    - Commandes : appels de livraison (moteur commun saisie, navigateur, EDI)
    - Commandes : ARC en PDF produit par l'application, aperçu pendant la saisie
    - Commandes : envoi des ARC par Outlook, sans serveur SMTP
    - Éditions : dossier Logos de l'application, mode d'emploi
    - Commandes : envoi direct des ARC par le serveur SMTP de la société
    - Commandes : ARC envoyés au nom de l'utilisateur, journal des envois
    - Journal des envois : table ENV100 créée sur NP11F de test
    - Commandes : texte complémentaire saisi avec l'en-tête, imprimé sur l'ARC
    - Production : module minimal, demande d'OF à partir d'une commande
    - Commandes : écran de lancement en fabrication (lecture, calculs de NEG515)
    - Production : clé des OF calculée comme GETDOSSIER, variante RAUCLEF
    - Commandes : actions de l'écran de lancement (NEG515, NEG510 F10)
    - Commandes : événements et commentaires (EVE300, option EC)
    - Commandes : suppression d'une commande, OF à ouvrir orphelins supprimés
    - Tests : culture française pour tous les tests, comme l'application
    - Commandes : nouvelle ligne d'après un devis (NEG520 F10)
    - Points en attente : devis repris non marqué « passé en commande » (décision de David)
    - Noyau : liste de choix « Article » (recherche F4)
    - Noyau : liste « Article », filtre sur le compte général et le compte client
    - Commandes : recherche d'article (F4) dans la saisie de ligne
    - Commandes : report de date de livraison en masse (NEG520 F19)
    - Commandes : contrôle de la norme de ligne (CTL520, NOR0001)
    - Commandes : paramètres de facturation automatique (DOS505 F13, AB001FA)
    - Commandes : actions moins courantes de la fiche dans un menu « Plus »
    - Commandes : changement de client, date ou enseigne d'une commande (DOS505 F17)
    - Logistique : vue d'ensemble avant de démarrer (circuits, usage, rétro-doc, découpage)
    - Logistique : consultation des bons de livraison (ConsultationBL, EXP010S)
    - Logistique : droits de consultation des BL (pas de contrôle PRT000P1, comme EXP010S)
    - Logistique : édition du bon de livraison en PDF natif (EXP035P2)
    - Logistique : BL revendeur et présentation PRINTOR dans l'édition du BL
    - Logistique : BL dans la langue du client, code-barres des lots, date de sortie de fabrication
    - Logistique : création d'un BL à partir des lignes de commande (EXP010, lot 1)
    - Logistique : suppression d'un élément de BL (EXP010, lot 1 § 10)
    - Logistique : ajout d'un dossier à un BL et modification d'un élément (EXP010, lot 1 § 9)
    - Logistique : calcul du port et imputation au prix de revient (EXP010 SPCPOR, lot 1 § 7)
    - Logistique : BL à partir des ordres de préparation (lot 1 § 4.2 bis)
    - Logistique : n° SLIG de l'imputation du port pris comme EXP010, sans verrou de table
    - Logistique : BL divers (lot 1 § 11)
    - Logistique : découpage mis à jour (L3 saisie des BL et L4 BL divers faits)
    - Logistique : livraisons à effectuer et fiche de préparation (LivraisonsAEffectuer, EXP078)
    - Logistique : envoi des BL par e-mail (EXP010S option EE)
    - Points en attente : script ENV100 (colonne ENNDOC) appliqué sur NP11F de test
    - Logistique : retours de marchandises (un seul chemin pour EXP010S RM et ConsultationBL)
    - Logistique : ordres de préparation (OPR) — liste, création, ajout, modification, suppression
    - OPR : transporteur à 0 par défaut et date prévue = DNDLIV (décisions de David)
    - Logistique : édition de l'OPR en PDF (reprise d'OPR150)
    - Points en attente : pas de fond de page pour l'OPR (David)
    - Facturation : vue d'ensemble de la chaîne et rétro-doc FAC080S, FAC085, ConsultationFactures, EnvoideFactures
    - Logistique : livraison des OPR — situation de la préparation, génération des BL, palettes et poids
    - Docs : livraison des OPR testée sur NP11F (L7 terminé)
    - Logistique : analyse du pré-BL palettes (L8) — fiches PreBL, EXP540, tables, web services PHP
    - Logistique : consultation des pré-BL palettes (L8a) — liste avec avancement du pointage, fiche avec lots et palettes
    - Docs : pré-BL palettes, L8a fait ; web services PHP lus
    - Docs : réponses de David sur le pré-BL (n° = n° de BL, pas de lots A PROD, Hermès / Kimmel / feuille camion utilisés)
    - Docs : circuit « OPR avec code-barre » (articles_controller.php), correction de David
    - Logistique : transformation d'un pré-BL en BL (L8b, reprise native d'EXP540)
    - Pré-BL : palettes des BL supprimés détachées sur NP11F de test (accord de David), test du refus simulé
    - Logistique : saisie des pré-BL (L8c, 1re partie) — création, lignes de commande, lots et palettes, modification, suppression
    - Points en attente : pré-BL, quantité non bornée par le reste à livrer (David)
    - Logistique : récapitulatif palettes du pré-BL (fin de L8c, reprise de FEN_RecapPalettes)
    - Logistique : rétro-doc des éditions du pré-BL (EXP535P2, feuille de préparation, feuille camion)
    - Logistique : édition du pré-BL en PDF natif (L8d, reprise d'EXP535P2)
    - Logistique : feuille de préparation et feuille camion des pré-BL (fin de L8d)
    - Pré-BL : titre « Bon de livraison » et codes-barres des palettes en Code 39 (décisions de David)
    - Logistique : envoi groupé des pré-BL par e-mail (reprise de FEN_EnvoideBL)
    - Facturation : nouveau module, consultation des factures (F1, reprise de ConsultationFactures)
    - Facturation : décisions de David (PDF recalculé sans stockage, facture comptabilisée non modifiable)
    - Facturation : rétro-doc de la mise en page de la facture (FAC202P5)
    - Facturation : décisions de David (papillon gardé, traite abandonnée, langue du donneur d'ordre) et facture réelle de référence
    - Facturation : calcul natif des factures (F2, 1re partie : reprise de FAC199 / FAC201 et GETECHEAN)
    - Facturation : PDF natif de la facture (F2, 2e partie, reprise de FAC202P5)
    - Facturation : édition définitive d'une facture (F2, 3e partie, reprise de FAC201 en définitif)
    - Facturation : facturation automatique des BL (F5, reprise de FAC400 / FAC401 / FAC402P et du provisoire FAC412)
    - Facturation : saisie d'une facture à partir de BL choisis (F3, 1re partie, reprise de FAC085 / FAC150)
    - Facturation : la société 8 utilise la facturation automatique (réponse de David)
    - Facturation : génération automatique testée sur la société 8 (enseigne 1, numérotation mensuelle)
    - Facturation : BL facturés en automatique ou à la main selon l'organisation de la société (David)
    - Facturation : compteur de factures manquant signalé et créé sur place (décision de David, FAC040)
    - Facturation : modification d'une facture pas encore éditée, changement de date reporté partout (F3, 2e partie, FAC150 mode M)
    - Facturation : suppression d'une facture ou d'un élément (FAC160 / FAC165), facture éditée non comptabilisée remise « à éditer » (FAC166)
    - Facturation : ajout de BL à une facture pas encore éditée (FAC080S option AE → FAC085 → FAC150 mode A)
    - Facturation : copie d'une facture (FAC080S option 3 → FAC150 mode D)
    - Facturation : facture d'une commande sans BL (FAC085 clé commande → FAC150, lignes du dossier)
    - Facturation : facture d'un client sans commande (FAC085 clé client → FAC150, élément sans dossier)
    - Facturation : décisions de David sur les avoirs positifs et le mode 7
    - Facturation : avoirs d'une facture éditée, total ou d'un BL (F4, FAC080S option SA)
    - Facturation : décision de David, l'avoir total libère les BL
    - Facturation : avoir avec annulation définitive, « Ne plus facturer ces BL » (accord de David)
    - Facturation : avoir d'un client sans facture d'origine, remise de fin d'année (demande de David)
    - Facturation : remise de fin d'année sur un CA saisi, sans calcul automatique (David)
    - Facturation : historique commercial FAC070 / FAC072 à l'édition définitive (FAC199)
    - Facturation : client facturé = donneur d'ordre s'il n'y en a pas d'autre (FAC150 R7)
    - Facturation : envoi des factures par e-mail, manuel (F6, 1re partie ; EnvoideFactures)
    - Facturation : envoi automatique des factures (F6, 2e partie ; onglet automatique d'EnvoideFactures)
    - Facturation : rétro-doc de la comptabilisation des factures (F7 : FAC210, FAC212, FAC21C, FAC450)
    - Docs : points Noyau / Socle à relire par Julien (messagerie, journal des envois, contacts, événements, droits)

## Semaine du 26/10 au 01/11/2026

- **2026-10-30** · premier commit — Julien _(commit direct)_
- **2026-10-30** · Portail Netprint  + Consultation Devis — Julien _(commit direct)_
- **2026-10-30** · Init Portail + Init consultation devis — Julien _(commit direct)_
- **2026-10-30** · Ajout logo netPrint + changement société dans le menu — Julien _(commit direct)_
