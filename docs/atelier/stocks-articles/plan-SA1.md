# Lot SA1 : famille Stocks articles et consultations : plan d'exécution

> **Pour l'exécutant :** suivre ce plan tâche par tâche (skill superpowers:executing-plans). Les étapes sont des cases à cocher.

**But :** créer la famille **Stocks articles** avec la version `STOCKSARTICLES` (société 8, PRINTOR), livrer ses trois
consultations (fonctions 9, 10, 11 et la réédition de l'étiquette), et ouvrir la société 8 aux deux applications
(`VERSIONS` = `PPG,STOCKSARTICLES`) : premier vrai usage de l'écran de choix.

**Architecture :** nouvelle famille sur le modèle de Produits finis (trois projets). La **consultation d'une référence**, qui
appelle le même service PHP dans les deux applications (`getEmplacementsArticle`), **remonte au socle** avec l'**image de
l'article** (SPF019, `FEN_Image` des deux WinDev). La fiche d'une unité, le contenu d'un emplacement et la réédition diffèrent
(§ 5 de l'analyse) : ils sont propres à la famille, sur des briques de lecture remontées au socle (colonnes et lecture d'une
unité de PROD_ENTITE).

**Technique :** .NET 10, Blazor WebAssembly (coque + bibliothèques Razor), DB2 par ODBC, xUnit, NetArchTest, Playwright.

**Conception :** `docs/atelier/conception-tablettes-sscc.md` ; **analyse :** `docs/atelier/stocks-articles/analyse.md`.

> **Exécuté les 08 et 09/12/2026** (commits `3fbc3a5` à `25cee35`, puis le parcours et la documentation ; bilan :
> [analyse-SA1.md](analyse-SA1.md)). Écarts au plan : les fonctions 9 à 11 ne sont actives qu'avec leur écran (tâches 2 et 3) ;
> pas de `EcranStocksArticles` (les écrans injectent le service) ; pas de script SQL (aucune nouvelle clé : valeurs de la
> société 8 dans le bilan § 4) ; le test des droits communs est dans `ReglesAtelierVersions` (accès aux colonnes des deux
> familles) ; IVT du socle pour la famille.

## Contraintes générales

- Comme S0 : pas de `dotnet` ici (Julien compile et teste) ; **aucun commit sans « go commit »** ; une PR pour tout le lot ;
  CRLF sauf les fichiers en LF (`mkdocs.yml`, `app.css`, `docs/avancement.md`, `docs/suivi-prod/a-faire/*.md`,
  `docs/guide-technique/fondations/atelier.md`).
- **PPG inchangé** pour l'opérateur, sauf l'ajout de l'image de l'article sur la consultation d'une référence (comme son WinDev).
  Adresses de PPG inchangées (`/atelier/produits-finis/…`, `/api/atelier/…`).
- Adresses de StocksArticles : écrans `/atelier/stocks-articles/…`, API `/api/atelier/stocks-articles/…`
  (`MapApiAtelier().ExigerFamille("STOCKS_ARTICLES")`).
- Droits : noms et colonnes de l'analyse § 3 ; les six droits communs avec PPG gardent nom et colonne.
- Libellés du menu : ceux du terminal (analyse § 2).
- Pas de chargement différé des familles dans le navigateur : les bibliothèques de famille pèsent quelques centaines de Ko,
  sans commune mesure avec le runtime .NET (plusieurs Mo, déjà en cache). **Ma décision** ; à revoir si une famille dépasse 1 Mo.
- Pas de valeurs en dur : paramètres `ATELIER` de la société (PARTIEFIXESSCC, TYPESTOCKPF, DEPOTPRINCIPAL, DEPOTSURPLUS…).

## Points d'attention pour la relecture

1. **Société 8 à deux applications** : un opérateur qui n'a que des droits StocksArticles (`AUTO_MISE_EN_STOCK`…) va droit à son
   menu ; un opérateur à droits mêlés (`AUTO_CONSULTATION`) passe par le choix ; « Changer d'application » revient au choix.
2. **Session PPG ouverte avant SA1** (claim `versionAtelier` = PPG) : elle reste sur PPG, sans écran de choix.
3. **SSCC saisi sur 9 chiffres** dans StocksArticles : complété par `PARTIEFIXESSCC` (pas par des zéros, comme PPG) ; paramètre
   absent : refus clair.
4. **Unité sans article ou sans OF** (jointures internes du PHP de StocksArticles) : « Unité inexistante » ; unité sortie ou
   détruite (statut 6) : affichée, contrairement à PPG.
5. **Article sans image** (SPF019 absent ou vide) : message « Pas d'image pour cet article », pas d'erreur.

---

### Tâche 1 : famille Stocks articles, version STOCKSARTICLES, menu

**Fichiers :**
- Créer `src/Modules/NetPrint.Modules.Atelier.StocksArticles/` : csproj (comme celui de Produits finis : socle, son Partage,
  Noyau, Web.Commun ; `Using` du Partage et des Donnees du socle ; IVT de ses tests), `StocksArticlesModule.cs`
  (`AddFamilleStocksArticles`, `MapFamilleStocksArticles`), `Donnees/StocksArticlesDb2.cs` (`: AtelierDb2`, `ColonnesDroits`),
  `Services/ParametresStocks.cs` (clés utilisées), `Services/StocksArticlesService.cs`.
- Créer `…StocksArticles.Partage/` : `AdressesStocksArticles.cs`, `FonctionsStocksArticles.cs` (`DroitsStocks`,
  `VersionsStocksArticles.Famille = "STOCKS_ARTICLES"`, `VersionsStocksArticles.StocksArticles`), `IStocksArticles.cs`.
- Créer `…StocksArticles.Client/` (bibliothèque Razor) : `_Imports.razor`, `ServicesStocksArticles.cs`
  (`AjouterStocksArticles`), `Services/StocksArticlesHttp.cs`, `Ecrans/EcranStocksArticles.cs`, `Ecrans/PageMenu.razor`
  (`@page "/atelier/stocks-articles"`, `<MenuAtelier Version="VersionsStocksArticles.StocksArticles" />`).
- Créer `tests/NetPrint.Modules.Atelier.StocksArticles.Tests/` : `MenuStocksArticlesTests.cs`.
- Modifier : coque (`NetPrint.Modules.Atelier.Client.csproj`, `RoutesAtelier.razor` : `Familles`, `Program.cs`),
  `NetPrint.Web` (`Program.cs` : `AddFamilleStocksArticles`, `MapFamilleStocksArticles`, `AddAdditionalAssemblies` ;
  csproj si besoin), `NetPrint_Prototype.slnx`, `ReglesAtelierVersions` (`Familles`, `Versions`), `ReglesArchitecture`
  (`Modules`), `NetPrint.Architecture.Tests.csproj` (référence de la famille).

**Interfaces :**
- `VersionsStocksArticles.StocksArticles = new VersionAtelier("STOCKSARTICLES", "Stocks articles", "STOCKS_ARTICLES",
  "/atelier/stocks-articles", FonctionsStocksArticles.Toutes)` ; 13 `FonctionAtelier` dans l'ordre et avec les libellés et
  droits de l'analyse § 2 ; adresse renseignée pour 9, 10, 11 (livrées en tâches 2 et 3), vide pour les autres.
- `DroitsStocks` : `DeclarationFab`, `MiseEnStock` (`auto_mise_en_stock`), `SortiePrepa`, `MiseEnStockSurplus`,
  `TransfertSurplus`, `TransfertEmplacement`, `Conditionnement`, `Consultation`, `Destruction`, `Inventaire` ;
  `StocksArticlesDb2.ColonnesDroits` : colonnes de l'analyse § 3.
- `AdressesStocksArticles.Menu = "/atelier/stocks-articles"`, `InformationsUnite = …/unite`, `ConsultationReference = …/reference`,
  `ConsultationEmplacement = …/emplacement` ; `Api = "/api/atelier/stocks-articles"`.

- [x] **Étape 1, tests** (`MenuStocksArticlesTests`) : `Treize_fonctions_dans_l_ordre_du_terminal` (rangs 1 à 13, libellés de
  l'analyse) ; `Les_droits_communs_avec_PPG_ont_la_meme_colonne` (pour chaque droit présent dans les deux
  `ColonnesDroits`, même colonne) ; `Consultation_ouvre_les_fonctions_9_10_11` (`Visibles(["auto_consultation"])` → rangs 9,
  10, 11).
- [x] **Étape 2** : créer les projets, la version, le menu, le branchement (coque, Web, slnx, tests d'architecture).
- [x] **Étape 3, vérifier (Julien)** : build, tests verts (dont `ReglesAtelierVersions` avec deux familles) ;
  `SAASPARVAL` société 8 `VERSIONS` = `PPG,STOCKSARTICLES` et les six valeurs PRINTOR (analyse § 6) ; tablette société 8 :
  compte à droits mêlés → écran de choix (deux boutons) → menu Stocks articles (13 boutons selon les droits, 9-10-11 actifs
  mais vides jusqu'à la tâche 3, les autres « bientôt ») ; « Changer d'application » → choix → PPG inchangé.
- [x] **Étape 4** : sur « go commit » : `Atelier : famille Stocks articles et version STOCKSARTICLES (lot SA1)`.

### Tâche 2 : consultation d'une référence et image de l'article remontées au socle

**Fichiers :**
- Socle Partage : `Consultations.cs` (records `StockReference`, `StockEmplacement`, `UniteStock`, **déplacés** depuis
  ProduitsFinis.Partage), `DroitsCommuns.cs` (`Consultation = "auto_consultation"`), `AdressesAtelier` (`Reference =
  Api + "/reference"`, `ImageArticle = Api + "/article/image"`) ; `IAtelier` : `StockReferenceAsync`.
- Socle serveur : `Donnees/AtelierDb2.Consultations.cs` (`LignesStockAsync`, `UnitesStockAsync`, **déplacés** ; `ImageArticleAsync`),
  `Services/ReglesConsultationCommunes.cs` (`LongueurArticle`, `LongueurEmplacement`, `DebutEmplacement`, déplacés),
  `Services/ConsultationsAtelier.cs` (`StockReferenceAsync` déplacé de `ProduitsFinisService`, droit `DroitsCommuns.Consultation`,
  paramètres `TYPESTOCKPF`, `DEPOTPRINCIPAL`, `DEPOTSURPLUS` lus par le socle : clés ajoutées à `ParametresTablette`),
  `AtelierModule` : `GET /api/atelier/reference` (déplacé de la famille, même adresse) et `GET /api/atelier/article/image`.
- Socle Partage `Composants/` : `ConsultationReference.razor` (écran commun déplacé depuis `PageConsultationReference` de PPG,
  paramètres : adresse de la fiche d'unité de la version), `ImageArticle.razor` (bouton « Image » puis l'image, ou « Pas d'image
  pour cet article »).
- Familles : `PageConsultationReference.razor` de chaque famille = `@page` + `<ConsultationReference AdresseUnite="…" />` ;
  `ProduitsFinisService.StockReferenceAsync` et l'endpoint de la famille retirés ; `ProduitsFinisHttp` : méthode retirée.
- Coque : `AtelierHttp.StockReferenceAsync`.

**Interfaces :**
- `Task<StockReference> IAtelier.StockReferenceAsync(string article, CancellationToken ct = default)` (contrat inchangé, déplacé).
- `Task<byte[]?> AtelierDb2.ImageArticleAsync(OdbcConnection cnx, int societe, string article, CancellationToken ct)` :
  `SELECT AIMAGE FROM {b}.SPF019 WHERE RSOC = ? AND AARTIC = ?` (comme `articleJPEG.php`) ; null si absent ou vide.
- `GET /api/atelier/article/image?article=` : `image/jpeg`, ou 404 sans corps ; droit `DroitsCommuns.Consultation`.

- [x] **Étape 1, tests** : déplacer dans `NetPrint.Modules.Atelier.Tests` ceux de `ReglesConsultationTests` qui portent sur les
  règles déplacées (`Debut_d_emplacement`) ; ajouter `La_consultation_d_une_reference_est_ouverte_par_le_droit_commun`
  (`DroitsCommuns.Consultation` = `DroitsAtelier.Consultation` = `DroitsStocks.Consultation`).
- [x] **Étape 2** : déplacer le code (même SQL, mêmes messages), ajouter l'image.
- [x] **Étape 3, vérifier (Julien)** : build, tests ; parcours Playwright de PPG vert (consultation d'une référence, même
  adresse) ; tablette PPG : consultation d'une référence identique + bouton « Image » ; tablette StocksArticles : même écran
  (point d'attention 5 : un article sans image).
- [x] **Étape 4** : sur « go commit » : `Atelier : consultation d'une référence et image de l'article dans le socle (lot SA1)`.

### Tâche 3 : fiche d'une unité, réédition et contenu d'un emplacement de StocksArticles

**Fichiers :**
- Socle serveur : `Donnees/AtelierDb2.Unites.cs` : `ColonnesUnite`, `JointuresUnite` (jointures externes, celles de PPG) et
  `LireUnite` **déplacés** de `ProduitsFinisDb2` (protégés) ; records `UniteAtelier`, `FicheUnite`, `ContenuEmplacement`
  déplacés vers le Partage du socle (`Unites.cs`). `ProduitsFinisDb2` les utilise sans changement de requête.
- Famille Stocks articles : `Donnees/StocksArticlesDb2.Consultations.cs` (`FicheAsync` : jointures **internes** sur SPF010,
  AB001, AA0003, aucune condition de statut ; `UnitesEmplacementAsync` : sans filtre de quantité, statuts hors 0 / 5 / 6 / 7,
  tri emplacement, article, SSCC ; `ReediterEtiquetteAsync` : `DOS159NAV` par `QSYS2.QCMDEXC`),
  `Services/ReglesConsultationStocks.cs`, `StocksArticlesService` (`FicheUniteAsync`, `ReediterEtiquetteAsync`,
  `ContenuEmplacementAsync`), endpoints `/unite`, `/etiquette`, `/emplacement` sous l'API de la famille.
- Client de la famille : `PageInformationsUnite.razor`, `PageConsultationEmplacement.razor` (repris de ceux de PPG, sans palette
  groupée), `StocksArticlesHttp`.

**Interfaces :**
- `string ReglesConsultationStocks.Sscc(string saisie, string partieFixe)` : saisie de 9 caractères → `partieFixe + saisie`
  (`partieFixe` vide → `RefusAtelierException` « La partie fixe des SSCC n'est pas paramétrée pour la société (paramètre ATELIER /
  PARTIEFIXESSCC). ») ; autre longueur → saisie telle quelle.
- `string ReglesConsultationStocks.ParametreReedition(int societe, string sscc)` : société sur 4 + SSCC (DOS159NAV, sans profil).
- `Task<FicheUnite> IStocksArticles.FicheUniteAsync(string sscc, …)`, `Task<string> ReediterEtiquetteAsync(string sscc, …)`,
  `Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, …)` ; droit `DroitsStocks.Consultation`.

- [x] **Étape 1, tests** (`ReglesConsultationStocksTests`) : `Sscc_de_9_caracteres_complete_par_la_partie_fixe`
  (`("123456789", "370085211")` → `"370085211123456789"`) ; `Sscc_complet_garde_tel_quel` ; `Partie_fixe_absente_refusee`
  (point d'attention 3) ; `Parametre_de_DOS159NAV` (`(8, "370085211123456789")` → `"0008370085211123456789"`).
- [x] **Étape 2** : déplacer les briques de lecture d'une unité, écrire la famille.
- [x] **Étape 3, vérifier (Julien)** : build, tests, parcours PPG vert ; tablette StocksArticles : fiche d'une unité (scan
  complet et 9 chiffres), unité détruite affichée (point 4), réédition (l'étiquette sort sur l'imprimante de DOS159NAV),
  contenu d'un emplacement, passage de la fiche à partir de la référence et de l'emplacement.
- [x] **Étape 4** : sur « go commit » : `Atelier : consultations de StocksArticles (lot SA1)`.

### Tâche 4 : parcours, paramètres et documentation

**Fichiers :** `tests/NetPrint.Parcours/Atelier/` (parcours en lecture seule de StocksArticles : choix de l'application, menu,
refus des trois consultations, comme `Les_refus_du_serveur_s_affichent` ; variables du compte d'essai de la société 8 à droits
mêlés) ; `db/db2/20261208-1600_SAASPARDEF_atelier_stocks.sql` (en commentaire : les valeurs PRINTOR de la société 8, analyse § 6 ;
pas de nouvelle clé dans ce lot) ; `docs/atelier/stocks-articles/analyse-SA1.md` (règles, écarts au PHP, essais) ; analyse § 7
(SA1 fait) ; guide technique (deux familles, consultation commune) ; avancement ; reste à faire ; `mkdocs.yml`.

- [x] **Étape 1** : parcours et documentation.
- [x] **Étape 2, vérifier (Julien)** : `mkdocs build --strict`, tests, parcours (PPG et StocksArticles).
- [x] **Étape 3** : sur « go commit » : `Atelier : documentation et parcours de StocksArticles (lot SA1)` ; mise à jour de
  `claude/etat-courant.md`.
