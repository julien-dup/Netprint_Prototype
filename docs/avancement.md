# Avancement du prototype

_Mise à jour : 19/11/2026 (ligne Atelier : 08/12/2026), à partir de l'historique Git (`main` et branches ouvertes)._
Le détail jour par jour est dans le [journal de bord](journal.md), généré automatiquement ; ce qui reste à faire, dans le [reste à faire](points-en-attente.md) (une page par module).

**Légende :** ✅ fait · 🔄 en cours · ⏳ pas commencé

## Chiffres clés

| | |
| --- | --- |
| Démarrage du dépôt | 30/10/2026 |
| Demandes de fusion acceptées | 137 (dernière : #137, 19/11) |
| Branches ouvertes | `ventes/offre-recharger-chapitre` (offre : recharger un chapitre depuis les modèles ; anomalies du calcul affichées d'office) |
| Site de documentation | reconstruit à chaque fusion dans `main` (onglet Actions, artefact « site-documentation ») |
| Écrans Blazor (`.razor`) | Ventes 66 · Production 25 · Logistique 19 · Facturation 9 · Application 14 · composants communs 10 |
| Méthodes de test | ≈ 1 560 |

## Par module

| Ordre | Module | Statut | Ce qui est fait | Suite |
| --- | --- | --- | --- | --- |
| 1 | Noyau et Socle | 🔄 | Session IBM i (connexion avec le profil saisi corrigée le 14/11), sociétés, tiers, articles, listes de choix (F4), éditions PDF (QuestPDF), messagerie, événements, contacts, conversions de quantités de papier (STO141B), réservé et attendu de stock natifs (STOCK03 / STOCK04), canevas de texte partagés (ARC010F / ARC015F), point unique d'ouverture des connexions DB2, file des travaux de fond | Compteurs (GETDOSSIER), droits PRT000P1 : service unique `IDroits` en place (étape 1 du chantier Administration, 08/12 ; Commandes et Ventes convertis le 08/12 (branche `ventes/droits-devis-produits-articles`), Facturation, Logistique, Production et Atelier à convertir), qualité client ; connexion Entra ID faite (modes IbmI / Mixte / Entra, administration des correspondances, revalidation des sessions), essai Mixte en direct et droits MCP à faire |
| 2 | **Ventes — Devis** (pilote) | ✅ | Tous les lots faits. Consultation (45 critères, détail par atelier / élément, tags, documents, échec, tableau des prix), récapitulatif PDF sans l'IBM i (lots R1 à R4, plus d'appel à DEV100NAV) avec détail du prix de revient et cahier des charges du client, moteur porté de DEV100, saisie (lots S1 à S5j, recette de David du 13/11), décomposition et prix remis (D1), tests d'écrans. Du 16 au 18/11 : formats sur une ligne, recherches « ⋯ » des réponses matière, toutes les réponses des rubriques d'un élément sur un écran, palette / caisse qui change la matière, lignes de fabrication ajoutées à la main (O / M / S, sous-traitance) et modifiées par double clic, « Coupé en » et provenance du papier, pré-presse en premier, « Devis utilisateur » dans la consultation (recette de Dennis des 17 et 18/11) | Recette de Dennis en cours : retours du 19/11 traités, à essayer ([compte rendu](compte-rendu-recette-19-11.md) : cahiers à assembler et emballage par du façonnage, avertissement de norme 2407, analyse du papier, « Coupé en » près des formats) ; écarts DEV100 restants (société 11 : hypothèses à cadences figées) ; restes des comptes rendus (§ 1.9) |
| 2 | Ventes — Offres (Julien) | 🔄 | Analyse de l'intégration (DOCX, tables OFR200 / OFR210 / OFR220), conversion des offres, modèles et textes types RTF en DOCX (O0), aperçu PDF avec fond de page par enseigne, conversion par Word ou LibreOffice (O1), offre générée depuis les modèles OFR210 (O2, 16/11), création et retouche dans Word, badge « Offre » des devis (O3, 17/11), envoi par e-mail à l'unité et groupé par tiers (O4, 17/11), modèles (O5, 17/11) ; en cours : recharger un chapitre ou refaire toute l'offre depuis les modèles ([analyse](analyse-offre.md) § 12 point 4) | Conversion des modèles des sociétés 22, 25, 29 et 9 ; décisions en attente (suppression d'une offre, retrait d'Offre.exe, bibliothèque sans OFR200) |
| 2 | Ventes — Commandes | 🔄 | Liste, fiche, en-tête, lignes, moteur de prix, appels de livraison, lancement en fabrication, ARC PDF et e-mail, envoi des ARC par client et période (comme EnvoiARC), import Excel du client (4 modes WinDev et planches, modèles dans NEGIMPM, essayé sur un vrai fichier VYNEX : 49 lignes identiques au WinDev) | Copie de commande, encours à l'ajout d'une ligne, décisions D1 à D22 à valider, import : écarts à valider et fichiers réels OXADIS et « cde sans ss ref » |
| 2 | Ventes — Clients, articles, produits, proformas, disponibilité | ✅ / 🔄 | Clients (6 itérations), articles (consultation + saisie, onglets), produits (tarifs quantités), proformas (saisie, passage en commande, PDF), disponibilité article (ex-navigateur logistique) | Création d'articles (backlog), onglets restants de l'article |
| 3 | Production | 🔄 | Lots P1 à P8a (13 au 15/11) : liste et fiche des dossiers de fabrication (P1) ; en-tête, ouverture des OF demandés depuis le devis, un dossier précédent, un modèle ou une fiche produit, copie, renouvellement, création sans source (P2) ; éléments avec le moteur d'imposition du devis, outils, couleurs, poids, schéma de l'outil et PDF de la forme de découpe (P3) ; texte libre, données de fabrication, matières, texte technique, texte proposé depuis le devis ou le canevas (P4) ; articles à fabriquer, réservations de stock, répartition automatique et écran DOSREP, éditions DOS514 / DOSREPP (P6) ; outillage, BAG, maquettes, sous-traitances, fiche de composition, e-mails des événements (P7) ; ARC d'un dossier de fabrication simple (P8a) | Fonctions écartées sur la seule base de test à reprendre ; plan de livraison (P5, reporté) ; gamme Direct Planning et flux PAO Hybrid (après la discussion sur les services de l'AS400) ; commande du papier (avec les Achats) |
| 3 | Atelier (tablette « Produits finis ») | 🔄 | Reprise de l'application WinDev Mobile ProduitsFinisPPG et de ses règles PHP (rest_netprint), le 07/12 ([analyse](atelier/analyse-produits-finis-ppg.md)) : client WebAssembly `/atelier` en portrait, connexion par les comptes `USERS_TAB` (droits `AUTO_*`), paramètres par société (domaine `ATELIER`) ; lots T0 à T6 : déclaration de fabrication, consultations (unité, référence, emplacement, réédition SSCC), rangement et transferts de dépôt, envoi / réception Kimmel, fusion et groupage de palettes, pré-BL, picking et chargement avec fiche d'expédition (#204 à #207) ; parcours Playwright en lecture seule ; ascenseur vertical. Le 08/12 (lot S0) : le module devient le **socle des six versions de tablette SSCC** ([conception](atelier/conception-tablettes-sscc.md)) ; « Produits finis » devient la version `PPG` de sa famille, version choisie par la société (`ATELIER` / `VERSIONS`), écran de choix si plusieurs | StocksArticles (société 8, lots SA) ; puis GraphiDecor, PET, CFP, Palette ; recette sur tablette ; fonction 3 « Réception déstockage » à décider ; T7 (fonctions 12, 16, 19) si utilisées ; libellés 5 / 6 à confirmer |
| 4 | Logistique | 🔄 | BL (consultation, saisie, BL divers, édition PDF, envoi), retours, livraisons à effectuer, OPR, pré-BL palettes (L8a à L8d), envoi groupé des BL d'un client sur une période (comme EnvoideBL), impression depuis la liste, certificat de conformité et liste de colisage joints au BL selon la fiche client | Appels depuis le navigateur logistique et l'EDI, impression directe (magasiniers, expéditions), suites des écarts |
| 5 | Achats et sous-traitance | ⏳ | | |
| 6 | Facturation | 🔄 | F1 à F7 : consultation, calcul et édition PDF, saisie, avoirs, facturation automatique, envoi par e-mail, comptabilisation (Sage, inter-sociétés) comparée à la production, entrée unique « Facturation » à onglets (Factures, Facturation automatique, Envoi, Comptabilisation), impression depuis la liste | Compteurs FAC040 |
| 7 | Qualité | ⏳ | | |
| 8 | Pilotage | ⏳ | | |
| — | Audit technique et performances | 🔄 | Lots du 15/11 : double clic, arrondis, échecs muets, prérendu, filet d'erreur (lot 1) ; listes virtualisées (lot 3) ; filtres de date bornés sur l'année et index SAASAB01D (lot 4) ; file des travaux de fond (lot 5a) ; outil d'essai de charge par navigateurs sans affichage, relevés sous IIS (lot 6) | Finir l'essai de charge à 50 utilisateurs |
| — | Documentation | ✅ | Site MkDocs construit à chaque fusion, journal de bord généré depuis Git, cette page | Publier le site sur le serveur web de recette |
| — | Portail et interface | ✅ | Accueil par domaines, recherche unique en haut, bandeau des modules ouverts, passe de design « unslop » | Reste de la passe unslop |

## Points bloquants (🔴 dans les points en attente)

- Fonctions de production écartées sur la seule base de test : à reprendre (NP11F ne représente pas tous les clients).
- Appels de livraison depuis le navigateur logistique et le tableau de bord EDI.

## Mettre cette page à jour

Cette page est écrite à la main : seul le [journal](journal.md) est régénéré à chaque fusion. À la fin de chaque semaine (ou d'un lot) : relire le journal, puis ajuster le statut et les colonnes « Ce qui est fait » / « Suite ». Les chiffres clés se recomptent avec `python outils/journal.py` et `git log`.
