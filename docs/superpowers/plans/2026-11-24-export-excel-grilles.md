# Export Excel des grilles — plan de réalisation

> **Pour les agents :** sous-compétence requise : superpowers:subagent-driven-development (recommandé) ou
> superpowers:executing-plans, tâche par tâche. Les étapes sont des cases à cocher (`- [ ]`).

**But :** clic droit sur toute grille → « 📊 Exporter vers Excel » → `.xlsx` de ce qui est affiché, nombres et dates en vraies valeurs.

**Architecture :** un script commun (`export.js`) lit le tableau affiché et l'envoie en flux à un composant posé une fois dans la mise en page
(`ZoneExportExcel`), qui fait fabriquer le classeur par `ExportExcel` (Socle, ClosedXML) et le fait télécharger. Les listes longues passent
par un composant commun `LignesGrille` qui remplace `<Virtualize>` et sait tout afficher le temps d'un export.

**Technique :** .NET 10, Blazor Interactive Server, ClosedXML 0.105.0 (déjà figé), JavaScript sans bibliothèque, xUnit + bUnit.

**Conception :** `docs/superpowers/specs/2026-11-24-export-excel-grilles-design.md` (à lire avec ce plan).

## Contraintes générales
- Tout en français : noms, interface, commentaires, commits, demande de fusion.
- Branche `noyau/export-excel` ; jamais de commit sur `main` ; une seule demande de fusion.
- Version NuGet seulement dans `Directory.Packages.props` : ClosedXML passe du groupe « Tests » à un groupe « Export Excel (Socle.Documents) ».
- **Chaque fichier qui utilise ClosedXML porte le commentaire** `// Dépendance ClosedXML (licence MIT) : fabrication des .xlsx de l'export des grilles`.
  Même mention dans le commentaire de `Directory.Packages.props` et dans la demande de fusion.
- Pas d'`alert`/`confirm` : erreurs par `Notifications.Erreur`.
- Grille = `table.grille`. Hors export : `tableau-envois`, `tableau-montants`, `grille-hypotheses`.
- Garde-fou : 10 000 lignes ; flux accepté jusqu'à 50 Mo.
- Libellé exact du menu : `📊 Exporter vers Excel` ; message pendant l'export : `Export en cours…`.
- Nom du fichier : titre de l'onglet sans ` · NetPrint`, espace, date `aaaa-mm-jj`, `.xlsx` (ex. `Factures 2026-11-24.xlsx`).
- **Environnement :** pas de `dotnet` dans la machine de Claude. Compilation et tests (`dotnet build NetPrint_Prototype.slnx`,
  `dotnet test NetPrint_Prototype.slnx`) lancés sur le poste de Julien ; les commits git depuis Claude demandent l'autorisation de suppression
  sur le dossier (fichiers verrou de git).

## Points de vigilance (relecture)
1. Montants affichés avec espace insécable (`1 234,56`, U+00A0 ou U+202F) : doivent devenir des nombres — test dans la tâche 1.
2. Codes à zéros de tête dans une colonne `nombre` (`0041100`, `07200`) : restent du texte — test dans la tâche 1.
3. Date impossible (`31/02/2026`) ou partielle (`11/2026`) : reste du texte — test dans la tâche 1.
4. Cellule fusionnée (`colspan`) ou en-tête sur deux lignes : les colonnes restent alignées — règle dans `export.js` (tâche 4), cas vérifié à la main sur l'onglet Papier du détail de devis.
5. Liste virtualisée qui revient à l'affichage normal même si l'export échoue (flux trop gros, erreur) — test dans la tâche 3.

---

### Tâche 1 : dépendance ClosedXML et conversion des cellules

