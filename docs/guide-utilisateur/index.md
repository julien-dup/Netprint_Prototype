# Guide utilisateur

Ce guide explique **à quoi sert chaque module de NetPrint SaaS et comment s'en servir**. Il s'adresse aux utilisateurs
de l'application (commerciaux, ADV, fabrication, expédition, comptabilité) et à ceux qui les accompagnent en recette.

!!! warning "Application en cours de construction"
    NetPrint SaaS est un prototype en recette. Les écrans décrits ici existent, mais certains boutons sont encore grisés
    (« pas encore repris ») et des écarts avec le WinDev peuvent rester. Ce qui reste à faire est suivi dans
    l'onglet **Suivi de prod**.

## Par où commencer

Lire d'abord la [Prise en main](prise-en-main.md) : connexion, accueil, recherche, listes, raccourcis. Ces gestes sont
les mêmes dans tous les modules.

## Pas à pas et référence des écrans

Deux sortes de fiches sont **produites par l'application elle-même** (parcours Playwright, `tests/NetPrint.Parcours/Guide`) :

- **pas à pas** : une tâche, étape par étape, avec la capture de l'écran et l'élément à utiliser encadré en rouge ;
- **référence des écrans** : pour un écran, tous ses boutons, critères, colonnes et menus, avec leurs explications.

Les libellés sont lus dans l'écran : quand un écran change, on rejoue les parcours et les fiches suivent. Les noms de
clients et les désignations sont remplacés sur les captures (la base de test est une copie de données réelles). Essai
du 02/12 sur les devis :

- [Trouver un devis et imprimer son récapitulatif](pas-a-pas/devis-trouver-imprimer.md)
- Créer un devis, trois variantes : [étuis (société 8)](pas-a-pas/devis-creer-etui.md), [étiquettes adhésives (société 22)](pas-a-pas/devis-creer-etiquette.md), [coffret (société 29)](pas-a-pas/devis-creer-coffret.md)
- [Liste des devis](reference/devis-liste.md)

**Livret PDF** : `python outils/guide_pdf.py` assemble les fiches (page de garde, sommaire, une fiche par page, étapes
d'un seul tenant, pages numérotées) ; le récapitulatif PDF d'un devis créé par une fiche y est inséré.

## Les modules

| Module | À quoi il sert | Remplace (WinDev / 5250) |
| --- | --- | --- |
| [Ventes](ventes.md) | devis, commandes clients, clients et prospects, articles, produits, proformas, disponibilité des articles | ConsultationDevis, saisie des devis, DOS500S / NEG510, ConsultationClients, GestionArticles, Produits, Proforma, navigateur logistique |
| [Production](production.md) | dossiers de fabrication (OF et commandes simples), ouverture des OF demandés, chapitres du dossier, ARC | DOS500 / DOS510 et chapitres, HistoriqueDossiers |
| [Logistique](logistique.md) | bons de livraison, livraisons à effectuer, ordres de préparation, pré-BL palettes | ConsultationBL, EXP010, LivraisonsAEffectuer, OPR, PreBL |
| [Facturation](facturation.md) | factures et avoirs, facturation automatique, envoi par e-mail, comptabilisation | ConsultationFactures, FAC085 / FAC150, FAC400, EnvoideFactures, FAC210 |

Les modules Achats, Qualité et Pilotage viendront ensuite.
