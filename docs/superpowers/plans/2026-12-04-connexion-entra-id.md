# Connexion Entra ID — plan de réalisation (NetPrint.Web, Noyau, Socle)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Connexion du bureau par Entra ID (OIDC, SSO), correspondance (tenantId, objectId, société) → profil NetPrint
gérée par un écran d'administration, session revérifiée, formulaire profil + mot de passe fermé en mode `Entra`.

**Architecture:** Le Socle ajoute un schéma OIDC (Microsoft.Identity.Web) qui ne sert qu'à prouver l'identité : au retour
de Microsoft, NetPrint.Web lit tid/oid, résout le profil dans la table `PRTENTU` (Noyau) et ouvre **son propre cookie**
`NetPrint.Session` comme aujourd'hui. Les contrôles profil + société sont sortis d'`EndpointsCompte` vers le Noyau pour
servir aux deux connexions. Le serveur MCP PHP (dépôt `mcp-netprint`) fait l'objet d'un **plan séparé**, écrit après
l'essai de faisabilité (tâche 1), dont les résultats le conditionnent.

**Tech Stack:** .NET 10, Blazor (rendu statique pour la connexion, Interactive Server pour l'administration),
Microsoft.Identity.Web, Microsoft Graph (REST, `User.ReadBasic.All` délégué), DB2 for i (ODBC), xUnit + NSubstitute,
Playwright (`tests/NetPrint.Parcours`).

**Spec:** `docs/superpowers/specs/2026-12-04-connexion-entra-id-design.md` (lire § 5.1, 5.3, 5.5, 5.6 avant toute tâche).

## Global Constraints

- Tout en français : classes, méthodes, messages, commentaires, commits (CLAUDE.md).
- Module → Noyau → Socle ; SQL paramétré (`?`) dans les classes `…Db2` ; écrans minces (règles dans les services).
- Versions NuGet uniquement dans `Directory.Packages.props` (groupe « Connexion Entra ID »).
- Secrets (`Entra:ClientId` n'est pas un secret ; certificat / secret client oui) : user-secrets ou variables
  d'environnement, jamais dans le dépôt.
- Charte : rien chargé à l'ouverture, `<table class="grille">` exportable, pas d'`alert`/`confirm`, pas de barre de
  défilement horizontale.
- Script SQL : `db/db2/AAAAMMJJ-HHMM_<sujet>.sql`, bibliothèque `NP11F` à remplacer, appliqué par son auteur après fusion.
- Refus par défaut pour les droits nouveaux : `PRTENTRA` (accès à l'écran d'administration) et les familles `MCP*`
  — **aucune ligne PRT000P1 = refusé**. `STEssss` et les programmes existants gardent la règle habituelle.
- Mode de connexion `Authentification:Mode` = `IbmI` (défaut, comportement actuel) | `Mixte` | `Entra`.
  La connexion de l'atelier ne change jamais de mode.
- Revérification de la session Entra : **15 minutes** au plus.
- Familles MCP (doivent rester identiques au fichier PHP du plan MCP) : `MCPCA`, `MCPDEVIS`, `MCPCDE`, `MCPFACADE`,
  `MCPPROD`, `MCPACHAT`, `MCPCLIENT`.
- `dotnet test NetPrint_Prototype.slnx` vert avant chaque commit (règles d'architecture comprises).

## Review Focus

1. **Ligne société + ligne « toutes » pour le même utilisateur** : la ligne de la société gagne, même si elle mène à un
   profil différent — test `Resolution_prefere_la_ligne_de_la_societe` (tâche 3).
2. **Profil de la correspondance supprimé d'AI00F ou passé à `**` sur la société après la liaison** : connexion refusée
   avec le message habituel, et session en cours coupée à la revérification — tests tâche 5 et tâche 6.
3. **Organisation désactivée pendant qu'une session est ouverte** : déconnexion au plus tard 15 minutes après —
   test `Revalidation_refuse_si_organisation_inactive` (tâche 6).
4. **Formulaire profil + mot de passe posté directement en mode `Entra`** (sans passer par la page) : refusé ; en `Mixte`
   accepté ; atelier toujours accepté — test tâche 7.
5. **Doublon (tid, oid, société) saisi deux fois à l'administration**, ou objectId mal formé collé depuis le portail
   (espaces, majuscules) : message clair, pas d'exception DB2 ; GUID normalisé en minuscules — tests tâche 3.

---

### Task 1: Essai de faisabilité (jetable, hors code du dépôt)

**Files:**
- Modify: `docs/superpowers/specs/2026-12-04-connexion-entra-id-design.md` (nouvelle section « 9. Résultats de l'essai »)

Pas de TDD : essai manuel, le code d'essai n'est pas gardé (dossier de travail personnel, jamais commité).

- [ ] **Step 1:** Récupérer les identifiants des deux inscriptions d'essai créées par l'administrateur Microsoft
  d'Axilog (fiche « NetPrint – inscriptions Entra ID à créer (essai) ») : « NetPrint (essai) » (web,
  multi-organisations, retour `http://localhost:5100/signin-oidc`) et « NetPrint MCP (essai) » (API exposant
  `mcp.acces`, `requestedAccessTokenVersion = 2`). David, propriétaire, crée lui-même les secrets (user-secrets, jamais
  dans le dépôt).
- [ ] **Step 2:** Connecteur personnalisé claude.ai vers un petit serveur PHP d'essai en PASE, exposé en HTTPS derrière
  l'Apache de `https://mcp.axilog.net` (vérifier qu'il est joignable depuis Internet, pas seulement du réseau interne),
  avec identifiant + secret client déclarés. Noter : paramètre `resource` envoyé ? refusé par Entra (AADSTS) ?
  contournement (identifiant d'application = URL du serveur, ou métadonnées pointant vers un `authorization_servers`
  adapté).
- [ ] **Step 3:** Même essai avec un agent Copilot Studio (connecteur OAuth 2), en mode « authentification de
  l'utilisateur » puis en mode agent autonome / identifiants de l'auteur : noter l'`oid` reçu dans chaque cas.
- [ ] **Step 4:** Vérifier en PASE : extension OpenSSL présente, `composer require firebase/php-jwt` installable,
  vérification RS256 d'un vrai jeton avec les clés `https://login.microsoftonline.com/{tid}/discovery/v2.0/keys`.
- [ ] **Step 5:** Double authentification : dans un jeton d'identité v2 (web) et un jeton d'accès v2 (MCP), relever
  `amr`, `acrs`, `xms_*`. Conclure : contrôle par le jeton possible (quel claim, quelle valeur) ou exigence d'accès
  conditionnel côté client.
- [ ] **Step 6:** Écrire les constats dans la section 9 de la spec ; mettre à jour la tâche 4 de ce plan si le claim MFA
  diffère de `amr` contenant `mfa`. Commit : `Étude Entra : résultats de l'essai de faisabilité`.

---

### Task 2: Tables PRTENTT, PRTENTU, PRTENTH

**Files:**
- Create: `db/db2/20261205-0900_PRTENT_connexion_entra.sql`

- [ ] **Step 1:** Vérifier dans `cartographie-db2\carto_tables.csv` (retro-doc, voir CLAUDE.md) et sur NP11F
  (`SELECT TABLE_NAME FROM QSYS2.SYSTABLES WHERE TABLE_SCHEMA='NP11F' AND TABLE_NAME LIKE 'PRTENT%'`) que `PRTENTT`,
  `PRTENTU`, `PRTENTH` sont libres, et dans PRT000P1 qu'aucun `APGM` ne commence par `MCP` ni ne vaut `PRTENTRA`.
  Sinon choisir d'autres noms et les reporter dans la spec et ce plan.
- [ ] **Step 2:** Écrire le script, sur le modèle de `db/db2/20261111-1800_NEGIMPM_modeles_import.sql` (en-tête,
  `LABEL ON`, commentaire par colonne) :
  - `PRTENTT` : `ETID CHAR(36) NOT NULL PRIMARY KEY`, `ENOM VARCHAR(80) NOT NULL`, `EACTIF CHAR(1) NOT NULL DEFAULT 'O'`.
  - `PRTENTU` : `ETID CHAR(36)`, `EOID CHAR(36)`, `RSOC NUMERIC(4,0)` (0 = toutes les autres), `RPRF CHAR(10)`,
    `ENOMU VARCHAR(120)`, `ECREE TIMESTAMP DEFAULT CURRENT TIMESTAMP`, `ECREEP CHAR(10)`, `EUTIL TIMESTAMP` (nullable),
    `PRIMARY KEY (ETID, EOID, RSOC)`.
  - `PRTENTH` (historique, spec § 5.6 point 1) : `HID INTEGER GENERATED ALWAYS AS IDENTITY`, `HDATE TIMESTAMP`,
    `HPROF CHAR(10)` (auteur), `HACTION CHAR(1)` (A ajout, M modification, S suppression, O organisation),
    `HAVANT VARCHAR(400)`, `HAPRES VARCHAR(400)`.
  - En commentaires : `STRJRNPF … IMAGES(*BOTH)` pour les trois tables ; `GRTOBJAUT` : `*PUBLIC *EXCLUDE`, `*CHANGE`
    au compte de service de NetPrint.Web, `*USE` sur PRTENTT/PRTENTU au compte du serveur MCP.
- [ ] **Step 3:** Commit : `Connexion Entra : tables PRTENTT, PRTENTU, PRTENTH (script daté)`.

---

### Task 3: Noyau — correspondances, résolution du profil, contrôles de saisie

**Files:**
- Create: `src/NetPrint.Noyau/Utilisateurs/CorrespondancesEntra.cs` (records, `ResolutionProfil`, `ControleCorrespondance`)
- Create: `src/NetPrint.Noyau/Utilisateurs/CorrespondancesEntraDb2.cs`
- Modify: `src/NetPrint.Noyau/NoyauModule.cs` (enregistrement scoped)
- Create: `tests/NetPrint.Noyau.Tests/NetPrint.Noyau.Tests.csproj` (xUnit, NSubstitute, références Socle + Noyau ;
  l'ajouter à `NetPrint_Prototype.slnx`)
- Test: `tests/NetPrint.Noyau.Tests/CorrespondancesEntraTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record OrganisationEntra(string Tenant, string Nom, bool Active);
  public sealed record CorrespondanceEntra(string Tenant, string Objet, int Societe, string Profil,
      string NomUtilisateur, DateTime CreeLe, string CreePar, DateTime? UtiliseLe);
  public sealed record CriteresCorrespondances(string? Tenant, string? Profil, string? Nom, int? Societe);
  public static class ResolutionProfil
  {
      public const int ToutesSocietes = 0;
      public static string? Profil(IEnumerable<CorrespondanceEntra> lignes, int societe);   // ligne de la société, sinon ligne 0, sinon null
  }
  public static class ControleCorrespondance
  {
      public static string? NormaliserGuid(string? saisie);          // trim, minuscules, format GUID « D » ; null si invalide
      public static IReadOnlyList<string> Erreurs(string? tenant, string? objet, int societe, string? profil);
  }
  public interface ICorrespondancesEntra
  {
      Task<OrganisationEntra?> OrganisationAsync(string tenant, CancellationToken ct = default);
      Task<IReadOnlyList<OrganisationEntra>> OrganisationsAsync(CancellationToken ct = default);
      Task EnregistrerOrganisationAsync(OrganisationEntra o, string auteur, CancellationToken ct = default);
      Task<IReadOnlyList<CorrespondanceEntra>> LignesAsync(string tenant, string objet, CancellationToken ct = default);
      Task<IReadOnlyList<CorrespondanceEntra>> RechercherAsync(CriteresCorrespondances c, CancellationToken ct = default);
      Task<string?> AjouterAsync(CorrespondanceEntra c, string auteur, CancellationToken ct = default);   // message d'erreur ou null
      Task<string?> ModifierAsync(CorrespondanceEntra avant, int societe, string profil, string auteur, CancellationToken ct = default);
      Task SupprimerAsync(CorrespondanceEntra c, string auteur, CancellationToken ct = default);
      Task MarquerUtilisationAsync(string tenant, string objet, int societe, CancellationToken ct = default);
  }
  ```

- [ ] **Step 1: Tests qui échouent** (`CorrespondancesEntraTests.cs`)
  ```csharp
  [Fact] public void Resolution_prefere_la_ligne_de_la_societe()
  // lignes : (soc 0 → "DLP"), (soc 8 → "DLP8") ; Profil(lignes, 8) == "DLP8" ; Profil(lignes, 31) == "DLP"
  [Fact] public void Resolution_sans_ligne_ni_toutes_donne_null()
  // lignes : (soc 8 → "DLP8") ; Profil(lignes, 31) == null ; Profil([], 8) == null
  [Fact] public void NormaliserGuid_accepte_majuscules_et_espaces()
  // " 3F2504E0-4F89-11D3-9A0C-0305E82C3301 " → "3f2504e0-4f89-11d3-9a0c-0305e82c3301" ; "abc" → null ; "" → null
  [Fact] public void Erreurs_signale_chaque_zone()
  // Erreurs("x", "y", 10000, "PROFILTROPLONG") contient 4 messages ; Erreurs(guid, guid, 0, "DLP") est vide
  ```
- [ ] **Step 2:** `dotnet test tests/NetPrint.Noyau.Tests` → échec de compilation (types absents).
- [ ] **Step 3:** Écrire `CorrespondancesEntra.cs` (records, `ResolutionProfil`, `ControleCorrespondance`).
- [ ] **Step 4:** Tests de l'étape 1 verts.
- [ ] **Step 5:** Écrire `CorrespondancesEntraDb2` (interne, `BaseDb2.Connexion`, SQL paramétré, GUID stockés en
  minuscules) :
  - `AjouterAsync` : `SQLSTATE 23505` → « Cet utilisateur a déjà un profil pour cette société. » ;
  - chaque écriture (ajout, modification, suppression, organisation) écrit aussi une ligne `PRTENTH`
    **dans la même transaction** (avant/après = `societe;profil` ou `nom;actif`) ;
  - `RechercherAsync` : `FETCH FIRST 10001 ROWS ONLY` (garde-fou charte, l'écran affiche « plus de 10 000 lignes »).
- [ ] **Step 6:** Test d'écriture DB2 **opt-in** (même attribut que les autres tests d'écriture NP11F), tenant fictif
  `00000000-0000-0000-0000-00000000e2e2` : ajout, doublon refusé, lecture, suppression, historique présent ; nettoie
  ses lignes (PRTENTU, PRTENTH) en fin de test.
- [ ] **Step 7:** `dotnet test NetPrint_Prototype.slnx` vert. Commit : `Connexion Entra : correspondances (Noyau)`.

---

### Task 4: Socle — schéma OIDC, mode de connexion, identité Entra, claims de session

**Files:**
- Modify: `Directory.Packages.props` (groupe « Connexion Entra ID » : `Microsoft.Identity.Web` en version 10.x stable
  la plus récente, `Microsoft.Identity.Web.TokenCache` si nécessaire)
- Modify: `src/NetPrint.Socle/NetPrint.Socle.csproj`
- Create: `src/NetPrint.Socle/Session/ConnexionEntra.cs`
- Modify: `src/NetPrint.Socle/Session/AuthentificationNetPrint.cs` (appel conditionnel)
- Modify: `src/NetPrint.Socle/Session/SessionNetPrint.cs` (claims tid / oid / vérifié le)
- Test: `tests/NetPrint.Socle.Tests/ConnexionEntraTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public enum ModeConnexion { IbmI, Mixte, Entra }
  public sealed record ReglagesEntra(ModeConnexion Mode, string ClientId, bool ExigerMfaDansLeJeton, TimeSpan Revalidation)
  {
      public static ReglagesEntra Lire(IConfiguration config);   // Authentification:Mode, Entra:ClientId, Entra:ExigerMfa (défaut true), revalidation 15 min
      public bool EntraActif => Mode != ModeConnexion.IbmI;
  }
  public sealed record IdentiteEntra(string Tenant, string Objet, string Nom, bool Mfa)
  {
      public static IdentiteEntra? Lire(ClaimsPrincipal externe);   // tid/oid en forme courte ou longue (…/tenantid, …/objectidentifier), GUID normalisés ; null si absent
  }
  public static class ConnexionEntra
  {
      public const string Schema = "Entra";              // OIDC
      public const string SchemaExterne = "Entra.Externe"; // cookie temporaire du retour Microsoft
      public static WebApplicationBuilder AjouterConnexionEntra(this WebApplicationBuilder builder, ReglagesEntra r);
  }
  // SessionNetPrint : ClaimTenant = "tid", ClaimObjet = "oid", ClaimVerifieLe = "verifieLe" (ISO 8601 UTC)
  public static IdentiteEntra? IdentiteEntraSession(this ClaimsPrincipal u);  // null pour une session IBM i ou atelier
  public static Task OuvrirAsync(HttpContext http, UtilisateurConnecte u, bool resterConnecte, bool atelier = false,
      IdentiteEntra? entra = null);   // paramètre ajouté, appels existants inchangés
  ```

- [ ] **Step 1: Tests qui échouent** (`ConnexionEntraTests.cs`)
  ```csharp
  [Fact] public void Lire_identite_claims_courts()      // "tid","oid","name","amr"=["pwd","mfa"] → Mfa true, GUID en minuscules
  [Fact] public void Lire_identite_claims_longs()       // http://schemas.microsoft.com/identity/claims/tenantid et …/objectidentifier
  [Fact] public void Lire_identite_sans_oid_donne_null()
  [Fact] public void Lire_identite_sans_mfa()           // "amr"=["pwd"] → Mfa false
  [Fact] public void Reglages_par_defaut_mode_IbmI()    // config vide → IbmI, EntraActif false, Revalidation 15 min
  [Fact] public void Session_porte_tid_et_oid()         // principal construit comme OuvrirAsync → IdentiteEntraSession() égal
  ```
  (Si la tâche 1 a établi un autre claim MFA, adapter les deux tests MFA à ce claim.)
- [ ] **Step 2:** Tests en échec (compilation).
- [ ] **Step 3:** Implémenter. `AjouterConnexionEntra` : `AddMicrosoftIdentityWebApp` sur le schéma `Entra`, autorité
  `https://login.microsoftonline.com/organizations/v2.0`, `SignInScheme = SchemaExterne` (cookie de 10 minutes),
  identifiant de certificat lu dans `Entra:Certificat` (empreinte, magasin du serveur) ou secret en développement,
  validation de l'émetteur multi-organisations activée (le contrôle de la liste PRTENTT se fait au retour, tâche 5),
  `EnableTokenAcquisitionToCallDownstreamApi` + cache en mémoire (pour Graph, tâche 8). Rien n'est enregistré si
  `EntraActif` est faux : le mode `IbmI` reste identique à aujourd'hui.
- [ ] **Step 4:** Tests verts ; `dotnet test NetPrint_Prototype.slnx` vert.
- [ ] **Step 5:** Commit : `Connexion Entra : schéma OIDC et identité Entra (Socle)`.

---

### Task 5: Contrôle d'accès commun et ouverture de session Entra

**Files:**
- Create: `src/NetPrint.Noyau/Utilisateurs/ControleAcces.cs` (contrôles sortis de `EndpointsCompte.VerifierConnexionAsync`)
- Create: `src/NetPrint.Noyau/Utilisateurs/ConnexionEntraService.cs`
- Modify: `src/NetPrint.Web/Compte/EndpointsCompte.cs` (utilise `ControleAcces` ; garde la vérification du mot de passe)
- Modify: `src/NetPrint.Web/Compte/EndpointsAtelier.cs` (idem)
- Create: `src/NetPrint.Web/Compte/EndpointsEntra.cs`
- Create: `src/NetPrint.Web/Composants/Pages/ChoixSociete.razor` (`@page "/connexion/societe"`, rendu statique, formulaire posté)
- Modify: `src/NetPrint.Web/Composants/Pages/Connexion.razor`, `src/NetPrint.Web/Program.cs`
- Test: `tests/NetPrint.Noyau.Tests/ConnexionEntraServiceTests.cs`

**Interfaces:**
- Consumes: `ICorrespondancesEntra`, `ResolutionProfil` (tâche 3) ; `IdentiteEntra`, `ReglagesEntra`,
  `SessionNetPrint.OuvrirAsync(..., entra)` (tâche 4) ; `IUtilisateurs`, `ISocietes`, `IDroitsSocietes` existants.
- Produces:
  ```csharp
  public sealed class ControleAcces(IUtilisateurs utilisateurs, ISocietes societes, IDroitsSocietes droits, ILogger<ControleAcces> log)
  {
      // Mêmes messages qu'aujourd'hui (« Votre profil n'est pas déclaré dans NetPrint… », société inconnue / non autorisée)
      public Task<(string? Erreur, string? NomSociete)> VerifierProfilEtSocieteAsync(string profil, int societe, CancellationToken ct = default);
  }
  public abstract record PreparationConnexionEntra
  {
      public sealed record Refus(string Message) : PreparationConnexionEntra;
      public sealed record ChoixSociete(IReadOnlyList<(int Societe, string Nom)> Societes, int? Proposee) : PreparationConnexionEntra;
  }
  public sealed class ConnexionEntraService(ICorrespondancesEntra correspondances, ControleAcces controle, ISocietes societes,
      IDroitsSocietes droits, ReglagesEntra reglages)
  {
      public Task<PreparationConnexionEntra> PreparerAsync(IdentiteEntra id, int? derniereSociete, CancellationToken ct = default);
      public Task<(string? Erreur, UtilisateurConnecte? Utilisateur)> OuvrirAsync(IdentiteEntra id, int societe, CancellationToken ct = default);
  }
  ```

- [ ] **Step 1: Tests qui échouent** (`ConnexionEntraServiceTests.cs`, NSubstitute)
  ```csharp
  [Fact] public async Task Organisation_absente_refusee()       // OrganisationAsync → null : Refus, message contient « organisation »
  [Fact] public async Task Organisation_inactive_refusee()
  [Fact] public async Task Sans_correspondance_message_avec_objectId()   // Refus.Message contient id.Objet et « administrateur »
  [Fact] public async Task Mfa_exigee_absente_refusee()         // ExigerMfaDansLeJeton true, id.Mfa false → Refus « double authentification »
  [Fact] public async Task Choix_des_societes()                 // lignes (8 → A), (0 → B) ; B autorisé sur 8, 9, 31 (IDroitsSocietes) → sociétés 8, 9, 31 ; 8 via A
  [Fact] public async Task Ouvrir_profil_resolu_et_controle()   // societe 8 → profil A, ControleAcces appelé avec ("A", 8)
  [Fact] public async Task Ouvrir_profil_retire_d_AI00F_refuse()   // ExisteAsync false → Erreur « pas déclaré dans NetPrint »
  [Fact] public async Task Ouvrir_societe_sans_ligne_refusee()  // lignes (8 → A) seulement ; societe 31 → Erreur
  ```
  Liste des sociétés « toutes » : les sociétés de `ISocietes` (lecture AA0007) pour lesquelles
  `IDroitsSocietes.ProfilAutoriseAsync(s, profilLigne0)` est vrai, plus les sociétés des lignes explicites.
- [ ] **Step 2:** Tests en échec.
- [ ] **Step 3:** Implémenter `ControleAcces` (déplacement des étapes 2 et 3 de `VerifierConnexionAsync`, messages
  inchangés) et `ConnexionEntraService`. `EndpointsCompte` et `EndpointsAtelier` appellent `ControleAcces` après la
  vérification du mot de passe ; le parcours `Un_profil_absent_d_AI00F_est_refuse` doit rester vert.
- [ ] **Step 4:** `EndpointsEntra` :
  - `GET /compte/entra?retour=` → `Challenge(Schema)` avec `RedirectUri = /compte/entra/retour?retour=…` (retour local seulement, `RetourLocal`) ;
  - `GET /compte/entra/retour` → lit `SchemaExterne`, `IdentiteEntra.Lire`, `PreparerAsync` (dernière société : cookie
    `NetPrint.DerniereSociete`) ; `Refus` → `/connexion?erreur=…` ; une seule société → ouvre directement ; sinon
    `/connexion/societe` ;
  - `POST /compte/entra/societe` (antiforgery) → `OuvrirAsync`, `SessionNetPrint.OuvrirAsync(..., entra: id)`,
    `SignOutAsync(SchemaExterne)`, `MarquerUtilisationAsync`, journal `Connexion Entra de {Profil}, société {Societe}`.
- [ ] **Step 5:** `Connexion.razor` : mode `Entra` → redirection immédiate vers `/compte/entra` (SSO) sauf s'il y a un
  `erreur` à afficher (alors bouton « Se connecter avec Microsoft ») ; `Mixte` → bouton Microsoft + formulaire actuel ;
  `IbmI` → inchangé. `ChoixSociete.razor` : liste des sociétés (code, nom), la proposée présélectionnée, bouton Entrer.
- [ ] **Step 5 bis:** Changement de société (`EndpointsCompte.ParametresAsync`, page Paramètres) : pour une session
  portant une identité Entra, la nouvelle société passe par `ConnexionEntraService.OuvrirAsync` (le profil peut changer
  avec la société) et la session est rouverte avec ce profil ; session IBM i : inchangé. Test
  `Changer_de_societe_change_de_profil` dans `ConnexionEntraServiceTests` (lignes 8 → A, 31 → B ; Ouvrir(31) → B).
- [ ] **Step 6:** `dotnet test NetPrint_Prototype.slnx` vert ; lancer `src/NetPrint.Web` en `Mixte` avec l'inscription
  d'essai de la tâche 1 et une correspondance de test : connexion SSO, choix de société, écrans accessibles.
- [ ] **Step 7:** Commit : `Connexion Entra : ouverture de session par Microsoft (Web, Noyau)`.

---

### Task 6: Revérification de la session (15 minutes)

**Files:**
- Create: `src/NetPrint.Socle/Session/RevalidationSession.cs`
- Modify: `src/NetPrint.Socle/Session/AuthentificationNetPrint.cs` (`o.Events.OnValidatePrincipal`)
- Create: `src/NetPrint.Noyau/Utilisateurs/ControleSessionEntra.cs` (implémentation, enregistrée dans `NoyauModule`)
- Test: `tests/NetPrint.Socle.Tests/RevalidationSessionTests.cs`, `tests/NetPrint.Noyau.Tests/ControleSessionEntraTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public interface IControleSessionEntra   // Socle (le Socle ne voit pas le Noyau)
  {
      Task<bool> ToujoursAutoriseeAsync(IdentiteEntra id, string profil, int societe, CancellationToken ct = default);
  }
  public static class RevalidationSession
  {
      public static bool EstDue(DateTimeOffset? verifieLe, DateTimeOffset maintenant, TimeSpan intervalle);  // null → due
  }
  ```

- [ ] **Step 1: Tests qui échouent**
  ```csharp
  [Fact] public void Due_apres_15_minutes()             // verifieLe = t, maintenant = t+15 min 1 s → true ; t+14 min → false ; null → true
  [Fact] public async Task Revalidation_refuse_si_organisation_inactive()
  [Fact] public async Task Revalidation_refuse_si_correspondance_supprimee()
  [Fact] public async Task Revalidation_refuse_si_profil_change()   // la ligne mène maintenant à un autre profil
  [Fact] public async Task Revalidation_refuse_si_societe_interdite()  // ControleAcces renvoie une erreur
  [Fact] public async Task Revalidation_accepte_sinon()
  ```
- [ ] **Step 2:** Tests en échec.
- [ ] **Step 3:** Implémenter. `OnValidatePrincipal` : session sans identité Entra (IBM i, atelier) → rien ; sinon si
  `EstDue` → `ToujoursAutoriseeAsync` ; faux → `RejectPrincipal()` + `SignOutAsync` ; vrai → nouveau claim
  `verifieLe` et `ShouldRenew = true`. Erreur DB2 pendant la revérification : on laisse la session (journal d'erreur),
  comme `ModulesAutorises` quand les droits sont illisibles.
- [ ] **Step 4:** `dotnet test NetPrint_Prototype.slnx` vert. Commit : `Connexion Entra : revérification de la session`.

---

### Task 7: Fermeture du formulaire en mode Entra et limiteur de tentatives (M7)

**Files:**
- Modify: `src/NetPrint.Web/Compte/EndpointsCompte.cs`, `src/NetPrint.Web/Compte/EndpointsAtelier.cs`,
  `src/NetPrint.Web/Program.cs`
- Test: `tests/NetPrint.Architecture.Tests/ReglesConnexion.cs` (règle sur les points d'entrée) et
  `tests/NetPrint.Parcours/ConnexionTests.cs`

- [ ] **Step 1: Tests qui échouent**
  - `ReglesConnexion.Formulaire_du_bureau_refuse_en_mode_Entra` : appel direct de la méthode de décision
    `EndpointsCompte.FormulaireAutorise(ModeConnexion)` → `IbmI` vrai, `Mixte` vrai, `Entra` faux.
  - `ReglesConnexion.Points_de_connexion_limites` : les points `POST /compte/connexion` et
    `POST <CompteAtelier>/connexion` portent la stratégie de limitation `"connexion"` (lecture des métadonnées des
    points d'entrée via `WebApplicationFactory` ou, à défaut, constante partagée vérifiée par réflexion).
- [ ] **Step 2:** Tests en échec.
- [ ] **Step 3:** `FormulaireAutorise` + refus (`/connexion?erreur=La connexion par profil et mot de passe est fermée :
  utilisez votre compte Microsoft.`) ; `AddRateLimiter` stratégie `"connexion"` : fenêtre fixe, **5 essais par minute
  et par adresse IP**, réponse 429 redirigée vers la page de connexion avec « Trop d'essais, réessayez dans une
  minute. » ; appliquée aux deux points de connexion (bureau et atelier).
- [ ] **Step 4:** `dotnet test NetPrint_Prototype.slnx` vert. Commit : `Connexion : formulaire fermé en mode Entra, limite des tentatives`.

---

### Task 8: Écran d'administration des connexions Microsoft

**Files:**
- Modify: `src/NetPrint.Noyau/Utilisateurs/DroitsProgrammes.cs` (lecture « ligne explicite »)
- Create: `src/NetPrint.Noyau/Utilisateurs/AdministrationEntraService.cs`, `src/NetPrint.Noyau/Utilisateurs/FamillesMcp.cs`
- Create: `src/NetPrint.Socle/Session/AnnuaireEntra.cs` (Graph)
- Create: `src/NetPrint.Web/Composants/Pages/AdministrationEntra.razor` (`@page "/administration/connexions"`)
- Modify: `src/NetPrint.Web/Composants/Layout/MainLayout.razor` (entrée du menu utilisateur, comme « Journal des incidents »)
- Test: `tests/NetPrint.Noyau.Tests/AdministrationEntraServiceTests.cs`, `tests/NetPrint.Parcours/AdministrationEntraTests.cs`

**Interfaces:**
- Consumes: `ICorrespondancesEntra`, `ControleCorrespondance` (tâche 3) ; `IUtilisateurs` ; `IUtilisateurCourant`.
- Produces:
  ```csharp
  // IDroitsProgrammes : nouvelle méthode, null = aucune ligne (ni profil ni groupe)
  Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default);
  public static class FamillesMcp
  {
      public static readonly IReadOnlyList<(string Programme, string Libelle)> Toutes;   // les 7 de Global Constraints
      public const string ProgrammeAdministration = "PRTENTRA";
  }
  public sealed record UtilisateurAnnuaire(string Objet, string Nom, string Adresse);
  public interface IAnnuaireEntra   // Socle
  {
      bool Disponible { get; }   // faux en mode IbmI / démo
      Task<IReadOnlyList<UtilisateurAnnuaire>> RechercherAsync(string texte, CancellationToken ct = default);
      // GET https://graph.microsoft.com/v1.0/users?$search="displayName:{texte}" OR "mail:{texte}"&$select=id,displayName,mail,userPrincipalName&$top=25
      // en-tête ConsistencyLevel: eventual ; jeton délégué User.ReadBasic.All de l'administrateur (consentement incrémental)
  }
  public sealed record DroitsResultants(IReadOnlyList<(int Societe, string Nom)> Societes,
      IReadOnlyList<(string Programme, string Libelle, OptionsProgramme? Options)> FamillesMcp);
  public sealed class AdministrationEntraService(...)
  {
      public Task<bool> AutoriseAsync(CancellationToken ct = default);   // PRTENTRA : ligne explicite et Total ≠ « ** »
      public Task<IReadOnlyList<CorrespondanceEntra>> RechercherAsync(CriteresCorrespondances c, CancellationToken ct = default);
      public Task<string?> AjouterAsync(string tenant, string objet, string nom, int societe, string profil, CancellationToken ct = default);
      public Task<string?> ModifierAsync(CorrespondanceEntra avant, int societe, string profil, CancellationToken ct = default);
      public Task SupprimerAsync(CorrespondanceEntra c, CancellationToken ct = default);
      public Task<IReadOnlyList<OrganisationEntra>> OrganisationsAsync(CancellationToken ct = default);
      public Task EnregistrerOrganisationAsync(OrganisationEntra o, CancellationToken ct = default);
      public Task<DroitsResultants> DroitsAsync(CorrespondanceEntra c, CancellationToken ct = default);
  }
  ```
  Chaque méthode d'écriture refuse (`UnauthorizedAccessException`) si `AutoriseAsync` est faux — contrôle dans le
  service, pas seulement à l'écran. L'auteur est le profil de `IUtilisateurCourant`.

- [ ] **Step 1: Tests qui échouent** (`AdministrationEntraServiceTests.cs`)
  ```csharp
  [Fact] public async Task Sans_ligne_PRTENTRA_refuse()           // LireExplicitesAsync → null : AutoriseAsync false, AjouterAsync lève
  [Fact] public async Task Ligne_PRTENTRA_a_etoiles_refuse()
  [Fact] public async Task Ajouter_profil_absent_d_AI00F_refuse() // message « profil inconnu »
  [Fact] public async Task Ajouter_normalise_les_guid()           // objet saisi en majuscules → stocké en minuscules
  [Fact] public async Task Droits_familles_sans_ligne_affichees_refusees()  // LireExplicitesAsync null → Options null (affiché « Refusé (aucune ligne) »)
  ```
  et dans `tests/NetPrint.Socle.Tests` (ou un test DB2 opt-in) `LireExplicitesAsync` : profil sans ligne ni groupe → null.
- [ ] **Step 2:** Tests en échec.
- [ ] **Step 3:** Implémenter `LireExplicitesAsync` (même SQL que `LireAsync`, null au lieu d'`Aucune`), `FamillesMcp`,
  `AdministrationEntraService`, `AnnuaireEntra` (`ITokenAcquisition.GetAccessTokenForUserAsync(["User.ReadBasic.All"])` ;
  `MicrosoftIdentityWebChallengeUserException` → l'écran propose « Autoriser la recherche dans l'annuaire »
  qui relance la connexion Microsoft avec ce droit).
- [ ] **Step 4:** Écran `AdministrationEntra.razor` (Interactive Server, modèle : `PageJournalIncidents.razor`) :
  refus affiché si `AutoriseAsync` faux ; deux onglets.
  - **Correspondances** : critères (organisation, profil, nom, société) + Rechercher ; `<table class="grille">` :
    organisation, nom, objectId, société (« Toutes » pour 0), profil, liée le, par, dernière utilisation ; actions
    Ajouter / Modifier / Supprimer (confirmation dans l'écran) / Droits résultants.
  - **Ajouter** : recherche annuaire si `Disponible` (organisation = celle de l'administrateur), sinon saisie de
    l'organisation et de l'objectId ; société ; profil avec la liste de choix F4 des profils existante (`IListesDeChoix`).
  - **Organisations** : grille, ajout, activer / désactiver (avertissement dans l'écran : « coupe l'accès de tous ses
    utilisateurs, web et MCP »).
  - **Droits résultants** : sociétés accessibles et familles MCP (Autorisé / Refusé (aucune ligne) / options `**`).
  - Menu utilisateur : « Connexions Microsoft », visible seulement si `AutoriseAsync`.
- [ ] **Step 5:** Parcours Playwright `AdministrationEntraTests` (`[FactParcoursDemo]`) : ouvrir l'écran, la grille est
  vide à l'ouverture, ajouter une correspondance de test (tenant fictif de la tâche 3), la retrouver, la supprimer.
  Si le mode démo n'a pas de ligne `PRTENTRA`, le parcours vérifie le message de refus à la place et le note.
- [ ] **Step 6:** `dotnet test NetPrint_Prototype.slnx` vert. Commit : `Connexion Entra : écran d'administration des connexions Microsoft`.

---

### Task 9: Documentation et suivi

**Files:**
- Create: `docs/guide-technique/fondations/connexion-entra.md` (inscriptions Entra à créer chez un client, consentement
  administrateur, certificat, `Authentification:Mode`, passage `IbmI` → `Mixte` → `Entra`, exigence MFA / accès
  conditionnel selon la tâche 1, création des lignes PRT000P1 `PRTENTRA` et `MCP*`, droits de l'objet sur les tables)
- Modify: `docs/decisions.md` (ligne « Connexion » : Entra ID), `docs/avancement.md` (ligne Noyau et Socle),
  `docs/suivi-prod/a-faire/<page du Noyau>.md`, `mkdocs.yml` si la navigation est explicite

- [ ] **Step 1:** Écrire / mettre à jour les fichiers (ne pas toucher aux fichiers non suivis de `docs/`).
- [ ] **Step 2:** Commit : `Connexion Entra : guide technique et suivi`.

---

## Suite : plan du serveur MCP (dépôt `mcp-netprint`)

À écrire **après la tâche 1**, dans `D:\dvp\mcp-netprint\docs\superpowers\plans\`, à partir des § 5.4 et 5.6 de la spec
et des résultats de l'essai : métadonnées de ressource protégée, vérification RS256 (`firebase/php-jwt`), `MCP_AUTH`,
HTTPS obligatoire en mode `entra`, table outil → famille (refus de tout outil absent), droits par appel (périmètre →
profil → AI00F → `STEssss` → famille, refus par défaut), cache 5 minutes, journal par appel, tests avec jetons forgés.
