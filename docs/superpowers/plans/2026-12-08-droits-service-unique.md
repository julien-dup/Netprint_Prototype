# Droits : service unique et module pilote (étape 1 du chantier Administration) — plan de réalisation

> **Pour les agents :** SOUS-COMPÉTENCE REQUISE : superpowers:subagent-driven-development (recommandé) ou
> superpowers:executing-plans, tâche par tâche. Les étapes sont des cases à cocher (`- [ ]`).

**But :** tous les contrôles de droits des Commandes passent par un service unique `IDroits`, avec des noms de droits
neufs, sans rien changer à ce que les utilisateurs peuvent faire.

**Architecture :** les modules déclarent leurs droits (Socle) avec leur traduction vers l'ancien système ; le Noyau
porte `IDroits`, qui interroge une source choisie par le réglage `Droits:Modele`. Seule la source `Ancien` existe
dans ce lot (PRT000P1, B000F). Les Commandes sont le module pilote : elles prouvent la forme des déclarations, qui
servira ensuite à tous les autres modules (un lot par module).

**Technique :** .NET 10, xUnit, NSubstitute (déjà dans `NetPrint.Noyau.Tests`), ODBC IBM i, tests DB2 en lecture
seule par l'attribut `FactDb2` existant.

**Spec :** `docs/superpowers/specs/2026-12-08-administration-droits-design.md` (§ 5.3, § 5.5, § 5.6, § 5.10 étapes 1
et 2). Hors de ce plan : modèle neuf, écrans d'administration, reprise, autres modules (plans suivants).

## Contraintes générales

- Tout en français (code, messages, commentaires, commits). Dépendances : Module → Noyau → Socle.
- SQL paramétré, dans des classes `…Db2`. NP11F : **lecture seule** dans ce lot, aucune écriture, aucun script SQL.
- **Comportement des droits identique** en position `Ancien` : même réponse qu'aujourd'hui pour chaque profil.
  Seuls changent le type de l'exception de refus et, pour une API, le code 403.
- `Droits:Modele` : absent ou `Ancien` → source ancienne ; `Nouveau` → l'application refuse de démarrer avec
  « Droits:Modele = Nouveau : le nouveau modèle n'est pas encore disponible. » ; autre valeur → refus de démarrer
  avec « Droits:Modele inconnu : « … » (Ancien ou Nouveau). ».
- Aucune fonction nouvelle pour la position `Ancien` (pas de niveau, pas de portée réglable).
- Avant chaque commit : `dotnet build NetPrint_Prototype.slnx` et `dotnet test NetPrint_Prototype.slnx`. Deux
  échecs connus, sans rapport, sont tolérés : `Outil_8206_comme_POutil`, `Elements_reels_acceptes_par_SPMACH`.
- Ne jamais faire `git add docs` ni `git add -A` : ajouter les fichiers par leur chemin.
- Commandes en PowerShell (Git Bash est cassé sur ce poste).

## Décisions prises pour ce lot (à défaut de réponse dans la spec)

- **Lecture des droits impossible, position `Ancien`** : comme aujourd'hui. Un contrôle de service laisse remonter
  l'exception ; le masquage des modules (`ModulesAutorises`) garde le module affiché. Le refus sur échec de lecture
  (spec § 5.6) vient avec la position `Nouveau`.
