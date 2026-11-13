# Avancement du prototype

_Mise à jour : 13/11/2026, à partir de l'historique Git (`main` et branches ouvertes)._
Le détail jour par jour est dans le [journal de bord](journal.md), généré automatiquement ; ce qui reste à faire, dans les [points en attente](points-en-attente.md).

**Légende :** ✅ fait · 🔄 en cours · ⏳ pas commencé

## Chiffres clés

| | |
| --- | --- |
| Démarrage du dépôt | 30/10/2026 |
| Demandes de fusion acceptées | 57 (dernière : #57, 13/11) |
| Branches ouvertes | aucune |
| Site de documentation | reconstruit à chaque fusion dans `main` (onglet Actions, artefact « site-documentation ») |
| Écrans Blazor (`.razor`) | Ventes 64 · Logistique 18 · Facturation 9 · Application 14 |
| Méthodes de test | ≈ 1 120 (dont 95 sur NP11F en lecture, 49 en écriture) |

## Par module

| Ordre | Module | Statut | Ce qui est fait | Suite |
| --- | --- | --- | --- | --- |
| 1 | Noyau et Socle | 🔄 | Session IBM i, sociétés, tiers, articles, listes de choix (F4), éditions PDF (QuestPDF), messagerie, événements, contacts | Compteurs (GETDOSSIER), droits PRT000P1 regroupés, qualité client, Entra ID plus tard |
| 2 | **Ventes — Devis** (pilote) | 🔄 | Consultation (45 critères, détail par atelier / élément, tags, documents, échec, tableau des prix), récapitulatif PDF sans l'IBM i (lots R1 à R4, plus d'appel à DEV100NAV), moteur porté de DEV100, saisie (lots S1 à S5j), décomposition et prix remis (D1), tests d'écrans | Écarts DEV100 restants (société 11 : hypothèses à cadences figées), restes des comptes rendus (points en attente § 1.9) |
| 2 | Ventes — Offres (Julien) | 🔄 | Analyse de l'intégration (DOCX, tables OFR200 / OFR210 / OFR220), conversion des offres, modèles et textes types RTF en DOCX (O0), aperçu PDF de l'offre d'une version avec fond de page par enseigne, conversion par Word ou LibreOffice (O1) | Lots suivants des offres |
| 2 | Ventes — Commandes | 🔄 | Liste, fiche, en-tête, lignes, moteur de prix, appels de livraison, lancement en fabrication, ARC PDF et e-mail, import Excel du client (4 modes WinDev et planches, modèles dans NEGIMPM, essayé sur un vrai fichier VYNEX : 49 lignes identiques au WinDev) | Copie de commande, encours à l'ajout d'une ligne, décisions D1 à D22 à valider, import : écarts à valider et fichiers réels OXADIS et « cde sans ss ref » |
| 2 | Ventes — Clients, articles, produits, proformas, disponibilité | ✅ / 🔄 | Clients (6 itérations), articles (consultation + saisie, onglets), produits (tarifs quantités), proformas (saisie, passage en commande, PDF), disponibilité article (ex-navigateur logistique) | Création d'articles (backlog), onglets restants de l'article |
| 3 | Production | ⏳ | Module minimal : demande d'OF depuis une commande, clé des OF comme GETDOSSIER | OF, lancement en fabrication, création automatique des OF |
| 4 | Logistique | 🔄 | BL (consultation, saisie, BL divers, édition PDF, envoi), retours, livraisons à effectuer, OPR, pré-BL palettes (L8a à L8d) | Appels depuis le navigateur logistique et l'EDI, suites des écarts |
| 5 | Achats et sous-traitance | ⏳ | | |
| 6 | Facturation | 🔄 | F1 à F7 : consultation, calcul et édition PDF, saisie, avoirs, facturation automatique, envoi par e-mail, comptabilisation (Sage, inter-sociétés) comparée à la production, entrée unique « Facturation » à onglets (Factures, Facturation automatique, Envoi, Comptabilisation) | Compteurs FAC040 |
| 7 | Qualité | ⏳ | | |
| 8 | Pilotage | ⏳ | | |
| — | Documentation | ✅ | Site MkDocs construit à chaque fusion, journal de bord généré depuis Git, cette page | Publier le site sur le serveur web de recette |
| — | Portail et interface | ✅ | Accueil par domaines, recherche unique en haut, bandeau des modules ouverts, passe de design « unslop » | Reste de la passe unslop |

## Points bloquants (🔴 dans les points en attente)

- Connexion IBM i impossible sur le poste de David (« Missing system name ») : contournée par le mode démo.
- Appels de livraison depuis le navigateur logistique et le tableau de bord EDI.

## Mettre cette page à jour

À la fin de chaque semaine (ou d'un lot) : relire le [journal](journal.md), puis ajuster le statut et les colonnes « Ce qui est fait » / « Suite ». Les chiffres clés se recomptent avec `python outils/journal.py` et `git log`.
