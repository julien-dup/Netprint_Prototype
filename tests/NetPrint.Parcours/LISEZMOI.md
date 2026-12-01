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
| `ElementsDossierTests.Elements_d_un_OF_presentes_comme_ceux_du_devis` | liste des dossiers (OF des six derniers mois) → fiche par son adresse à jeton → onglet des éléments : cadres dans l'ordre de la saisie du devis, barre de l'élément, charte (société qui a des OF, par exemple 29) |
| `ExportExcelTests.Export_des_factures_en_vraies_valeurs` | factures des deux dernières années, clic droit → « Exporter vers Excel » : le classeur téléchargé a ses en-têtes, des nombres et des dates en vraies valeurs |

Les parcours ne font que lire : aucun enregistrement.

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
| `NETPRINT_PARCOURS_DEMO` | `1` : l'application est en mode démo avec base DB2 ; joue aussi les parcours qui en ont besoin (`ConnexionTests`) |
| `NETPRINT_PARCOURS_VISIBLE` | `1` : affiche le navigateur (mise au point) |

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
