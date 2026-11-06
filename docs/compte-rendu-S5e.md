# Lot S5e — recherche F4 complète des articles des frais annexes (SPF010R)

Écart mineur restant de S5c : la recherche des articles des frais annexes (F4 sur l'article, F18 de DEV100) était réduite à « code ou désignation ».

## Source
- `NP11/SPF010R.rpgle` (1 595 lignes) et `SPF010RF.dds`. Appel par DEV100 (SPIMP19 ~15982) : critères à blanc sauf l'article de la ligne (FART = E19ART), **stocké = 'N'** ; retour : code et libellé.
- Écran SPF010C1 : famille / sous-famille, format fini (largeur, hauteur, 3e cote), article, n° de produit, client (général + compte), réf. imprimé, désignation.
- SPF010R se **positionne** (SETLL, « à partir de ») sur un seul critère, par priorité : famille (SPF010L1, restreint à la famille) > article (L2) > client (L4, restreint au client) > réf. imprimé (L8) > désignation / format (requête SQL SPRQS, ORDER BY ADES) > n° de produit (L0).
- SPRQS : chaque mot de la désignation (séparé par des blancs, GETTOK50) doit figurer dans ADES **ou** l'un des 19 descriptifs ADESC1…ADESC9, ADES10…ADES19 (comparaison en minuscules) ; « mot* » = la zone commence par le mot. Format fini : ALRFF, AHAFF, A3COTE exacts.
- SPSEL : ASTK = paramètre stocké ('N'), AREMPL = 'C' jamais proposé ; AREMPL = 'O' affiché en rouge.
- Colonnes : article (ou réf. imprimé), indice, désignation (25 car.), mot directeur du client (AA0003.CMODIR), famille, sous-famille, n° de produit (AMODEL).

## Portage
- `Moteur/FraisAnnexesDevis.cs` : `ArticleFrais` enrichi (indice, famille, sous-famille, client + mot directeur, n° de produit, réf. imprimé, remplacé) ; `CriteresArticleFrais` ; `RechercheArticlesFrais` (normalisation, motifs LIKE des mots, tri du critère prioritaire `TriArticlesFrais`, 20 zones de désignation).
- `Donnees/ChargementDevisDb2.RechercherArticles(societe, criteres)` : SPF010 + AA0003 (CMODIR), ASTK = 'N', AREMPL <> 'C', critères combinés, 201 lignes au plus.
- `SaisieDevisService.ArticlesAsync(s, criteres)` ; `SessionSaisieDevis.CompteClientDevis` (compte du client, (0, 0) pour un prospect).
- `FenetreFraisAnnexes.razor` : cadre de recherche avec tous les critères, bouton « Client du devis », « Effacer » ; liste chargée dès l'ouverture à partir du code de la ligne (comme SPF010R) ; remplacés en rouge ; styles `app.css` (§ Lot S5e).

## Écarts (décidés le 06/11/2026)
- **Critères combinés** (ET) au lieu d'un positionnement sur un seul critère ; « à partir de » remplacé par « commence par » pour l'article et la réf. imprimé, famille / client / n° de produit en égalité ; le tri reste celui du critère prioritaire.
- Client non prérempli (comme SPF010R) : bouton « Client du devis ».
- F10 (gestion des articles, SPF010S) non porté ; pas de pagination (200 lignes, « précisez la recherche »).
- « * » à l'intérieur d'un mot est cherché tel quel (SPF010R retire le dernier caractère du mot dès qu'il contient un « * »).

## Tests
`tests/NetPrint.Modules.Ventes.Tests/MoteurDevis/RechercheArticlesFraisTests.cs` : motifs, échappement, zones, tri, normalisation.