**Fichiers :**
- Modifier : `Directory.Packages.props` (déplacer `ClosedXML`, commentaire « Dépendance ClosedXML… utilisée par Socle.Documents pour l'export des grilles, et par les tests »)
- Modifier : `src/NetPrint.Socle/NetPrint.Socle.csproj` (`<PackageReference Include="ClosedXML" />` avec le commentaire de dépendance)
- Créer : `src/NetPrint.Socle/Documents/ConversionCellules.cs`
- Test : `tests/NetPrint.Socle.Tests/ConversionCellulesTests.cs`

**Interfaces :**
- Produit : `public sealed record ValeurCellule(object Valeur, string? Format)` (Valeur : `string`, `decimal` ou `DateTime` ; Format : code de format Excel **invariant**, `null` pour du texte)
- Produit : `public static class ConversionCellules { public static ValeurCellule Lire(string texte, bool colonneNombre); }`

- [ ] **Étape 1 : créer la branche** `git switch -c noyau/export-excel` (avec les fichiers de règles et la conception non commités).
- [ ] **Étape 2 : écrire les tests** (`[Theory]` + `InlineData`) :
  - `Lire("1 234,56", true)` → `1234.56m`, `"#,##0.00"` ; idem avec U+00A0 et U+202F comme séparateur ;
  - `Lire("1234,5", true)` → `1234.5m`, `"0.0"` (pas de séparateur affiché → pas de séparateur dans le format) ;
  - `Lire("-12", true)` → `-12m`, `"0"` ; `Lire("15 %", true)` → `0.15m`, `"0%"` ; `Lire("12,50 %", true)` → `0.125m`, `"0.00%"` ;
  - `Lire("1 234,56 €", true)` → `1234.56m`, `"#,##0.00 \"€\""` ;
  - `Lire("0041100", true)` et `Lire("07200", true)` → texte inchangé, `Format == null` ;
  - `Lire("1 234,56", false)` → texte (colonne non numérique) ;
  - `Lire("23/11/2026", false)` → `new DateTime(2026,11,23)`, `"dd/mm/yyyy"` ; `Lire("23/11/2026 14:05", true)` → `"dd/mm/yyyy hh:mm"` ;
  - `Lire("31/02/2026", false)`, `Lire("11/2026", false)`, `Lire("", true)`, `Lire("abc", true)` → texte inchangé.
- [ ] **Étape 3 : lancer** `dotnet test tests/NetPrint.Socle.Tests --filter ConversionCellules` → échec de compilation (`ConversionCellules` absent).
- [ ] **Étape 4 : écrire `ConversionCellules.Lire`.** Dates d'abord (toutes colonnes, `DateTime.TryParseExact` en `fr-FR`), puis nombres si `colonneNombre` :
  retirer les espaces (U+0020, U+00A0, U+202F) en notant leur présence, suffixe `%` ou `€` facultatif, virgule décimale, signe `-` en tête ;
  un entier de plus d'un chiffre commençant par `0` reste du texte. Format : `#,##0` si séparateur vu sinon `0`, puis `.` + autant de `0` que de décimales affichées.
- [ ] **Étape 5 : relancer** → tous verts.
- [ ] **Étape 6 : commit** `Socle : conversion des cellules affichées en nombres et dates Excel (dépendance ClosedXML)`.

### Tâche 2 : fabrication du classeur

**Fichiers :**
- Créer : `src/NetPrint.Socle/Documents/ExportExcel.cs` (commentaire de dépendance ClosedXML en tête)
- Test : `tests/NetPrint.Socle.Tests/ExportExcelTests.cs`

**Interfaces :**
- Consomme : `ConversionCellules.Lire` (tâche 1)
- Produit : `public sealed record ColonneAffichee(string Entete, bool Nombre)`
- Produit : `public sealed record TableauAffiche(string Titre, IReadOnlyList<ColonneAffichee> Colonnes, IReadOnlyList<IReadOnlyList<string>> Lignes)`
- Produit : `public static class ExportExcel { public static byte[] Fabriquer(TableauAffiche tableau); public static string NomFichier(string titre, DateOnly jour); }`

- [ ] **Étape 1 : écrire les tests** (classeur relu avec `new XLWorkbook(new MemoryStream(octets))`) :
  - `Fabriquer_ecrit_l_entete_en_gras_fige_avec_filtre` : A1 = `"N°"`, gras, `SheetView.SplitRow == 1`, `AutoFilter.IsEnabled` ;
  - `Fabriquer_ecrit_nombres_dates_et_textes` : ligne `["0041100", "23/11/2026", "1 234,56"]` avec colonnes `(Compte,false)`, `(Date,false)`, `(HT,true)` →
    A2 texte `"0041100"`, B2 `DateTime(2026,11,23)` format `dd/mm/yyyy`, C2 nombre `1234.56` format `#,##0.00` ;
  - `Fabriquer_retire_les_colonnes_sans_entete_ni_contenu` : 3 colonnes dont la 2ᵉ `("", false)` vide partout → 2 colonnes dans la feuille ;
  - `Fabriquer_complete_les_lignes_courtes` : ligne de 2 cellules pour 3 colonnes → C2 vide, pas d'exception ;
  - `Fabriquer_nomme_la_feuille_sans_caracteres_interdits` : titre `"Devis / Offres [test]"` → nom de feuille sans `/ [ ]`, 31 caractères au plus ;
  - `NomFichier` : `("Factures", 2026-11-24)` → `"Factures 2026-11-24.xlsx"` ; `("", …)` → `"Export 2026-11-24.xlsx"` ; caractères interdits de Windows retirés.
- [ ] **Étape 2 : lancer** `dotnet test tests/NetPrint.Socle.Tests --filter ExportExcel` → échec de compilation.
- [ ] **Étape 3 : écrire `ExportExcel`.** Une feuille, valeurs via `ConversionCellules`, `NumberFormat.Format` = format renvoyé, `Columns().AdjustToContents()` borné à 60,
  `SheetView.FreezeRows(1)`, `RangeUsed().SetAutoFilter()` ; colonne gardée si en-tête non vide ou au moins une cellule non vide.
- [ ] **Étape 4 : relancer** → verts ; ajouter un test de charge simple `Fabriquer_10000_lignes_en_moins_de_5_secondes` (15 colonnes).
- [ ] **Étape 5 : commit** `Socle : fabrication du classeur Excel d'une grille affichée (ClosedXML)`.

### Tâche 3 : liste longue exportable (`LignesGrille`) et service `ExportGrilles`

**Fichiers :**
- Créer : `src/NetPrint.Web.Commun/LignesGrille.razor` (`@typeparam TLigne`)
- Créer : `src/NetPrint.Web.Commun/ExportGrilles.cs`
- Modifier : `src/NetPrint.Web.Commun/Interface.cs` (`AddInterfaceNetPrint` : `services.AddScoped<ExportGrilles>()`)
- Test : `tests/NetPrint.Modules.Ventes.Tests/Ecrans/LignesGrilleTests.cs` (base `ContexteEcran`, qui enregistre aussi `ExportGrilles`)

**Interfaces :**
- `LignesGrille<TLigne>` : `[Parameter, EditorRequired] ICollection<TLigne> Items`, `[Parameter, EditorRequired] RenderFragment<TLigne> ChildContent`,
  `[Parameter] float ItemSize = 36`, `[Parameter] int OverscanCount = 20`. Rendu : `<tr hidden data-export-grille="@Id"></tr>` puis
  `<Virtualize … SpacerElement="tr">` en temps normal, `@foreach` quand `ToutAfficher`. `Id` = `Guid` court généré à l'initialisation.
- `ExportGrilles` : `void Inscrire(string id, ILignesExportables liste)`, `void Desinscrire(string id)`,
  `Task PreparerAsync(string? id)` (tout afficher, rend la main après le rendu), `Task TerminerAsync(string? id)` (retour à la virtualisation) ;
  `id` nul ou inconnu = rien à faire.
- `public interface ILignesExportables { Task ToutAfficherAsync(); Task RevenirAsync(); }` (implémentée par `LignesGrille`, attend son `OnAfterRenderAsync` via un `TaskCompletionSource`).

- [ ] **Étape 1 : écrire les tests bUnit** :
  - `Affiche_virtualise_par_defaut` : 500 lignes → moins de 500 `tr` de données, une `tr[hidden][data-export-grille]` ;
  - `PreparerAsync_affiche_toutes_les_lignes` : après `PreparerAsync(id)` → 500 `tr` de données ;
  - `TerminerAsync_revient_a_la_virtualisation` ;
  - `Preparer_puis_terminer_sur_id_inconnu_ne_fait_rien` ;
  - `Desinscrit_a_la_liberation` : composant retiré → `PreparerAsync(id)` ne lève pas.
- [ ] **Étape 2 : lancer** `dotnet test tests/NetPrint.Modules.Ventes.Tests --filter LignesGrille` → échec de compilation.
- [ ] **Étape 3 : écrire `ILignesExportables`, `ExportGrilles`, `LignesGrille`.**
- [ ] **Étape 4 : relancer** → verts.
- [ ] **Étape 5 : commit** `Web.Commun : LignesGrille, liste longue qui sait tout afficher pour l'export`.

### Tâche 4 : menu au clic droit, lecture du tableau et téléchargement

**Fichiers :**
- Créer : `src/NetPrint.Web.Commun/wwwroot/export.js`
- Créer : `src/NetPrint.Web.Commun/ZoneExportExcel.razor`
- Modifier : `src/NetPrint.Web/Composants/App.razor` (script `export.js` après `saisie.js`)
- Modifier : `src/NetPrint.Web/Composants/Layout/MainLayout.razor` (`<ZoneExportExcel />` à côté de `<ZoneNotifications />`)
- Modifier : `src/NetPrint.Web/wwwroot/app.css` seulement si le menu demande un style absent de `menu-contextuel`
- Test : `tests/NetPrint.Modules.Ventes.Tests/Ecrans/ZoneExportExcelTests.cs`

**Interfaces :**
- Consomme : `ExportExcel.Fabriquer`, `ExportExcel.NomFichier`, `TableauAffiche` (tâche 2) ; `ExportGrilles` (tâche 3) ; `TelechargementJs.TelechargerAsync` ; `Notifications`.
- `ZoneExportExcel` : au premier rendu, `netprintExport.activer(DotNetObjectReference)` ; méthodes `[JSInvokable]` :
  `Task Preparer(string? idGrille)`, `Task Exporter(IJSStreamReference donnees, string? idGrille)` (lit le JSON, 50 Mo max,
  désérialise en `TableauAffiche`, fabrique, télécharge ; `TerminerAsync` dans un `finally` ; erreur → `Notifications.Erreur("L'export Excel a échoué : …")`),
  `Task Terminer(string? idGrille)`. Affiche `Export en cours…` (notification info) au début.
- `export.js` : `window.netprintExport = { activer(ref), exporter(table) }`. JSON envoyé : `{ titre, colonnes:[{entete, nombre}], lignes:[[texte]] }`.

- [ ] **Étape 1 : écrire les tests bUnit de `ZoneExportExcel`** (JSInterop en mode strict sur `netprintTelecharger`) :
  - `Exporter_telecharge_un_xlsx_nomme_d_apres_le_titre` : flux JSON d'un petit tableau, titre `"Factures"` → `netprintTelecharger` appelé avec `Factures <date du jour>.xlsx` et le type `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` ;
  - `Exporter_signale_une_erreur_sans_lever` : JSON invalide → une notification d'erreur, pas d'exception ;
  - `Exporter_revient_toujours_a_l_affichage_normal` : avec une `LignesGrille` inscrite et un JSON invalide → `TerminerAsync` a été appelé (liste virtualisée de nouveau).
- [ ] **Étape 2 : lancer** → échec de compilation.
- [ ] **Étape 3 : écrire `ZoneExportExcel.razor`.**
- [ ] **Étape 4 : écrire `export.js`.** Règles :
  - `contextmenu` écouté sur `document` ; cible = `closest("table.grille")` ; rien hors grille ;
  - table marquée `data-menu-propre` : clic droit sur une ligne du `tbody` → seulement mémoriser la table (l'écran montre son menu) ; ailleurs (en-tête) → menu commun ;
  - menu commun : `<ul class="menu-contextuel">` avec une ligne `📊 Exporter vers Excel`, au point du clic, recalé par `netprintMenuDansFenetre`, fermé par clic ailleurs ou Échap ;
  - clic sur tout élément `[data-export-excel]` → export de la dernière table mémorisée ;
  - export : `idGrille` = `data-export-grille` d'une ligne marqueur de la table ; `await ref.invokeMethodAsync("Preparer", idGrille)` ;
    en-tête = dernière ligne du `thead` ; lignes = `tbody tr` sauf `[hidden]` et les lignes d'espacement de `<Virtualize>` ; cellules invisibles
    (`getClientRects().length === 0`) ignorées, `colspan = n` → texte puis `n-1` cellules vides ;
    texte : `input`/`textarea` → `value`, `select` → libellé choisi, case à cocher → `Oui`/vide, sinon `innerText` (retours à la ligne → espace, `trim`) ;
    `nombre` = `th` ou première cellule de données de la colonne a la classe `nombre` ;
    titre = `document.title` sans ` · NetPrint` ; envoi par `DotNet.createJSStreamReference(new TextEncoder().encode(json))` vers `Exporter` ;
    erreur avant l'envoi → `Terminer(idGrille)`.
- [ ] **Étape 5 : brancher** `App.razor` et `MainLayout.razor`.
- [ ] **Étape 6 : relancer les tests** → verts ; **essai à la main** (Julien, http://localhost:5100) : clic droit sur une grille sans menu (ex. onglet Papier du détail d'un devis) → fichier ouvert dans Excel, montants sommables, dates filtrables par mois, compte client avec zéro de tête intact.
- [ ] **Étape 7 : commit** `Web.Commun : export Excel de toute grille au clic droit`.

### Tâche 5 : listes longues et menus existants

**Fichiers (9 `<Virtualize>` dans 8 écrans) :**
- `src/Modules/NetPrint.Modules.Facturation/Ecrans/ListeFactures.razor` (+ menu)
- `src/Modules/NetPrint.Modules.Logistique/Ecrans/Bl/ListeBl.razor` (+ menu)
- `src/Modules/NetPrint.Modules.Logistique/Ecrans/Livraisons/ListeLivraisons.razor`
- `src/Modules/NetPrint.Modules.Production/Ecrans/Dossiers/ListeDossiers.razor`
- `src/Modules/NetPrint.Modules.Ventes/Ecrans/Articles/ListeArticles.razor`
- `src/Modules/NetPrint.Modules.Ventes/Ecrans/Clients/ListeClients.razor`
- `src/Modules/NetPrint.Modules.Ventes/Ecrans/Commandes/ListeCommandes.razor` (deux listes)
- `src/Modules/NetPrint.Modules.Ventes/Ecrans/Devis/ConsultationDevis.razor` (+ menu)

**Interfaces :** consomme `LignesGrille<TLigne>` (tâche 3) et la convention `data-menu-propre` / `data-export-excel` (tâche 4).

- [ ] **Étape 1 :** dans chaque écran, `<Virtualize Items="X" Context="c" ItemSize="36" OverscanCount="20" SpacerElement="tr">` → `<LignesGrille Items="X" Context="c">` (même contenu) ; commentaires « Liste donnée à `<Virtualize>` » mis à jour.
- [ ] **Étape 2 :** sur les 3 écrans à menu : `data-menu-propre` sur la `table.grille`, et dans leur `menu-contextuel` de ligne, après les entrées existantes :
  `<li class="separateur"></li><li data-export-excel @onclick="() => menu = null">📊 Exporter vers Excel</li>`.
- [ ] **Étape 3 : lancer** `dotnet test NetPrint_Prototype.slnx` → tous les tests d'écran existants restent verts.
- [ ] **Étape 4 : essai à la main** : liste des factures avec plusieurs milliers de lignes → l'export contient toutes les lignes, dans l'ordre du tri, avec le filtre actif ; le menu « Ouvrir / Imprimer » est toujours là.
- [ ] **Étape 5 : commit** `Écrans : listes longues et menus contextuels exportables vers Excel`.

### Tâche 6 : la règle vérifiée par les tests d'architecture

**Fichiers :**
- Créer : `tests/NetPrint.Architecture.Tests/ReglesGrilles.cs`

- [ ] **Étape 1 : écrire les tests** (lecture des `.razor` de `src/Modules`, racine trouvée en remontant jusqu'à `NetPrint_Prototype.slnx`, `bin`/`obj` exclus) :
  - `Aucun_ecran_n_utilise_Virtualize_en_direct` : message listant les fichiers fautifs et rappelant « utiliser `<LignesGrille>` de Web.Commun (export Excel) » ;
  - `Les_tableaux_des_ecrans_sont_des_grilles` : toute balise `<table` a une classe `grille`, sauf `tableau-envois`, `tableau-montants`, `grille-hypotheses`.
- [ ] **Étape 2 : vérifier qu'ils échouent** en remettant temporairement un `<Virtualize` dans un écran, puis le retirer.
- [ ] **Étape 3 : lancer** `dotnet test tests/NetPrint.Architecture.Tests` → verts.
- [ ] **Étape 4 : commit** `Tests d'architecture : grilles exportables vers Excel`.

### Tâche 7 : documentation et demande de fusion

**Fichiers :**
- Modifier : `docs/guide-technique/fondations/noyau-web-commun.md` (section `### Export Excel des grilles` après « Défilement horizontal » : fonctionnement, `LignesGrille`, `data-menu-propre` / `data-export-excel`, conversion des nombres et dates, dépendance ClosedXML)
- Déjà modifiés : `CLAUDE.md`, `README.md`, `docs/decisions.md` ; conception et plan dans `docs/superpowers/`

- [ ] **Étape 1 : écrire la section du guide** ; lancer `dotnet test NetPrint_Prototype.slnx` une dernière fois → tout vert.
- [ ] **Étape 2 : commit** `Docs : règle et guide de l'export Excel des grilles`.
- [ ] **Étape 3 : pousser** la branche vers `second` et ouvrir la demande de fusion (description : but, conception, **nouvelle dépendance ClosedXML dans l'application**, essais faits, à relire par David).
