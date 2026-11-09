# Lot Portail-c : accueil par domaines et modules dans la recherche du haut

*09/11/2026. Demande de Julien : le nombre de modules augmente, l'accueil ne doit plus montrer que les domaines.*

## Décisions

- **Option 1 retenue** : une rangée de tuiles de domaine (icône, nom, « n modules »). Au clic, les cartes du domaine s'affichent dessous ; un seul domaine est ouvert, et un nouveau clic le ferme.
- **Aucun domaine ouvert à l'arrivée.** `?domaine=<nom>` garde le domaine ouvert : l'adresse est remplacée, donc le bouton Retour d'un module ramène au domaine.
- Les applications externes deviennent la dernière tuile, « Autres applications » (🔗).
- **Recherche du haut** :
  - pendant la frappe, une liste propose les modules (↑ ↓ puis Entrée, ou clic), plus une dernière ligne « Rechercher « … » » ;
  - avec Entrée sans choix, la page `/recherche` affiche une section « Modules » au-dessus des clients.
- Descriptions des cartes inchangées ; pas de bandeau des récents (non retenus pour l'instant).

## Règle de recherche des modules (`RechercheGlobale.RechercherModules`, Socle)

- Seulement pour une saisie de type « nom » (pas un numéro, au moins 2 caractères).
- Chaque mot saisi doit **commencer** un mot du nom, du domaine, du code ou de la description du module. Les accents et la casse sont ignorés.
- La partie « À venir » de la description n'est pas cherchée : « création » ne propose pas Devis.
- Rang :
  1. sigle du nom, sans les petits mots (« BL » → Bons de livraison) ;
  2. tous les mots dans le nom ;
  3. le reste ;
  puis l'ordre des domaines et des modules. 6 suggestions au plus dans la liste, 20 sur la page.

## Fichiers

- Socle : `Modules/DomainesModule.cs` (`De`, `Icone`, `Rang` public), `Modules/RechercheGlobale.cs` (`RechercherModules`).
- Web : `Pages/Accueil.razor` (réécrit), `Layout/MainLayout.razor` (liste des suggestions), `Pages/Recherche.razor` (section Modules), `wwwroot/app.css` (§ Lot Portail-c, près de la recherche unique et de l'accueil).
- Tests : `tests/NetPrint.Socle.Tests/RechercheModulesTests.cs`.
- Icônes de domaine : Ventes 🛒, Logistique 🚚, Facturation 🧾, Autres 🧩, autre domaine 📁.

## Seconde passe (09/11/2026) : présentation « effet waouh »

Retour de Julien : la première version était terne.

- **Tuiles de domaine** :
  - illustration seule, en grand (tuile 180 px, illustration 132 px) ;
  - le nom est affiché sous l'illustration, en dégradé (d'abord au survol seulement, puis toujours visible à la demande de Julien) ;
  - nouveau composant `Composants/LogoDomaine.razor`, en SVG en ligne détaillé : Ventes = devis imprimé (visuel, gamme CMJN, signature), pastilles CMJN et étiquette de prix (remplace le chariot, jugé peu adapté à des imprimeurs) ; camion chargé de colis ; facture avec pièces et coche ; lanceur d'applications pour les autres domaines ;
  - effets : halo coloré, élévation (le reflet qui balayait la tuile a été retiré à la demande de Julien), illustration qui se soulève et pivote au survol ;
  - la tuile active a une bordure en dégradé et son illustration flotte.
- **Couleurs par domaine** (variables CSS `--c1`, `--c2`, `--cc`) : Ventes indigo et cyan, Logistique orange et jaune, Facturation vert, Autres applications violet et rose.
- **Cartes** :
  - entrée en cascade ;
  - barre de dégradé en haut, qui s'étend au survol ;
  - icône dans un carré coloré, qui pivote et passe en dégradé ;
  - reflet, élévation et ombre colorée ;
  - flèche « → » qui apparaît au survol.
- `prefers-reduced-motion` coupe les animations.
- **Piège Razor** : `<text>` est une balise réservée, d'où le passage du `<text>` SVG par `MarkupString`.
- Les animations d'entrée utilisent `translate` / `scale`, et non `transform`, pour ne pas bloquer l'effet de survol (une animation `forwards` garde la main sur `transform`).
- Le titre du domaine ouvert n'affiche plus le nombre de modules ; il reste dans l'infobulle de la tuile.
- Tuiles de domaine sans fond ni bordure, nom en noir ; le domaine ouvert est signalé par un halo coloré et un trait en dégradé sous le nom.

## Troisième passe (09/11/2026) : présentation sobre, option A

Retour de Julien : les illustrations en couleur ne font pas professionnel. Trois maquettes ont été proposées (A tuiles sobres, B onglets segmentés, C pictogrammes ronds). L'option **A** est retenue, avec **le même style que les cartes des modules**.

- **Cartes de domaine** (`.carte-domaine`) :
  - icône au trait, dans le carré teinté du domaine ;
  - nom en noir, puis les noms des modules du domaine (deux lignes au plus, coupées par « … ») ;
  - même dessin que les cartes de module : barre en dégradé en haut, élévation et ombre colorée au survol, icône qui passe en dégradé et pivote ;
  - domaine ouvert : barre pleine, bordure teintée et icône en dégradé ;
  - pas de reflet sur les cartes de domaine.
- `LogoDomaine.razor` est réécrit : icônes au trait 24 × 24 en `currentColor`. Ventes = devis signé, Logistique = camion, Facturation = ticket, autres = grille d'applications.
- Les règles CSS sont communes aux cartes de domaine et de module (`.carte-domaine, .carte-module`). Les anciennes règles (halo, étiquette, flottement) sont supprimées.

## Quatrième passe (09/11/2026) : huit domaines, deux lignes de quatre

- Nouveaux domaines (`DomainesModule`) : Fabrication, Stocks, Qualité, Outils, Données formules. Avec Ventes, Logistique et Facturation, `DomainesModule.Connus` donne les huit domaines dans l'ordre de l'accueil.
- L'accueil affiche **tous les domaines connus, même sans module**. Une carte vide porte « À venir » en italique ; ouverte, elle affiche « Aucun module dans ce domaine pour l'instant ». Le menu utilisateur ne montre toujours que les domaines qui ont des modules.
- Mise en page : grille de 4 colonnes (290 px au plus), centrée, à 7 % de la hauteur de l'écran sous le titre. Passe à 2 colonnes sous 1 300 px, et à 1 colonne sous 720 px. Le panneau des modules est centré sur la même largeur (1 220 px).
- Icônes au trait : Fabrication = usine, Stocks = entrepôt, Qualité = bouclier coché, Outils = clé ; Données formules, scindé ensuite en deux domaines (voir la passe suivante).
- Couleurs : Fabrication bleu, Stocks violet, Qualité rouge, Outils ardoise, Données formules cyan. Autres applications passe en rose.
- Applications externes : nouvelle clé de configuration `Domaine` (`appsettings.Production.json` : Gestion des outils plats → **Outils**). Une application sans domaine reste dans « Autres applications ».

## Cinquième passe (09/11/2026) : neuf domaines, cinq puis quatre

- « Données » et « Formules » sont deux domaines distincts (`DomainesModule.Donnees`, `DomainesModule.Formules`), ce qui fait neuf domaines connus.
- Disposition : flex centré, cartes de 264 px, largeur maximale de 1 400 px, soit une ligne de cinq puis une ligne de quatre centrée.
- Icônes : Données = base de données, Formules = fiole.
- Couleurs revues pour que les neuf teintes soient bien séparées (Ventes et Fabrication étaient trop proches) :

| Domaine | Couleur |
|---|---|
| Ventes | bleu |
| Logistique | orange |
| Facturation | vert émeraude |
| Fabrication | jaune ambré |
| Stocks | violet |
| Qualité | vert anis (d'abord rouge, trop proche de l'orange de Logistique) |
| Outils | ardoise |
| Données | cyan |
| Formules | rose |
| Autres applications (application externe sans domaine) | sarcelle |
- Bandeau « Modules ouverts » : le nom de chaque module est légèrement souligné de la couleur de son domaine (trait sous l'icône quand le bandeau est replié). `DomainesModule.Classe` donne la classe CSS des couleurs, et sert aussi à l'accueil.
