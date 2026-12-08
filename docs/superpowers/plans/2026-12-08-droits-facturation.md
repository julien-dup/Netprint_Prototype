# Droits : Facturation par le service unique — plan de réalisation

> **Pour les agents :** SOUS-COMPÉTENCE REQUISE : superpowers:subagent-driven-development, tâche par tâche. Les étapes
> sont des cases à cocher (`- [ ]`).

**But :** la Facturation contrôle ses droits et son représentant limité par `IDroits` ; plus aucun de ses fichiers ne
lit PRT000P1 ni `ILIMIT`.

**Architecture :** conversion en suivant « Convertir un module, pas à pas » de
`docs/guide-technique/fondations/droits.md`. Toutes les règles s'expriment par les formes existantes
(`Option`, `OptionEtTotal`, `AucunTotal`) : aucune forme nouvelle.

**Technique :** .NET 10, xUnit ; tests DB2 en lecture seule (`FactDb2`). Le projet de tests de la Facturation n'a ni
NSubstitute ni équivalent de `DroitsSimules` : la tâche 1 lui en donne un.

**Spec :** `docs/superpowers/specs/2026-12-08-administration-droits-design.md` (§ 5.3, 5.5, 5.6, 5.10 étape 2).
**Modèles :** les lots Commandes et Ventes (`DroitsCommandesCatalogue`, `LectureDroitsCommandes`, `DroitsSimules`,
`EquivalenceVentesTests`).

## Contraintes générales

- Tout en français. Dépendances : Module → Noyau → Socle ; un module ne référence pas un autre module.
- NP11F : **lecture seule**, aucun script SQL.
- **Même réponse qu'aujourd'hui pour chaque profil**, sauf les écarts voulus ci-dessous. En particulier, chaque
  refus garde **son message d'aujourd'hui, mot pour mot** (y compris le nom de programme entre parenthèses, « (FAC200) »
  etc. : ces messages ne citent pas PRT000P1 et les utilisateurs de la facturation les connaissent).
