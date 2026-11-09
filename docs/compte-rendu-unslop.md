# Compte rendu : passe de design « unslop » sur le portail (09/11/2026)

Branche `portail/unslop`. Méthode : skill unslop de Damir Sokolovsky (@heydamir, https://github.com/heydamir/unslop, CC BY 4.0).

## Direction (validée par Julien)

- Produit : la gestion d'une imprimerie, du devis à la facture, utilisée toute la journée par l'ADV, les commerciaux et la logistique
- Caractère : exact, dense, posé
- Monde : l'atelier, papier, encres quadri, repères de coupe
- Moment : les 9 couleurs de domaine portent la couleur, en aplat ; le reste est neutre avec un seul accent (#2563eb)
- Signature : repères de coupe aux coins de la carte du domaine ouvert

Décisions de Julien : fond en dégradé bleu **gardé** ; périmètre portail + règles communes (capitales et graisses) ; descriptions de module réécrites en une ligne ; repères de coupe ; titre de l'accueil sans salutation.

## Passes

- **Espacement** : grille de 4 (barre 48 px, cartes 20 px de marge, rayon 12, carré d'icône 48 / rayon 8, lignes du bandeau et des suggestions à 32 px) ; cartes de domaine à 248 px pour que 5 × 248 + 4 × 20 = 1320 px tienne sur un écran de 1600 px avec le bandeau ouvert ; titre de l'accueil aligné sur la grille des cartes (`.accueil` à 1320 px, centré).
- **Couleur** : cartes à fond blanc avec filet (`--filet`) et ombre neutre ; plus de dégradés radiaux ou linéaires, plus d'ombres colorées, plus de trait `::before` en dégradé ; la couleur du domaine reste dans le carré de l'icône (10 %, 16 % au survol, aplat sur le domaine ouvert) et la bordure du domaine ouvert. `--c1` et `--c2` supprimées, seule `--cc` reste.
- **Icônes** : nouveau composant `IconeTrait` + `IconesTrait.cs` (tracés Lucide, ISC, 16 px, trait 1,5, couleur du texte). Plus aucun emoji dans la barre, la recherche, le menu du profil, le bandeau, les cartes de module, la page Recherche, la page Connexion et Paramètres. `DescriptionModule.Icone` et `LienClient.Icone` contiennent maintenant une clé (`file-text`, `truck`…). `DomainesModule.Icone` (emojis, inutilisé) supprimé. Une application externe dont l'icône n'est pas une clé connue prend l'icône de son domaine.
- **Textes** : titre de l'accueil = nom de la société (« Accueil » si vide), « Société 01 · profil » dessous ; placeholder de recherche « N°, client ou module » (le détail reste dans l'info-bulle) ; descriptions de module en une ligne, sans « À venir » (les sigles cherchés sont gardés : OPR, FAC400, FAC210, Sage, OF, BL).
- **Typographie** : plus de capitales espacées (bandeau, suggestions, menu, page Recherche, en-têtes de grille, `.sur-titre`, `.bulle-section`, `.carte h3`, `.titre-groupe`, `.titre-bloc`) ; graisses 700/800 des titres ramenées à 600 ; plus d'italique sur « À venir ».
- **Détails** : société en texte discret dans la barre (plus de pilule) ; recherche en rayon 8 ; liens client en rayon 6 ; avatar neutre ; bouton « ? » carré arrondi.
- **Animation** : plus de reflet, de montée de 6 px, de rotation d'icône ni d'entrée en cascade des 9 domaines ; survol = couleur de bordure et ombre (150 ms) ; appui = `scale .98` ; cartes de module : une entrée courte (8 px, 320 ms, décalage 40 ms sur 6 cartes au plus) ; une seule courbe `--courbe` ; `prefers-reduced-motion` respecté.

## Hors périmètre, à décider plus tard

- Fond en dégradé bleu (gardé par décision) et barres d'outils translucides des écrans métier.
- Emojis des actions de la fenêtre de saisie du devis (`FenetreSaisie.razor`, écran métier).
- Graisses 700 dans les grilles métier (lignes de titre, totaux).
- Serveur de recette : la clé `Icone` de « Gestion des outils plats » dans `appsettings.Production.json` peut rester un emoji (icône du domaine Outils affichée) ou devenir une clé d'`IconesTrait`.

## Vérification

Rendu statique de l'accueil avec le vrai `app.css` (Playwright) : domaine ouvert, menu du profil, bandeau replié. Compilation et tests à lancer par Julien.

## Reprise : catégories en bandeau de piles (demande de Julien, 09/11)

Les cartes de domaine ressemblaient trop aux cartes de module. Julien a choisi la variante « liasse » parmi quatre maquettes (liasse, intercalaire, teinte, tuile verticale).

- Les neuf domaines sont sur **une seule ligne**, en bandeau ; chaque domaine est une pile de feuilles (deux feuilles décalées de 4 et 8 px, `--feuilles`).
- Au repos, chaque pile n'affiche que l'icône et le nom du domaine.
- Le domaine ouvert liste ses modules, un par ligne : ce sont des **liens qui lancent le module** (`.modules-domaine > a`), comme les cartes de module dessous. La carte de domaine est donc un `div` contenant un `button` (icône et nom) et la liste, car un lien ne peut pas être placé dans un bouton.
- Au clic, le domaine ouvert **grandit** (`flex-grow: 2.6`, icône 48, titre 17 px) et les autres **se réduisent** à l'icône et au nom ; les cartes de module se déroulent dessous.
- Repères de coupe décalés pour laisser la place aux feuilles (`inset: -19px`).
- Écran de moins de 1100 px : le bandeau passe à la ligne.
- Le chevron doré évoqué puis abandonné par Julien n'est pas fait.
