# Parcours de bout en bout (Playwright)

L'application réelle, lancée à part, jouée dans Chromium. Les tests bUnit affichent les composants en mémoire avec des
services simulés ; les parcours voient ce qu'ils ne voient pas : JavaScript (menus du clic droit, téléchargements,
chevrons), CSS (mise en page réelle à 1366 × 768), circuit SignalR, injection de `Program.cs`, SQL réel sur NP11F.

Ils sont **ignorés sans `NETPRINT_PARCOURS_URL`** : la CI GitHub n'a ni application lancée ni IBM i. À lancer à la
demande, par exemple avant une recette ou après un changement de mise en page.

## Ce qui est contrôlé

| Test | Contrôle |
|---|---|
| `EcransTests.Chaque_ecran_du_menu_s_ouvre_sans_erreur_et_respecte_la_charte` | l'écran d'entrée de chaque module de l'accueil, domaine par domaine (un module nouveau est couvert dès qu'il est déclaré ; fiches et fenêtres : parcours à écrire) : pas d'écran d'erreur ni d'erreur JavaScript, pas de `alert`/`confirm`, pas de barre de défilement horizontale, rien chargé à l'ouverture (exceptions décidées : liste `ChargesALOuverture`) |
| `EcransTests.Les_controles_de_la_charte_voient_un_ecart` | les contrôles ci-dessus détectent bien une barre réaffichée et un `alert` (sinon un contrôle aveugle passerait toujours) |
| `ConnexionTests.Un_profil_absent_d_AI00F_est_refuse` | un profil fictif (`ZZPARCOURS`, mot de passe factice) est refusé par le contrôle AI00F. Joué seulement avec `NETPRINT_PARCOURS_DEMO=1` : application en mode démo **avec** base DB2 (sur une vraie application, l'IBM i refuserait le profil avant AI00F) |
| `ConnexionTests.Une_societe_interdite_au_profil_est_refusee` | le profil des parcours est refusé à la connexion sur une société qui lui est interdite (« n'est pas autorisé sur la société … »). Joué avec `NETPRINT_PARCOURS_DEMO=1` et `NETPRINT_PARCOURS_SOCIETE_REFUSEE` (sans elle, le parcours ne fait rien) |
| `AdministrationEntraTests.Ajouter_retrouver_et_supprimer_une_correspondance` | écran « Connexions Microsoft » (droit PRTENTRA, refus par défaut). Profil sans ligne PRTENTRA (cas ordinaire du mode démo) : le message de refus, sans grille. Profil autorisé : rien chargé à l'ouverture, charte ; avec `NETPRINT_PARCOURS_ECRITURE=1`, ajout d'une correspondance d'essai (organisation et utilisateur fictifs `…e2e2` / `…e2e3`), recherche, suppression (l'organisation fictive reste dans PRTENTT). Joué avec `NETPRINT_PARCOURS_DEMO=1` |
| `AdministrationUtilisateursTests.Chercher_un_utilisateur_et_lire_ses_droits_resultants` | écran « Utilisateurs et droits » (droit `administration.utilisateurs`, refus par défaut), en lecture seule. Profil sans le droit : le message de refus, sans grille. Profil autorisé : rien chargé à l'ouverture ; la recherche liste les utilisateurs repris (tables `DRT*`) ; la fiche du premier montre une société choisie et ses droits résultants, chacun avec son origine. Joué avec `NETPRINT_PARCOURS_DEMO=1` |
| `ElementsDossierTests.Elements_d_un_OF_presentes_comme_ceux_du_devis` | liste des dossiers (OF des six derniers mois) → fiche par son adresse à jeton → onglet des éléments : cadres dans l'ordre de la saisie du devis, barre de l'élément, charte (société qui a des OF, par exemple 29) |
| `ExportExcelTests.Export_des_factures_en_vraies_valeurs` | factures des deux dernières années, clic droit → « Exporter vers Excel » : le classeur téléchargé a ses en-têtes, des nombres et des dates en vraies valeurs |
| `Guide.CreationDevisTests.Creer_un_devis` | **écrit les fiches « Créer un devis »** (avec `NETPRINT_PARCOURS_GUIDE=1`) : étuis (société 8), étiquettes adhésives (22), coffret (29), saisis à partir d'un devis vierge avec les valeurs d'un devis réel (`ScenariosDevis`), en suivant le guide création (cases « Vu » cochées). **Enregistre le devis** et joint son récapitulatif PDF seulement avec `NETPRINT_PARCOURS_GUIDE_CREATION=1` ; sinon s'arrête avant et écrit un brouillon dans `%TEMP%\np-guide-brouillon` (les fiches publiées ne changent pas). Variantes jouées l'une après l'autre (≈ 5 min les trois) ; `NETPRINT_PARCOURS_GUIDE_VARIANTES=etui,coffret` pour n'en jouer qu'une partie, `NETPRINT_PARCOURS_GUIDE_ATTENTE` (ms, défaut 1 500) : attente d'une modification de la page après une saisie. Sessions ouvertes dans chaque société (`Navigateur.OuvrirAsync(societe)`) ; journal des points restants du guide : `%TEMP%
p-creation-*.txt` |
| `Guide.GuideDevisTests.Trouver_un_devis_et_imprimer_son_recapitulatif` | **écrit le guide utilisateur** (seulement avec `NETPRINT_PARCOURS_GUIDE=1`) : liste des devis d'un client d'essai → détail → récapitulatif ; fiche pas à pas illustrée (`docs/guide-utilisateur/pas-a-pas`) et fiche de référence de la liste des devis (`docs/guide-utilisateur/reference`), images dans `docs/guide-utilisateur/images` |

| `Atelier.StocksArticlesTests` | **tablette « Stocks articles »** (même compte, version STOCKSARTICLES choisie sur l'écran de choix) : chaque fonction livrée s'ouvre sans erreur en portrait ; refus du serveur (unité, référence, emplacement inexistants) ; « Changer d'application » ramène au choix. Lecture seule |
| `Atelier.AtelierTests` | **tablette « Produits finis »** (connexion de l'atelier par USERS_TAB, en portrait 800 × 1280 tactile) : mauvais mot de passe refusé ; chaque fonction du menu s'ouvre sans erreur ni page plus large que la tablette ; la session ne sort pas de la tablette (accueil du bureau renvoyé au menu, API du bureau en 403) ; refus du serveur affichés (unité, référence, emplacement inexistants). Avec les données d'essai : fiche d'une unité, contenu d'un emplacement, stock d'une référence, palettes d'un pré-BL. **Aucune validation** (elles écriraient dans le stock) |

Les parcours ne font que lire, sauf `CreationDevisTests` avec `NETPRINT_PARCOURS_GUIDE_CREATION=1` : il crée un devis par
variante dans NP11F (désignation « GUIDE … ») ; et `AdministrationEntraTests` avec `NETPRINT_PARCOURS_ECRITURE=1` : il ajoute
puis supprime une correspondance d'essai (PRTENTU).

## Lancer

Une fois par poste, installer Chromium :

```powershell
dotnet build tests/NetPrint.Parcours
powershell -ExecutionPolicy Bypass -File tests\NetPrint.Parcours\bin\Debug\net10.0\playwright.ps1 install chromium
```

Sur l'application locale en mode démo (aucun mot de passe vérifié, développement uniquement). Avec la chaîne DB2 des
user-secrets, le profil doit exister dans AI00F et avoir droit à la société, comme en vrai :

```powershell
# terminal 1
$env:Authentification__ModeDemo = "true"
$env:Authentification__EssaisParMinute = "1000"   # les parcours ouvrent plus de 5 sessions par minute (limite de connexion : 5 par défaut)
dotnet run --project src/NetPrint.Web --urls http://localhost:5199
# terminal 2
$env:NETPRINT_PARCOURS_URL = "http://localhost:5199"; $env:NETPRINT_PARCOURS_PROFIL = "NP11"
$env:NETPRINT_PARCOURS_SOCIETE = "8"; $env:NETPRINT_PARCOURS_MDP = "demo"; $env:NETPRINT_PARCOURS_DEMO = "1"
dotnet test tests/NetPrint.Parcours
```

Sur une application déployée (VM de recette), le vrai mot de passe : `$env:NETPRINT_PARCOURS_MDP = Read-Host "Mot de passe"`
(jamais sur la ligne de commande ni dans le dépôt).

| Variable | Rôle |
|---|---|
| `NETPRINT_PARCOURS_URL` | adresse de l'application ; absente = parcours ignorés |
| `NETPRINT_PARCOURS_PROFIL`, `NETPRINT_PARCOURS_SOCIETE` | session ouverte une fois pour tous les tests |
| `NETPRINT_PARCOURS_MDP` | mot de passe (obligatoire ; en mode démo, n'importe lequel) |
| `NETPRINT_PARCOURS_COMPTE` | compte général de la page de connexion (facultatif) |
| `NETPRINT_PARCOURS_SOCIETE_REFUSEE` | société interdite au profil sur la base jouée (facultatif ; NP11F : `9` pour DLP) |
| `NETPRINT_PARCOURS_DEMO` | `1` : l'application est en mode démo avec base DB2 ; joue aussi les parcours qui en ont besoin (`ConnexionTests`) |
| `NETPRINT_PARCOURS_ECRITURE` | `1` : `AdministrationEntraTests` ajoute puis supprime une correspondance d'essai dans PRTENTU (historique PRTENTH) |
| `NETPRINT_PARCOURS_VISIBLE` | `1` : affiche le navigateur (mise au point) |
| `NETPRINT_PARCOURS_GUIDE` | `1` : joue aussi les parcours qui **réécrivent le guide utilisateur** (fiches et captures sous `docs/guide-utilisateur`) |
| `NETPRINT_PARCOURS_GUIDE_CREATION` | `1` : les fiches « Créer un devis » **enregistrent** leur devis (un par variante, dans NP11F) |
| `NETPRINT_PARCOURS_ATELIER_LOGIN`, `NETPRINT_PARCOURS_ATELIER_MDP` | compte de la tablette d'atelier (USERS_TAB) ; absents = parcours de la tablette ignorés |
| `NETPRINT_PARCOURS_ATELIER_SOCIETE` | société de la tablette (défaut : `NETPRINT_PARCOURS_SOCIETE`) |
| `NETPRINT_PARCOURS_ATELIER_VERSION` | version ouverte par les parcours de PPG quand le compte d'essai a plusieurs applications (écran de choix) ; défaut `PPG` |
| `NETPRINT_PARCOURS_ATELIER_STOCKS` | `O` : le compte d'essai a aussi la version STOCKSARTICLES (société 8) ; lance `Atelier.StocksArticlesTests` |
| `NETPRINT_PARCOURS_ATELIER_SSCC`, `_EMPLACEMENT`, `_REFERENCE`, `_PREBL` | données d'essai facultatives de la tablette (unité existante, emplacement non vide, référence en stock, pré-BL non livré) |
| `NETPRINT_PARCOURS_GUIDE_CLIENT` | client d'essai des captures, `compte général/compte client` (défaut `411029/1`, société 29) |

## Écrire un parcours

- `Navigateur.OuvrirAsync()` : onglet neuf, session ouverte, 1366 × 768.
- `Ecran.AllerAsync(chemin)` : navigation dans le circuit, comme un clic du menu ; `Ecran.AgirAsync(geste)` : un geste
  puis l'attente de la fin du changement (plus d'indicateur « Chargement… », 400 ms sans modification de la page).
- `Ecran.DefautsAsync()` : écarts à la charte de l'écran affiché ; `Ecran.Incidents` : erreurs JavaScript et boîtes du
  navigateur rencontrées (`ViderIncidents()` entre deux écrans).
- Chercher par ce que voit l'utilisateur (texte, classes de la charte : `form.panneau-criteres`, `table.grille`,
  `.menu-contextuel`) ; une ligne de grille visible : `table.grille tbody tr:not(.ligne-vide):has(td):visible`.
- Les barres de défilement sont dessinées comme chez l'utilisateur : Playwright les masque d'ordinaire sans affichage
  (`--hide-scrollbars`, retiré ici).

## Guide utilisateur produit par les parcours

Avec `NETPRINT_PARCOURS_GUIDE=1`, les parcours de `Guide/` écrivent la documentation au lieu de seulement contrôler :

- `FicheGuide` : fiche **pas à pas**. `EtapeAsync(texte, zone, surligner)` ajoute une étape (première ligne = titre)
  avec la capture de `zone`, l'élément `surligner` encadré en rouge ; `Ecrire()` écrit la fiche. Écrire les libellés
  des boutons en les lisant dans l'écran (`InnerTextAsync`), pas en dur : la fiche suit l'application.
- `ReferenceEcran` : fiche **de référence** relevée dans l'écran affiché (barre d'outils et bulles, critères et
  explications ⓘ, colonnes, menu du clic droit, légende) ; ce que l'écran ne montre pas (règles des services) est
  passé à part, dans une section signalée « écrite à la main ».
- **Données réelles** : NP11F est une copie de données de clients. `FicheGuide.Anonymes` remplace sur les captures le
  nom du client et les désignations (lus dans la grille) ; vérifier chaque image avant de la pousser.

Ajouter la fiche au `nav` de `mkdocs.yml`. Les fiches ne sont pas régénérées par la CI (ni application ni IBM i) : on
rejoue ces parcours avant une recette ou une livraison, puis on pousse les fichiers modifiés. Le livret PDF :
`python outils/guide_pdf.py` (voir l'en-tête du script).

```powershell
$env:NETPRINT_PARCOURS_SOCIETE = "29"; $env:NETPRINT_PARCOURS_GUIDE = "1"
dotnet test tests/NetPrint.Parcours --filter "FullyQualifiedName~NetPrint.Parcours.Guide"
```

## Tablette d'atelier

Parcours `Atelier/` : leur propre Chromium en tablette portrait et leur propre connexion (page `/atelier?societe=…`, compte
USERS_TAB), indépendants de la session du bureau. Seules les variables de l'atelier et `NETPRINT_PARCOURS_URL` sont
nécessaires :

```powershell
$env:NETPRINT_PARCOURS_URL = "http://192.168.99.21"; $env:NETPRINT_PARCOURS_SOCIETE = "8"
$env:NETPRINT_PARCOURS_ATELIER_LOGIN = "OPERATEUR1"; $env:NETPRINT_PARCOURS_ATELIER_MDP = Read-Host "Mot de passe atelier"
$env:NETPRINT_PARCOURS_ATELIER_SSCC = "000123456"; $env:NETPRINT_PARCOURS_ATELIER_PREBL = "123456"   # facultatif
dotnet test tests/NetPrint.Parcours --filter "FullyQualifiedName~NetPrint.Parcours.Atelier"
```

Les contrôles ne portent que sur les fonctions autorisées au compte d'essai : prendre un compte qui a tous les droits AUTO_*.
Le premier écran attend le téléchargement du client WebAssembly (60 s au plus).