- L'ordre des contrôles d'une action ne change pas (droit puis représentant ; critères puis droit, là où c'est ainsi).
- Avant chaque commit : `dotnet build NetPrint_Prototype.slnx` et `dotnet test NetPrint_Prototype.slnx`. Deux échecs
  connus tolérés : `Outil_8206_comme_POutil`, `Elements_reels_acceptes_par_SPMACH`.
- Jamais `git add docs` ni `git add -A`. Commandes en PowerShell (Git Bash est cassé ; ne pas nommer une fonction `R`,
  `rd`, `rm`, `sc` : ce sont des alias).

## Écarts voulus (à citer dans la demande de fusion)

1. **Message de refus du module** : « Vous n'avez pas accès au module « Facturation ». » (sans programme).
2. **API `/journal-partiel` refusée par le droit** : 403 au lieu de 400.
3. **Mode démo sans base** : les droits de facturation y sont permis (le lecteur tentait une connexion).
4. **Profil avec des espaces en trop** : lu sans eux pour PRT000P1 (sans effet attendu).
5. ~~Une lecture de `FAC150` au lieu de deux pour copier une facture, créer un avoir et chercher des BL à ajouter.~~
   Erreur du plan : ces actions exigent deux droits, donc deux lectures, comme avant. À ne pas citer.

## Comportements conservés tels quels, signalés à David (ne pas corriger ici)

- « Édition définitive » (`FAC200`) et « lancer la facturation automatique » (`FAC400`) lisent l'option **Total**, pas
  l'option Édition.
- La recherche globale montre encore les numéros de facture à un profil à qui le module est interdit.
- `AccessibleAsync` rend « accessible » pour une facture introuvable.
- Comptabilisation : un profil limité à son représentant peut comptabiliser toutes les factures, mais l'édition des
  pièces inter-sociétés d'un autre représentant échoue **après** l'écriture (`ErreurEchanges`).
- Les boutons de la fiche d'une facture ne sont pas grisés d'après les droits (le refus arrive au clic).

## Points de vigilance pour la relecture

1. `FAC210` : préparer, journal et messages = Total seul ; comptabiliser = Total **ou** MAJ (rang 8) (tâche 2).
2. `FAC150` : créer = rang 2, modifier = rang 3, supprimer = rang 4, toujours avec le Total ; copier et avoir exigent
   créer **et** modifier (tâche 2).
3. Remettre « à éditer » : modifier (`FAC150`) **et** éditer en définitif (`FAC200`), avec le message propre à
   l'annulation d'une édition (tâche 2).
4. Profil limité sans représentant : ne voit que les factures sans représentant (`FDREP = 0`), jamais tout (tâche 3).
5. Boucles d'envoi et d'inter-sociétés : pas plus de lectures de B000F par facture qu'aujourd'hui (tâche 3).

---

### Tâche 1 : catalogue, module et outillage de test

**Fichiers**
- Créer : `src/Modules/NetPrint.Modules.Facturation.Contrats/DroitsFacturationCatalogue.cs` (ou, si ce projet
  n'existe pas, dans `src/Modules/NetPrint.Modules.Facturation/` en `public`)
- Modifier : `src/Modules/NetPrint.Modules.Facturation/FacturationModule.cs` (module `FACTURATION`),
  `src/NetPrint.Noyau/NetPrint.Noyau.csproj` (`InternalsVisibleTo` vers `NetPrint.Modules.Facturation.Tests`),
  `tests/NetPrint.Modules.Facturation.Tests/NetPrint.Modules.Facturation.Tests.csproj` (lien vers
  `EquivalenceAncienne.cs`)
- Créer : `tests/NetPrint.Modules.Facturation.Tests/DroitsSimules.cs`, `…/DroitsFacturationCatalogueTests.cs`

**Interface produite**

```csharp
public static class DroitsFacturationCatalogue
{
    public const string Acceder = "facturation.acceder";                  // AucunTotal("PCCONSFACT", "FAC080"), SensiblePortee
    public const string Creer = "factures.creer";                         // OptionEtTotal("FAC150", 2)
    public const string Modifier = "factures.modifier";                   // OptionEtTotal("FAC150", 3)
    public const string Supprimer = "factures.supprimer";                 // OptionEtTotal("FAC150", 4)
    public const string EditerDefinitif = "factures.editer-definitif";    // Option("FAC200", 1)
    public const string FacturationAutomatique = "factures.facturation-automatique"; // Option("FAC400", 1)
    public const string EnvoiAutomatique = "factures.envoi-automatique";  // Option("PCFACAUTO", 1)
    public const string PreparerComptabilisation = "comptabilisation.preparer"; // Option("FAC210", 1)
    public const string Comptabiliser = "comptabilisation.comptabiliser"; // OptionEtTotal("FAC210", 8)
    public const string CreerCompteurs = "factures.creer-compteurs";      // OptionEtTotal("FAC040", 2)
    public static readonly IReadOnlyList<Droit> Tous;                     // groupe « Facturation »
}
```

Libellés : « Facturation : accéder », « Factures : créer », « Factures : modifier », « Factures : supprimer »,
« Factures : éditer en définitif (dont annuler une édition) », « Factures : lancer la facturation automatique »,
« Factures : lancer l'envoi automatique », « Comptabilisation : préparer, journal et messages inter-sociétés »,
« Comptabilisation : comptabiliser », « Factures : créer les compteurs ».

`DroitsSimules` (tests de la Facturation) : même rôle que celui de Ventes — un vrai `ServiceDroits` sur une vraie
`SourceDroitsAncienne`, catalogue construit depuis `AddModuleFacturation()`, options par programme
(`OptionsParProgramme`), portée fixée, `ProgrammesLus` (une entrée par lecture réelle) ; et `DroitsRefuses(codes…)`.
Sans NSubstitute : de petites classes factices pour `IDroitsProgrammes`, `IPorteeAncienne`, `IUtilisateurCourant`.

- [ ] **Étape 1 : tests qui échouent** (`DroitsFacturationCatalogueTests`, sans base) :
  `La_traduction_des_droits_de_la_facturation_est_celle_d_aujourd_hui` (table écrite à la main ci-dessus, comparée
  champ par champ à `droit.Ancien` de **tous** les `DroitsDeclares` du module, dans les deux sens) ;
  `Le_module_a_son_droit_d_acces_et_plus_de_programme`.
- [ ] **Étape 2 :** catalogue, module (`DroitAcces`, `Droits`, `Programme` retiré), outillage de test.
- [ ] **Étape 3 :** `ReglesDroits.Un_module_converti_n_a_plus_de_programme` exige aussi `FACTURATION`.
- [ ] **Étape 4 : tests verts, commit** « Facturation : catalogue des droits et outillage de test ».

### Tâche 2 : contrôles de droits des services

**Fichiers**
- Modifier dans `src/Modules/NetPrint.Modules.Facturation/Services/` : `EditionFacturesService.cs`,
  `FacturationAutomatiqueService.cs`, `ComptabilisationService.cs`, `CompteursFacturesService.cs`,
  `SaisieFacturesService.cs`, `EnvoiFacturesService.cs` ; `FacturationModule.cs` (API `/journal-partiel`, retrait de
  l'enregistrement de `DroitsFacturationDb2`)
- Supprimer : `Donnees/DroitsFacturationDb2.cs` (et `EditionInterdite`, `ToutInterdit`, `MajInterdite`)
- Tests : `tests/NetPrint.Modules.Facturation.Tests` (nouveau `DroitsFacturationTests.cs` ; `Interdiction_FAC200`
  remplacé ; tests existants adaptés à `DroitsSimules.Base`)

Table de conversion (contrôle d'aujourd'hui → droit ; message inchangé) :

| Contrôle | Droit |
|---|---|
| `EditionFacturesService` l.28 — édition définitive | `EditerDefinitif` — « Vous n'avez pas le droit d'éditer les factures en définitif (FAC200). » |
| `FacturationAutomatiqueService` l.25 — case « Éditer en définitif » | `PeutAsync(EditerDefinitif)` |
| idem l.40 — simuler et générer | `FacturationAutomatique` — « Vous n'avez pas le droit de lancer la facturation automatique (FAC400). » |
| idem l.42 — générer et éditer | `EditerDefinitif` |
| `ComptabilisationService.ProfilAutoriseAsync(ecriture: false)` | `PreparerComptabilisation` — « Vous n'avez pas le droit de comptabiliser les factures (FAC210). » |
| idem `(ecriture: true)` | `Comptabiliser` — même message |
| `CompteursFacturesService` l.21 | `CreerCompteurs` — « Vous n'avez pas le droit de créer les compteurs de factures (FAC040). » |
| `SaisieFacturesService.ExigerDroitAsync(action)` | `Creer` / `Modifier` / `Supprimer` — « Vous n'avez pas le droit de {créer\|modifier\|supprimer} des factures (FAC150). » |
| idem l.378-379 — copier, avoir | `Creer` puis `Modifier` (deux `ExigerAsync`, même ordre, mêmes messages) |
| idem l.66-72 — remettre « à éditer » | `Modifier`, puis `EditerDefinitif` avec « Vous n'avez pas le droit d'éditer les factures en définitif (FAC200) : vous ne pouvez pas annuler une édition. » |
| idem l.149, 361, 400 — avec édition définitive | `EditerDefinitif` |
| idem `PeutEditerAsync` (l.128, 244, 280, 307, 350) | `PeutAsync(EditerDefinitif)` |
| `EnvoiFacturesService.ExigerDroitAutoAsync` | `EnvoiAutomatique` — « Vous n'avez pas le droit de lancer l'envoi automatique des factures (PCFACAUTO). » |

Règles : `ExigerAsync(droit, message)` lève `AccesRefuseException` (une `RegleMetierException` : les écrans affichent
comme avant) ; l'ordre « critères puis droit » ou « droit puis critères » de chaque méthode de
`ComptabilisationService` est conservé ; API `/journal-partiel` : `catch (AccesRefuseException)` → 403 texte avant le
`catch (RegleMetierException)` → 400.

- [ ] **Étape 1 : tests qui échouent** (`DroitsFacturationTests`, `DroitsSimules` avec options par programme) :
  `Edition_definitive_refusee_par_le_total_de_FAC200_pas_par_son_option_edition` ;
  `Comptabiliser_refuse_par_le_total_ou_par_la_maj` et `Preparer_la_comptabilisation_ignore_la_maj` ;
  une `[Theory]` `FAC150` (rang 2 → créer, 3 → modifier, 4 → supprimer : seule l'action du rang est refusée ; Total →
  les trois) ; `Copier_une_facture_exige_creer_et_modifier` ; `Remettre_a_editer_exige_modifier_puis_editer_en_definitif`
  (message de l'annulation) ; `Creer_un_compteur_refuse_par_le_total_ou_la_creation` ;
  `Envoi_automatique_refuse_par_le_total_de_PCFACAUTO` ; `Chaque_refus_garde_son_message` (les sept messages, mot pour
  mot) ; `Sans_ligne_tout_est_permis`. Les tests qui ont besoin d'une facture lue en base sont en `FactDb2`.
- [ ] **Étape 2 :** conversion des six services, suppression du lecteur, API.
- [ ] **Étape 3 :** `git grep -n -E "PRT000P1|OptionsProgrammeAsync|ToutInterdit|MajInterdite|EditionInterdite" -- src/Modules/NetPrint.Modules.Facturation`
  ne rend plus que des commentaires métier ; retirer `DroitsFacturationDb2.cs` de `LecteursRestants`.
- [ ] **Étape 4 : tests verts, commit** « Facturation : droits par le service unique IDroits ».

### Tâche 3 : représentant limité

**Fichiers**
- Modifier : `Donnees/ConsultationFacturesDb2.cs` (les méthodes reçoivent le représentant imposé ; suppression des
  deux `RepresentantImposeAsync` et du SQL B000F / `ILIMIT`), `Services/ConsultationFacturesService.cs`,
  `SaisieFacturesService.cs`, `EnvoiFacturesService.cs`, `EditionFacturesService.cs` et tout appelant
- Tests : `tests/NetPrint.Modules.Facturation.Tests` (nouveau `PorteeFacturesTests.cs`, tests existants adaptés)

Règles :
- représentant imposé = `RepresentantImpose.Depuis(await droits.PorteeAsync(DroitsFacturationCatalogue.Acceder))`
  (`NetPrint.Noyau.Droits`) : null si non limité, sinon le représentant, 0 pour un profil limité sans représentant ;
- il est lu **une fois par action** et passé aux lectures ; dans les boucles (envoi manuel, envoi automatique,
  messages inter-sociétés), il n'est pas relu à chaque facture : la valeur lue avant la boucle est passée
  (`EditionFacturesService.EditerAsync` reçoit une variante interne qui l'accepte) ;
- mêmes réponses qu'aujourd'hui : recherche filtrée sur `FDREP`, critère « représentant » de l'écran ignoré quand il
  est imposé, fiche d'un autre représentant → null, `AccessibleAsync` vrai pour une facture introuvable.

- [ ] **Étape 1 : tests qui échouent** (`PorteeFacturesTests`) : `Representant_impose_lu_sur_la_portee` (non limité →
  null ; limité 12 → 12 ; limité sans représentant → 0) ; `[FactDb2] Profil_limite_ne_voit_que_ses_factures` (recherche
  et fiche, sur une facture réelle de NP11F, portée simulée) ; `[FactDb2] Un_envoi_de_plusieurs_factures_ne_lit_la_portee_qu_une_fois`
  (compteur de lectures de la portée dans `DroitsSimules`).
- [ ] **Étape 2 :** conversion, suppression du SQL ; retirer `ConsultationFacturesDb2.cs` de `LecteursRestants`.
- [ ] **Étape 3 : tests verts, commit** « Facturation : représentant limité par la portée ».

### Tâche 4 : équivalence sur NP11F et documentation

**Fichiers**
- Créer : `tests/NetPrint.Modules.Facturation.Tests/EquivalenceFacturationTests.cs`
- Modifier : `docs/guide-technique/fondations/droits.md`, `docs/decisions.md`, `docs/avancement.md`,
  `docs/suivi-prod/a-faire/commun.md`, `docs/suivi-prod/a-faire/facturation.md` (s'il existe, sinon `commun.md`),
  `docs/guide-technique/fondations/adresses-protegees.md`

- [ ] **Étape 1 :** `[FactDb2] Les_droits_de_la_facturation_repondent_comme_PRT000P1` (tous les profils d'AI00F × tous
  les droits, par `EquivalenceAncienne` ; `Compares > 0` ; exclusions minoritaires ; écarts listés ; profils exposés à
  la règle de groupe exigés vides) et `[FactDb2] La_portee_des_factures_repond_comme_B000F` (sociétés 1, 8, 25 ;
  candidats multiples acceptés). La sortie donne, par programme, le nombre de lignes personnelles et de groupe, et par
  droit le nombre de profils refusés et permis.
- [ ] **Étape 2 :** documentation : module converti et ses droits dans le tableau du guide ; écarts voulus ; limites
  des preuves avec les chiffres de l'étape 1 ; « ce qui reste » (Logistique, Production, Atelier, connexion et
  sociétés) ; les cinq comportements conservés inscrits au suivi pour décision de David.
- [ ] **Étape 3 : solution entière verte, commits** « Facturation : équivalence des droits sur NP11F » et
  « Droits : guide et suivi après la conversion de la Facturation ».

## Après les tâches

Relecture d'ensemble, parcours Playwright rejoués sur l'application locale, branche poussée, demande de fusion.