- **Cache** : aucun dans `IDroits` en position `Ancien` (PRT000P1 est relu à chaque contrôle, comme aujourd'hui).
  `ModulesAutorises` garde sa mémoire par circuit.
- **Mode démo sans base** : inchangé, par `IDroitsProgrammes` (tout permis, sauf les droits à refus par défaut).
- **Journal au démarrage** : une ligne d'information « Droits : modèle Ancien (PRT000P1) ». Elle deviendra un
  avertissement quand la position `Nouveau` existera (étape 3).
- **Refus** : `AccesRefuseException` hérite de `RegleMetierException`. Les écrans, qui attrapent déjà
  `RegleMetierException`, affichent le message de refus comme aujourd'hui ; les API le traduisent en 403.
- **« Solder une commande »** devient un droit à part (`commandes.solder`), traduit vers la même option que la
  création : même réponse aujourd'hui, droit distinct demain.
- **Droits `AUTO_*` des tablettes** : la forme de traduction `Atelier` est déclarée ; sa lecture est écrite avec la
  conversion du module Atelier (`NotSupportedException` d'ici là).

## Points de vigilance pour la relecture

1. Profil qui a une ligne personnelle **et** une ligne de groupe sur `DOS500C` : la personnelle remplace celle du
   groupe (test d'équivalence, tâche 5).
2. Profil sans aucune ligne `DOS500C` : tout est permis ; sans ligne `DOS901` : forçage refusé (tâches 2 et 5).
3. Profil limité (`ILIMIT = 'O'`) sans représentant, et profil absent de B000F : même portée qu'aujourd'hui (tâche 5).
4. Code de droit inconnu ou déclaré deux fois : erreur de programmation visible au démarrage ou au premier appel,
   jamais un « permis » silencieux (tâche 2).
5. Un refus levé dans un écran des Commandes s'affiche dans l'écran, pas dans « Cet écran a rencontré une erreur »
   (tâches 1 et 4).

---

### Tâche 1 : déclarations de droits (Socle)

**Fichiers**
- Créer : `src/NetPrint.Socle/Droits/Droit.cs`, `src/NetPrint.Socle/Droits/Portee.cs`
- Modifier : `src/NetPrint.Socle/Modules/DescriptionModule.cs`, `src/NetPrint.Socle/Communs.cs`
- Tests : `tests/NetPrint.Socle.Tests/Droits/DroitTests.cs`

**Interfaces produites** (namespace `NetPrint.Socle.Droits`)

```csharp
public sealed record Droit(string Code, string Libelle, string Groupe, TraductionAncienne Ancien, bool SensiblePortee = false);

public abstract record TraductionAncienne
{
    // Option 1 à 8 d'un programme PRT000P1 ; pas de ligne = permis
    public sealed record Option(string Programme, int Rang) : TraductionAncienne;
    // Accès à un module : refusé si l'un des programmes a l'option Total à « ** » ; pas de ligne = permis
    public sealed record AucunTotal(params string[] Programmes) : TraductionAncienne;
    // Refus par défaut : permis seulement s'il existe une ligne dont l'option Total n'est pas « ** »
    public sealed record LigneExigee(string Programme) : TraductionAncienne;
    public sealed record ToujoursPermis : TraductionAncienne;
    // Droit AUTO_* de USERS_TAB (tablettes), lu avec la conversion du module Atelier
    public sealed record Atelier(string Colonne) : TraductionAncienne;
}

// Portée des données commerciales : Limitee = « mes dossiers », ceux de Representant (null = ne voit rien)
public sealed record Portee(bool Limitee, int? Representant)
{
    public static readonly Portee Tout = new(false, null);
}
```

`DescriptionModule` reçoit deux paramètres facultatifs en fin de liste : `string DroitAcces = ""` et
`IReadOnlyList<Droit>? Droits = null` (propriété calculée `DroitsDeclares` : la liste ou vide). Un module converti
renseigne `DroitAcces` et `Droits`, et laisse `Programme` vide.

Code d'un droit : minuscules, chiffres, points et tirets, forme `module.action` (`commandes.forcer-encours`).

`Communs.cs` : `public class RegleMetierException` (plus `sealed`) ;
`public sealed class AccesRefuseException(string message) : RegleMetierException(message)`.

- [ ] **Étape 1 : tests qui échouent** — `Droit_refuse_un_code_mal_forme` (codes `""`, `"Commandes.Creer"`,
  `"commandes creer"`, `"commandes"` → `ArgumentException` à la construction ; `"commandes.creer"` et
  `"commandes.forcer-encours"` acceptés) ; `Option_refuse_un_rang_hors_de_1_a_8` (0 et 9 → `ArgumentOutOfRangeException`) ;
  `AucunTotal_exige_au_moins_un_programme` ; `AccesRefuse_est_une_regle_metier`
  (`Assert.IsAssignableFrom<RegleMetierException>(new AccesRefuseException("x"))`) ;
  `DescriptionModule_sans_droits_a_une_liste_vide`.
- [ ] **Étape 2 : les lancer**, attendu : échec de compilation.
- [ ] **Étape 3 : écrire les types.** Les validations sont dans les constructeurs des records.
- [ ] **Étape 4 : compiler toute la solution.** Si un `catch (RegleMetierException)` précède un
  `catch (AccesRefuseException)` (erreur CS0160), inverser les deux blocs (`ProductionModule.cs:106`).
- [ ] **Étape 5 : tests verts, commit** « Droits : déclaration d'un droit et de sa traduction (Socle) ».

### Tâche 2 : service unique `IDroits` et source ancienne (Noyau)

**Fichiers**
- Créer dans `src/NetPrint.Noyau/Droits/` : `IDroits.cs`, `ReglagesDroits.cs`, `CatalogueDroits.cs`,
  `SourceDroitsAncienne.cs`, `PorteeAncienneDb2.cs`, `DroitsNoyau.cs`
- Modifier : `src/NetPrint.Noyau/NoyauModule.cs`
- Tests : `tests/NetPrint.Noyau.Tests/Droits/` (`ReglagesDroitsTests`, `CatalogueDroitsTests`,
  `SourceDroitsAncienneTests`, `DroitsTests`)

**Consomme :** tâche 1 ; `IDroitsProgrammes.LireAsync` / `LireExplicitesAsync` et `OptionsProgramme`
(`Noyau/Utilisateurs/DroitsProgrammes.cs`) ; `IUtilisateurCourant.ExigerAsync`, `UtilisateurConnecte`.

**Interfaces produites** (namespace `NetPrint.Noyau.Droits`)

```csharp
public interface IDroits
{
    Task<bool> PeutAsync(string droit, CancellationToken ct = default);
    // AccesRefuseException(message ?? « Vous n'êtes pas autorisé : {libellé du droit}. »)
    Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default);
    Task<Portee> PorteeAsync(string droit, CancellationToken ct = default);
    // Parmi les droits demandés, ceux que l'utilisateur a (pour griser les boutons d'un écran)
    Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default);
}

public enum ModeleDroits { Ancien, Nouveau }
public static class ReglagesDroits { public static ModeleDroits Lire(IConfiguration config); }

public sealed class CatalogueDroits   // singleton : droits de tous les modules + DroitsNoyau.Tous
{
    public CatalogueDroits(IEnumerable<DescriptionModule> modules);
    public IReadOnlyList<Droit> Tous { get; }
    public Droit Lire(string code);   // InvalidOperationException « Droit inconnu : « … ». »
}

public interface ISourceDroits   // l'utilisateur est un paramètre : testable profil par profil
{
    Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct);
    Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct);
}

public static class DroitsNoyau
{
    public const string ConnexionsMicrosoft = "administration.connexions";
    public static readonly IReadOnlyList<Droit> Tous;   // ce droit : LigneExigee("PRTENTRA"), groupe « Administration »
}
```

Règles :
- `ReglagesDroits.Lire` : voir Contraintes générales (insensible à la casse ; `"1"`, `"Ancien,Nouveau"` refusés).
- `CatalogueDroits` : code déclaré deux fois → `InvalidOperationException` « Droit déclaré deux fois : « … ». » ;
  `DroitAcces` d'un module absent de ses `Droits` → `InvalidOperationException`.
- `SourceDroitsAncienne.PeutAsync` : `Option(p, r)` → `!(await LireAsync(p, profil))` pour l'option de rang `r` ;
  `AucunTotal` → aucun des programmes n'a `Total` ; `LigneExigee(p)` → `LireExplicitesAsync(p, profil)` non nul et
  sans `Total` ; `ToujoursPermis` → vrai ; `Atelier` → `NotSupportedException`.
- `SourceDroitsAncienne.PorteeAsync` : `Portee.Tout` si le droit n'est pas `SensiblePortee`, sinon
  `PorteeAncienneDb2.LireAsync(societe, profil)`. Le SQL de `PorteeAncienneDb2` est celui de
  `ConsultationCommandesDb2.RepresentantImposeAsync`, repris sans changement (B000F, `ILIMIT`, `ITAG <> '*'`, mode
  démo compris) ; `Limitee` = un représentant est imposé aujourd'hui.
- `Droits` (implémentation de `IDroits`, scoped) : utilisateur par `IUtilisateurCourant.ExigerAsync()`, droit par
  `CatalogueDroits.Lire`, puis la source. `ExigerAsync` lève `AccesRefuseException`.
- Enregistrement dans `NoyauModule` : catalogue singleton, `ISourceDroits` → `SourceDroitsAncienne`, `IDroits` →
  `Droits`. `ReglagesDroits.Lire` est appelé à l'enregistrement (échec = démarrage refusé) et la ligne
  d'information est écrite au premier usage du catalogue.

- [ ] **Étape 1 : tests qui échouent**
  - `ReglagesDroitsTests` : absent → `Ancien` ; `"ancien"` → `Ancien` ; `"Nouveau"` → exception avec le message
    exact ; `"x"`, `"1"`, `"Ancien,Nouveau"` → exception « Droits:Modele inconnu ».
  - `CatalogueDroitsTests` : réunion de deux modules et de `DroitsNoyau.Tous` ; doublon refusé ; `DroitAcces` non
    déclaré refusé ; `Lire("inconnu.droit")` lève.
  - `SourceDroitsAncienneTests` (avec un `IDroitsProgrammes` substitué) : `Option("DOS500C", 4)` refusé quand
    l'option 4 vaut `**`, permis quand une autre option vaut `**`, permis sans ligne ; `AucunTotal("DOS500",
    "DOSMEN")` refusé si l'un des deux a Total `**` ; `LigneExigee("DOS901")` refusé sans ligne, refusé avec Total
    `**`, permis avec une ligne sans `**` ; `ToujoursPermis` ; `Atelier` lève `NotSupportedException` ; portée d'un
    droit non sensible = `Portee.Tout` sans lecture.
  - `DroitsTests` : `ExigerAsync` lève `AccesRefuseException` avec le libellé du droit, ou le message donné ;
    `DroitsAsync(["a.x", "a.y"])` ne rend que les droits permis ; personne de connecté → `UnauthorizedAccessException`.
- [ ] **Étape 2 : les lancer**, attendu : échec de compilation.
- [ ] **Étape 3 : écrire les classes.**
- [ ] **Étape 4 : tests verts, commit** « Droits : service unique IDroits et source ancienne (Noyau) ».

### Tâche 3 : accès aux modules et refus dans le web

**Fichiers**
- Modifier : `src/NetPrint.Web/Composants/ModulesAutorises.cs`, `src/NetPrint.Web/Composants/Layout/MainLayout.razor`
  (message de refus du module, l. 159), `tests/NetPrint.Architecture.Tests/ReglesAdresses.cs`
- Modifier : `src/NetPrint.Noyau/Utilisateurs/AdministrationEntraService.cs` (droit `PRTENTRA` → `IDroits`)
- Tests : `tests/NetPrint.Architecture.Tests/ReglesDroits.cs` (nouveau)

**Consomme :** `IDroits.PeutAsync`, `DescriptionModule.DroitAcces`, `DroitsNoyau.ConnexionsMicrosoft`.

- [ ] **Étape 1 : tests qui échouent** dans `ReglesDroits.cs` :
  - `Un_module_converti_n_a_plus_de_programme` : tout module dont `DroitAcces` est renseigné a `Programmes` vide et
    un droit de ce code dans `Droits` ;
  - `ModulesAutorises_masque_un_module_dont_le_droit_d_acces_est_refuse` et
    `…_garde_le_module_si_la_lecture_echoue` (avec un `IDroits` substitué : faux, puis exception).
- [ ] **Étape 2 :** `ModulesAutorises.LireAsync` : module avec `DroitAcces` → `IDroits.PeutAsync(DroitAcces)`, même
  `catch` qu'aujourd'hui ; sinon l'ancien chemin par `Programmes`, inchangé.
- [ ] **Étape 3 :** `ReglesAdresses` : un module est en règle s'il a un programme **ou** un `DroitAcces` ; le message
  d'erreur cite les deux.
- [ ] **Étape 4 :** `MainLayout` : pour un module converti, « ⚠ Vous n'avez pas accès au module « {Nom} ». » (sans
  programme).
- [ ] **Étape 5 :** `AdministrationEntraService.AutoriseAsync` et son contrôle d'écriture passent par
  `IDroits.PeutAsync(DroitsNoyau.ConnexionsMicrosoft)` ; les tests existants du service restent verts (adapter le
  substitut).
- [ ] **Étape 6 : tests verts, commit** « Droits : accès aux modules et droit des connexions Microsoft par IDroits ».

### Tâche 4 : module pilote, les Commandes

**Fichiers**
- Créer : `src/Modules/NetPrint.Modules.Ventes.Contrats/DroitsCommandesCatalogue.cs`
- Modifier : `src/Modules/NetPrint.Modules.Ventes/VentesModule.cs` (modules « Commandes » l. 77 et « EDI » l. 127),
  `Services/ConsultationCommandesService.cs`, `Services/SaisieCommandesService.cs`, et tous les services et écrans
  de Ventes qui lisent les droits `DOS500C` / `DOS901` ou le représentant imposé des commandes (les trouver par
  `git grep -n -E "OptionsProgrammeAsync|ProgrammeDroits|ForcageEncours|RepresentantImposeAsync" -- src/Modules/NetPrint.Modules.Ventes`) ;
  `Donnees/ConsultationCommandesDb2.cs` (suppression de `OptionsProgrammeAsync` et `RepresentantImposeAsync`)
- Modifier : `src/Modules/NetPrint.Modules.Ventes.Contrats/ConsultationCommandes.cs` (`DroitsCommandes`)
- Tests : `tests/NetPrint.Modules.Ventes.Tests` (tests existants des droits des commandes, adaptés)

**Interface produite**

```csharp
public static class DroitsCommandesCatalogue
{
    public const string Acceder = "commandes.acceder";             // AucunTotal("DOS500", "DOSMEN"), SensiblePortee
    public const string Creer = "commandes.creer";                 // Option("DOS500C", 2)
    public const string Solder = "commandes.solder";               // Option("DOS500C", 2) : solder et réactiver
    public const string Modifier = "commandes.modifier";           // Option("DOS500C", 3)
    public const string Supprimer = "commandes.supprimer";         // Option("DOS500C", 4)
    public const string Editer = "commandes.editer";               // Option("DOS500C", 7)
    public const string ForcerEncours = "commandes.forcer-encours"; // LigneExigee("DOS901")
    public const string AccederEdi = "edi.acceder";                // AucunTotal("PCTABBORDE")
    public static readonly IReadOnlyList<Droit> Commandes;         // les sept premiers, groupe « Commandes »
    public static readonly IReadOnlyList<Droit> Edi;               // AccederEdi, groupe « EDI »
}
```

`DroitsCommandes` devient `(bool Creer, bool Modifier, bool Supprimer, bool Editer, bool Solder)`, rempli par
`IDroits.DroitsAsync`. Libellés : « Commandes : accéder », « Commandes : créer », « Commandes : solder et
réactiver », « Commandes : modifier », « Commandes : supprimer », « Commandes : éditer », « Encours : forcer le
dépassement », « EDI : accéder ».

Règles de conversion :
- chaque contrôle `ExigerDroitAsync(u, d => d.X, message, ct)` devient `droits.ExigerAsync(code, message, ct)`, avec
  **le même message** ; un contrôle fait aujourd'hui avec `Creer` pour solder ou réactiver une commande prend
  `Solder` ;
- le forçage de l'encours : `PeutAsync(ForcerEncours)` et `ExigerAsync(ForcerEncours, "Vous n'êtes pas autorisé à
  forcer l'encours du client.")` ;
- le représentant imposé : `(await droits.PorteeAsync(Acceder, ct))` ; `Limitee` avec `Representant` nul garde le
  comportement d'aujourd'hui pour un profil limité sans représentant (à constater dans
  `RepresentantImposeAsync` avant de le supprimer, et à écrire en commentaire) ;
- les écrans ne changent pas, sauf le bouton de solde, grisé par `Droits.Solder` ;
- les API des commandes qui renvoient un refus : `AccesRefuseException` → 403 (les repérer par
  `git grep -n "RegleMetierException" -- src/Modules/NetPrint.Modules.Ventes/VentesModule.cs src/Modules/NetPrint.Modules.Ventes/Api`).
- Les autres lecteurs de PRT000P1 de Ventes (`ProduitsDb2`, `ComplementsDevisDb2`, `DroitsDevis`) et ceux de la
  Production (`DOS500C` avec Total appliqué) **ne sont pas convertis** dans ce lot.

- [ ] **Étape 1 :** adapter les tests existants des droits des commandes à un `IDroits` substitué et ajouter
  `Solder_une_commande_exige_le_droit_solder`, `Forcer_l_encours_sans_le_droit_leve_AccesRefuse`,
  `Un_refus_garde_le_message_d_origine` ; les lancer, attendu : échec.
- [ ] **Étape 2 :** déclarer les droits et les deux modules (`DroitAcces`, `Droits`, `Programme` retiré).
- [ ] **Étape 3 :** convertir les services, puis supprimer les deux méthodes de `ISourceCommandes` et leur SQL.
- [ ] **Étape 4 :** `git grep -n -E "DOS500C|DOS901|ILIMIT|PRT000P1" -- src/Modules/NetPrint.Modules.Ventes` : il ne
  reste que des commentaires métier, `DroitsCommandesCatalogue.cs` et les lecteurs non convertis cités plus haut.
- [ ] **Étape 5 : tests verts, commit** « Commandes : droits par le service unique IDroits ».

### Tâche 5 : preuve d'équivalence et garde-fou d'architecture

**Fichiers**
- Créer : `tests/NetPrint.Noyau.Tests/Droits/EquivalenceAncienne.cs` (outil réutilisé par les lots suivants),
  `tests/NetPrint.Noyau.Tests/Droits/EquivalenceCommandesTests.cs`
- Modifier : `tests/NetPrint.Architecture.Tests/ReglesDroits.cs`

`EquivalenceAncienne` : lit en deux requêtes toutes les lignes PRT000P1 des programmes demandés et le groupe de
chaque profil d'AI00F, puis calcule en mémoire la réponse de référence, écrite ici une fois pour toutes : ligne du
profil (`AUSR`), sinon ligne du groupe (`AGROUP` du profil dans AI00F), sinon aucune. Elle expose
`Task<IReadOnlyList<string>> ProfilsAsync()` et `OptionsProgramme? Reference(string programme, string profil)`.

- [ ] **Étape 1 : test d'équivalence** `[FactDb2] Les_droits_des_commandes_repondent_comme_PRT000P1` : pour chaque
  profil d'AI00F (société 8) et chaque droit de `DroitsCommandesCatalogue`, `SourceDroitsAncienne.PeutAsync` rend
  la même réponse que la référence ; les écarts sont listés dans le message d'échec (« profil, droit, attendu,
  obtenu »). Un cas au moins de chaque sorte doit exister dans les données, sinon le test le dit : ligne
  personnelle + ligne de groupe, aucune ligne, ligne `DOS901`.
- [ ] **Étape 2 :** `[FactDb2] La_portee_des_commandes_repond_comme_B000F` : pour chaque profil et les sociétés 1, 8
  et 25, `PorteeAsync(commandes.acceder)` comparé à la lecture directe de B000F (même SQL qu'avant la conversion,
  recopié dans le test).
- [ ] **Étape 3 : garde-fou** `Aucun_nouveau_lecteur_des_anciennes_tables_de_droits` dans `ReglesDroits.cs` :
  parcourt les `.cs` et `.razor` de `src/`, hors commentaires, et refuse `PRT000P1` et `ILIMIT` ailleurs que dans
  une liste `LecteursRestants` (fichiers qui les lisent encore aujourd'hui, à relever par `git grep`, plus
  `Noyau/Droits/` et `Noyau/Utilisateurs/DroitsProgrammes.cs`). Chaque lot de conversion retire ses fichiers de la
  liste ; le test échoue aussi si un fichier de la liste ne contient plus ni l'un ni l'autre.
- [ ] **Étape 4 :** lancer les trois tests avec la base (`dotnet test tests/NetPrint.Noyau.Tests` et
  `tests/NetPrint.Architecture.Tests`), attendu : verts. Un écart d'équivalence est un défaut de la traduction, à
  corriger dans la tâche 2 ou 4, pas dans le test.
- [ ] **Étape 5 : commit** « Droits : équivalence avec PRT000P1 prouvée sur NP11F, garde-fou d'architecture ».

### Tâche 6 : documentation

**Fichiers**
- Créer : `docs/guide-technique/fondations/droits.md` ; l'ajouter à `mkdocs.yml` à côté de `connexion-entra.md`
- Modifier : `docs/decisions.md`, `docs/guide-technique/avancement.md`, `docs/suivi-prod/a-faire/commun.md`,
  `CLAUDE.md` (règle 7 : « un module converti déclare `DroitAcces` et ses `Droits` à la place de `Programme` »)

- [ ] **Étape 1 :** `droits.md` : le service `IDroits`, déclarer un droit et sa traduction (les cinq formes), le
  réglage `Droits:Modele`, **convertir un module pas à pas** (déclarer, remplacer, test d'équivalence, retirer ses
  fichiers de `LecteursRestants`), ce qui reste à venir.
- [ ] **Étape 2 :** `commun.md` : liste des modules restant à convertir (ceux de `LecteursRestants`), le nettoyage
  final de la position `Ancien`, et le défaut connu « erreur d'affichage sous Firefox (`insertBefore`, `parentNode`
  nul) à l'ouverture du portail, constaté le 08/12 sur le poste de David, antérieur à la connexion Microsoft, non
  reproduit avec le Firefox 157 de Playwright ».
- [ ] **Étape 3 :** `decisions.md` et `avancement.md` : étape 1 du chantier Administration faite, Commandes pilote.
- [ ] **Étape 4 : commit** « Droits : guide technique et suivi ».

## Après les tâches

Parcours Playwright des Commandes existants rejoués par le contrôleur sur l'application locale (aucun écran ne
change : pas de nouveau parcours). Puis branche poussée et demande de fusion.
