# Export Excel des grilles au clic droit — conception

Date : 24/11/2026 — demandé par Julien

## Intention
Sur n'importe quelle grille de l'application, un clic droit propose « Exporter vers Excel » et télécharge un `.xlsx`
contenant **exactement ce qui est affiché** : mêmes colonnes, même ordre de lignes (tri et filtres en cours), mêmes textes.
Les nombres et les dates deviennent de vraies valeurs Excel (sommables, triables), affichées comme à l'écran.

## Objectifs / non-objectifs
- Objectif : toutes les tables `table.grille` (128 tables dans les écrans), sans redéclarer de colonnes écran par écran.
- Objectif : les 8 listes virtualisées (`<Virtualize>`) exportent **toutes** leurs lignes, pas seulement celles visibles.
- Non-objectif : export de données brutes ou de colonnes non affichées ; mise en forme (couleurs, badges) ; autres formats (CSV, PDF).
- Anti-objectif : casser les menus contextuels existants (factures, BL, consultation du devis) ou alourdir chaque écran.
- Hors périmètre : les 6 tableaux qui ne sont pas des grilles (`tableau-envois`, `tableau-montants`, `grille-hypotheses`).

## Approches étudiées
- **A. Script commun + fichier fabriqué côté serveur (retenue).** Un script lit le tableau affiché, le serveur fabrique le `.xlsx`.
  Aucune modification des 120 écrans non virtualisés.
- B. Script commun + `.xlsx` fabriqué dans le navigateur : pas de dépendance, mais ~200 lignes de JavaScript fragile. Écartée.
- C. Composant de grille commun avec colonnes déclarées : réécriture des 134 tableaux. Écartée (trop lourd pour un export de l'affiché).

Bibliothèque : **ClosedXML** (MIT, déjà en version figée 0.105.0 dans `Directory.Packages.props`, jusqu'ici réservée aux tests)
plutôt que DocumentFormat.OpenXml en direct. Choix de Julien : code plus court et plus simple à maintenir ; coût accepté :
une dépendance de plus dans l'application et le classeur en mémoire pendant l'export.
**Le code qui l'utilise le signale en commentaire** (« Dépendance ClosedXML : ... »), ainsi que `Directory.Packages.props`
et la demande de fusion.

## Conception
1. **Script commun** (`NetPrint.Web.Commun/wwwroot/export.js`, chargé dans `App.razor` comme `saisie.js`) :
   - écoute le clic droit sur tout `table.grille` ; si l'écran a déjà son propre menu (ligne avec `oncontextmenu`),
     ne fait rien — l'option est alors ajoutée à ce menu (3 écrans) ;
   - sinon, affiche un petit menu « 📊 Exporter vers Excel » au point du clic (même style `menu-contextuel`,
     recalé par `netprintMenuDansFenetre`) ;
   - lit l'en-tête (`thead`, dernière ligne s'il y en a plusieurs) puis les lignes du `tbody` dans l'ordre affiché :
     texte visible de chaque cellule (`innerText`) ; pour un champ de saisie, sa valeur ; pour une liste, le libellé choisi ;
     marque les cellules de classe `nombre`.
2. **Transfert** : le tableau lu est envoyé au serveur en flux (`DotNet.createJSStreamReference`) pour ne pas buter sur
   la limite de taille des messages SignalR à 10 000 lignes.
3. **Fabrication** (`NetPrint.Socle/Documents/ExportExcel.cs`, à côté des éditions QuestPDF) — ClosedXML :
   - une feuille, en-tête en gras, ligne d'en-tête figée, filtre automatique, largeur des colonnes ajustée ;
   - cellule d'une colonne `nombre` qui se lit comme un nombre français (`1 234,56`, `-12`, `15 %`) → vrai nombre,
     format reprenant les décimales affichées (`# ##0,00`) ;
   - cellule au format `jj/mm/aaaa` (ou `jj/mm/aaaa hh:mm`) → vraie date, format `jj/mm/aaaa` ;
   - tout le reste en texte (codes à zéros de tête, numéros de compte, codes postaux restent intacts).
4. **Téléchargement** par `TelechargementJs.TelechargerAsync` existant. Nom du fichier : titre de l'écran + date,
   ex. `Factures 2026-11-24.xlsx`.
5. **Listes virtualisées** : un petit composant commun remplace `<Virtualize>` sur les 8 écrans concernés
   (factures, BL, livraisons, dossiers, articles, clients, commandes, consultation du devis). Il se comporte comme
   `<Virtualize>`, mais sur demande d'export il affiche toutes les lignes le temps de la lecture, puis revient à l'affichage
   normal (1 à 3 s sur 10 000 lignes ; un message « Export en cours… » s'affiche pendant ce temps).
6. **Menus existants** (ListeFactures, ListeBl, ConsultationDevis) : ajout de la ligne « 📊 Exporter vers Excel ».

## Respect des règles du projet
- Écrans minces : aucune règle d'export dans les écrans ; tout est dans `Web.Commun` (lecture) et `Socle` (fabrication).
- Version NuGet dans `Directory.Packages.props` uniquement (déplacer ClosedXML du groupe « Tests » vers un groupe
  « Export Excel », commentaire à jour).
- Pas d'`alert`/`confirm` : erreurs par la zone de notifications.

## Tests
- Fabrication : un classeur produit à partir d'un tableau d'essai, relu avec ExcelDataReader (déjà dans le projet) :
  en-têtes, textes, nombres, dates, zéros de tête conservés.
- Conversion : nombres français (espaces insécables, négatifs, pourcentages), dates, cellules vides.
- Composant des listes virtualisées : rendu normal virtualisé, rendu complet sur demande (bUnit).

## Laissé au plan
- Mécanisme exact par lequel le script demande à une liste virtualisée de tout afficher (attribut sur la table,
  service partagé…).
- Colonnes d'actions sans en-tête ni texte (boutons, icônes) : supprimées de l'export si entièrement vides.
