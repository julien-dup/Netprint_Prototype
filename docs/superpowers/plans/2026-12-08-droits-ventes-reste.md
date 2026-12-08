# Droits : Devis, Produits, Articles, Clients et documents par le service unique — plan de réalisation

> **Pour les agents :** SOUS-COMPÉTENCE REQUISE : superpowers:subagent-driven-development, tâche par tâche. Les étapes
> sont des cases à cocher (`- [ ]`).

**But :** le reste du module Ventes et les articles / tiers du Noyau contrôlent leurs droits par `IDroits`, comme les
Commandes ; plus aucun de leurs fichiers ne lit PRT000P1 ni `ILIMIT`.

**Architecture :** une forme de traduction de plus (`OptionEtTotal`), puis la conversion domaine par domaine en
suivant « Convertir un module, pas à pas » de `docs/guide-technique/fondations/droits.md`. `DroitsDevis` reste la
façade des devis (ses appelants, dont les Offres de Julien, ne changent pas de forme).

**Technique :** .NET 10, xUnit, NSubstitute, bUnit ; tests DB2 en lecture seule (`FactDb2`).

**Spec :** `docs/superpowers/specs/2026-12-08-administration-droits-design.md` (§ 5.3, 5.5, 5.6, 5.10 étape 2).
**Modèle à suivre :** le lot des Commandes (`DroitsCommandesCatalogue`, `LectureDroitsCommandes`,
`EquivalenceCommandesTests`, `DroitsSimules`).

## Contraintes générales

- Tout en français. Dépendances : Module → Noyau → Socle ; un module ne référence pas un autre module.
- NP11F : **lecture seule**, aucun script SQL.
- **Même réponse qu'aujourd'hui pour chaque profil**, sauf les écarts voulus listés ci-dessous.
- Les fichiers du domaine des Offres (`OffresDevisService`, `EnvoiOffresService`, écrans et API d'offre, modèles) sont à
  Julien : on n'y change que ce que la compilation impose.
- Avant chaque commit : `dotnet build NetPrint_Prototype.slnx` et `dotnet test NetPrint_Prototype.slnx`. Deux échecs
  connus tolérés : `Outil_8206_comme_POutil`, `Elements_reels_acceptes_par_SPMACH`.
- Jamais `git add docs` ni `git add -A`. Commandes en PowerShell (Git Bash est cassé ; ne pas nommer une fonction `R`,
  `rd`, `rm`… : ce sont des alias).

## Écarts voulus (à citer dans la demande de fusion)

1. **Messages de refus des devis** : la parenthèse « (programme DEV100, PRT000P1) » disparaît. « Votre profil n'a pas le
   droit de créer des devis. »
2. **Saisie d'un devis refusée** : `AccesRefuseException` au lieu d'`InvalidOperationException` ; l'écran affiche le même
   message.
3. **Récapitulatif PDF refusé** : l'API rend 403 au lieu de 502.
4. **Accès aux devis dans les services** : le droit `devis.acceder` regarde `DEV100` **et** `PCCONSDEVI` (les services ne
   regardaient que `DEV100`). Seul effet : la recherche globale n'interroge plus les devis d'un profil à qui le module
   est interdit par `PCCONSDEVI` (spec § 5.3).
5. **Produits, articles, documents en mode démo sans base** : tout est permis (ils tentaient une connexion).
6. **Option « Création » de `MOD500` et `SPF010`** : lue et jamais utilisée, elle n'est pas reprise.

## Comportements conservés tels quels, signalés à David (ne pas corriger ici)

- Profil limité sans représentant : la **liste** des devis n'est pas filtrée (`Representant = 0` n'est pas appliqué par
  le SQL), alors que le détail l'est.
- `EnvoiOffresService.PdfEnvoyeAsync` ne contrôle ni le droit ni le représentant (domaine de Julien).
- Dépôt de documents sans droit propre ; `PreparerModificationAsync` / `PreparerTarifAsync` sans contrôle de service.

## Points de vigilance pour la relecture

1. Ligne `DEV100` avec Total à `**` et l'option à blanc : création, modification, détail et édition refusés (tâche 1).
2. Ligne avec seulement l'option à `**` : seule cette action est refusée ; sans ligne : tout est permis (tâche 1).
3. Bouton « Saisie… » des devis : actif si modification **ou** création (tâche 2).
4. Réactiver un produit ou un article = droit de modifier ; clôturer = droit de clôturer (tâches 3 et 4).
5. `ITiers.RepresentantImposeAsync` garde sa signature et ses réponses : la Production (≈ 55 appels) ne change pas
   (tâche 4).

---

### Tâche 1 : forme de traduction « option et Total »

**Fichiers**
- Modifier : `src/NetPrint.Socle/Droits/TraductionAncienne.cs`, `src/NetPrint.Noyau/Droits/SourceDroitsAncienne.cs`,
  `tests/NetPrint.Noyau.Tests/Droits/EquivalenceAncienne.cs`, `tests/NetPrint.Architecture.Tests/ReglesDroits.cs`
- Tests : `tests/NetPrint.Socle.Tests/Droits/DroitTests.cs`, `tests/NetPrint.Noyau.Tests/Droits/SourceDroitsAncienneTests.cs`

**Interface produite**

```csharp
// Option 2 à 8 d'un programme, refusée aussi quand l'option Total est à « ** » ; pas de ligne = permis
public sealed record OptionEtTotal(string Programme, int Rang) : TraductionAncienne;
```

Rang de 2 à 8 (`ArgumentOutOfRangeException` sinon), programme non vide. La source lit le programme **une fois** par
droit (`LireAsync`) et, dans `PermisAsync`, une fois par appel comme les autres formes.

- [ ] **Étape 1 : tests qui échouent** — `OptionEtTotal_refuse_un_rang_hors_de_2_a_8` (1 et 9) ;
  `OptionEtTotal_refusee_quand_le_total_vaut_etoiles`, `…_quand_son_rang_vaut_etoiles`,
  `…_permise_quand_un_autre_rang_vaut_etoiles`, `…_permise_sans_ligne` ; dans le test groupé existant, un droit
  `OptionEtTotal("DOS500C", 3)` de plus ne déclenche pas de seconde lecture.
- [ ] **Étape 2 :** écrire la forme et sa lecture ; ajouter sa référence dans `EquivalenceAncienne.Permis`.
- [ ] **Étape 3 :** `ReglesDroits.LireHorsCommentaires` ignore aussi l'intérieur d'un bloc Razor `@* … *@` sur plusieurs
  lignes ; test `Une_mention_dans_un_bloc_de_commentaire_razor_est_ignoree` ; retirer de `LecteursRestants` les
  fichiers qui n'y étaient que pour un commentaire (le test « entrée périmée » les désigne).
- [ ] **Étape 4 : tests verts, commit** « Droits : forme de traduction option et Total ».

### Tâche 2 : Devis

**Fichiers**
- Créer : `src/Modules/NetPrint.Modules.Ventes.Contrats/DroitsDevisCatalogue.cs`
- Modifier : `VentesModule.cs` (module `VENTES`), `Services/DroitsDevis.cs`, `Services/SaisieDevisService.cs`,
  `Donnees/ConsultationDevisDb2.cs` (suppression de `RepresentantImposeAsync`) et ses appelants,
  `Ecrans/Devis/ConsultationDevis.razor` (texte du bandeau), `Ecrans/Devis/PageSaisieDevis.razor` (catch),
  l'API `…/recapitulatif` de `VentesModule.cs`, `Services/LectureDroitsCommandes.cs` (la conversion portée →
  représentant imposé devient commune aux deux domaines)
- Tests : `tests/NetPrint.Modules.Ventes.Tests` (nouveau `MoteurDevis/DroitsDevisTests.cs`, tests existants adaptés)

**Interface produite**

```csharp
public static class DroitsDevisCatalogue
{
    public const string Acceder = "devis.acceder";       // AucunTotal("DEV100", "PCCONSDEVI"), SensiblePortee
    public const string Creer = "devis.creer";           // OptionEtTotal("DEV100", 2)
    public const string Modifier = "devis.modifier";     // OptionEtTotal("DEV100", 3)
    public const string Detail = "devis.detail";         // OptionEtTotal("DEV100", 5)
    public const string Editer = "devis.editer";         // OptionEtTotal("DEV100", 7)
    public static readonly IReadOnlyList<Droit> Tous;    // groupe « Devis »
}
```

Libellés : « Devis : accéder », « Devis : créer », « Devis : modifier », « Devis : voir le détail », « Devis : éditer
(récapitulatif, offre) ».

Règles :
- `DroitsDevis` garde ses membres publics (`LireAsync` → `DroitsEcranDevis`, `Message`) et lit par
  `IDroits.DroitsAsync` (une lecture de `DEV100`). `Message(action)` = « Votre profil n'a pas le droit {action}. ».
  Ses appelants ne changent que si la compilation l'impose.
- `SaisieDevisService` : les deux `InvalidOperationException` de droit deviennent `IDroits.ExigerAsync(…, message)` ;
  `PageSaisieDevis.razor` attrape aussi `RegleMetierException` au même endroit, même affichage.
- Représentant imposé des devis : `IDroits.PorteeAsync(DroitsDevisCatalogue.Acceder)`, converti comme pour les
  commandes (`Limitee ? Representant ?? 0 : null`).
- API `…/recapitulatif` : `catch (AccesRefuseException)` → 403 texte, avant le `catch (RegleMetierException)`.

- [ ] **Étape 1 : tests qui échouent** (`DroitsDevisTests`, avec `DroitsSimules`) : `Total_interdit_refuse_tout` ;
  `Creation_interdite_ne_refuse_que_la_creation` ; `Sans_ligne_tout_est_permis` ;
  `Message_sans_nom_de_programme` ; `Ouvrir_une_saisie_sans_le_droit_leve_AccesRefuse_avec_le_message` (modes
  Modifier → « de modifier les devis », création → « de créer des devis ») ;
  `Representant_impose_lu_sur_la_portee_des_devis`.
- [ ] **Étape 2 :** déclarer le catalogue et le module (`DroitAcces`, `Droits`, `Programme` retiré).
- [ ] **Étape 3 :** convertir `DroitsDevis`, la saisie, la portée ; supprimer le SQL B000F des devis.
- [ ] **Étape 4 :** écrans et API ; `git grep -n -E "DEV100|PRT000P1|ILIMIT" -- src/Modules/NetPrint.Modules.Ventes` ne
  rend plus, pour les devis, que des commentaires métier et le catalogue.
- [ ] **Étape 5 : tests verts, commit** « Devis : droits par le service unique IDroits ».

### Tâche 3 : documents, Produits, Disponibilité, Proformas, Clients

**Fichiers**
- Créer : `src/Modules/NetPrint.Modules.Ventes.Contrats/DroitsVentesCatalogue.cs`
- Modifier : `VentesModule.cs` (modules `VENTES-DISPONIBILITE`, `VENTES-CLIENTS`, `VENTES-PRODUITS`,
  `VENTES-PROFORMAS`), `Services/Produits.cs`, `Services/ModificationProduit.cs`, `Donnees/ProduitsDb2.Ecritures.cs`,
  `Services/ComplementsDevisService.cs`, `Services/DocumentsTiers.cs`, `Donnees/ComplementsDevisDb2.Ecritures.cs`,
  `tests/NetPrint.Architecture.Tests/ReglesAdresses.cs` (Clients sort de `ModulesSansProgramme`)
- Tests : `tests/NetPrint.Modules.Ventes.Tests` (tests existants des droits des produits adaptés, nouveaux cas)

**Interface produite**

```csharp
public static class DroitsVentesCatalogue
{
    public const string SupprimerDocuments = "documents.supprimer";     // Option("PCDOCUMENT", 1)
    public const string AccederProduits = "produits.acceder";           // AucunTotal("MOD500")
    public const string ModifierProduits = "produits.modifier";         // OptionEtTotal("MOD500", 3)
    public const string CloturerProduits = "produits.cloturer";         // OptionEtTotal("MOD500", 4)
    public const string AccederDisponibilite = "disponibilite.acceder"; // AucunTotal("PCNAVIG")
    public const string AccederProformas = "proformas.acceder";         // AucunTotal("PCPROFORMA")
    public const string AccederClients = "clients.acceder";             // ToujoursPermis
    // une liste par module : Produits, Disponibilite, Proformas, Clients ; SupprimerDocuments est déclaré avec les Devis
}
```

Libellés : « Documents : supprimer », « Produits : accéder », « Produits : modifier (dont tarifs, réactivation) »,
« Produits : clôturer », « Disponibilité : accéder », « Proformas : accéder », « Clients : accéder ».

Règles : chaque refus garde son message (« Vous ne pouvez pas modifier les produits. », « Vous ne pouvez pas clôturer
les produits. », « Vous n'êtes pas autorisé à supprimer des documents. ») ; `DroitsProduit` perd `Creation` ;
`OptionsDroitsAsync` et `PeutSupprimerDocumentsAsync` disparaissent avec leur SQL.

- [ ] **Étape 1 : tests qui échouent** : `Modifier_un_produit_sans_le_droit_leve_AccesRefuse_avec_le_message` ;
  `Reactiver_un_produit_exige_le_droit_de_modifier` ; `Cloturer_un_produit_exige_le_droit_de_cloturer` ;
  `Supprimer_un_tarif_exige_le_droit_de_modifier` ; `Supprimer_un_document_sans_le_droit_leve_AccesRefuse` (devis et
  tiers) ; `Le_bouton_supprimer_suit_le_droit` (les deux écrans, `PeutSupprimer`).
- [ ] **Étape 2 :** catalogue et quatre modules.
- [ ] **Étape 3 :** conversion des services, suppression des deux lecteurs SQL.
- [ ] **Étape 4 : tests verts, commit** « Produits, documents, Clients, Proformas, Disponibilité : droits par IDroits ».

### Tâche 4 : Articles et Tiers (Noyau)

**Fichiers**
- Modifier : `src/NetPrint.Noyau/Droits/DroitsNoyau.cs`, `src/NetPrint.Noyau/Articles/Articles.cs`,
  `ModificationArticle.cs`, `ArticlesDb2.Ecritures.cs`, `src/NetPrint.Noyau/Tiers/Tiers.cs`, `TiersDb2.cs`,
  `VentesModule.cs` (module `VENTES-ARTICLES`), `DroitsVentesCatalogue.cs`
- Tests : `tests/NetPrint.Noyau.Tests`, `tests/NetPrint.Modules.Ventes.Tests` (tests existants adaptés)

**Interface produite**

```csharp
// DroitsNoyau (ajouts)
public const string ModifierArticles = "articles.modifier";   // OptionEtTotal("SPF010", 3)
public const string CloturerArticles = "articles.cloturer";   // OptionEtTotal("SPF010", 4)
public const string ConsulterTiers = "tiers.consulter";       // ToujoursPermis, SensiblePortee
// DroitsVentesCatalogue (ajout)
public const string AccederArticles = "articles.acceder";     // AucunTotal("PCCONSART")
```

Libellés : « Articles : modifier (dont réactivation) », « Articles : clôturer », « Clients et prospects : consulter »,
« Articles : accéder ».

Règles : messages conservés (« Vous n'êtes pas autorisé à modifier les articles. », « … à clôturer les articles. ») ;
`DroitsArticle` perd `Creation` ; `TiersService` lit le représentant imposé par
`IDroits.PorteeAsync(DroitsNoyau.ConsulterTiers)` ; `TiersDb2.EstAccessibleAsync` reçoit le représentant imposé au lieu
de relire B000F ; **`ITiers` ne change pas**.

- [ ] **Étape 1 : tests qui échouent** : `Modifier_un_article_sans_le_droit_leve_AccesRefuse_avec_le_message` ;
  `Reactiver_un_article_exige_le_droit_de_modifier` ; `Cloturer_un_article_exige_le_droit_de_cloturer` ;
  `Representant_impose_des_tiers_lu_sur_la_portee` (non limité → null ; limité 12 → 12 ; limité sans représentant → 0).
- [ ] **Étape 2 :** déclarations, conversion, suppression des deux lecteurs SQL.
- [ ] **Étape 3 :** compiler la Production sans la modifier ; ses tests restent verts.
- [ ] **Étape 4 : tests verts, commit** « Articles et Tiers : droits et portée par IDroits ».

### Tâche 5 : preuves et garde-fou

**Fichiers**
- Créer : `tests/NetPrint.Modules.Ventes.Tests/Droits/EquivalenceVentesTests.cs`,
  `tests/NetPrint.Noyau.Tests/Droits/EquivalenceNoyauTests.cs`
- Modifier : `tests/NetPrint.Architecture.Tests/ReglesDroits.cs` (`LecteursRestants`, modules convertis exigés)

- [ ] **Étape 1 :** `[Fact]` sans base `La_traduction_des_droits_est_celle_d_aujourd_hui` : table écrite à la main (les
  codes, formes, programmes et rangs des tâches 2 à 4, recopiés de ce plan) comparée champ par champ à `droit.Ancien` ;
  échoue si un droit du catalogue manque dans la table ou l'inverse.
- [ ] **Étape 2 :** `[FactDb2] Les_droits_repondent_comme_PRT000P1` : tous les profils d'AI00F × tous ces droits, par
  `EquivalenceAncienne` ; `Compares > 0` ; écarts listés. `DEV100` a des lignes personnelles et de groupe sur NP11F :
  le test exige qu'au moins un profil soit refusé et un permis pour un droit `OptionEtTotal("DEV100", …)`, sinon il
  écrit ce qui manque dans sa sortie.
- [ ] **Étape 3 :** `[FactDb2] La_portee_des_devis_et_des_tiers_repond_comme_B000F`, sur le modèle de celui des
  commandes (candidats multiples acceptés).
- [ ] **Étape 4 :** `LecteursRestants` : retirer tous les fichiers de Ventes et du Noyau convertis ; la liste ne garde
  que Facturation, Logistique, Production, la connexion et le Web. `Un_module_converti_n_a_plus_de_programme` exige
  aussi `VENTES`, `VENTES-DISPONIBILITE`, `VENTES-CLIENTS`, `VENTES-ARTICLES`, `VENTES-PRODUITS`, `VENTES-PROFORMAS`.
- [ ] **Étape 5 : solution entière verte, commit** « Droits : équivalence des devis, produits, articles et tiers ».

### Tâche 6 : documentation

- [ ] `docs/guide-technique/fondations/droits.md` : la forme `OptionEtTotal` (six formes), les modules convertis, ce
  qui reste (Facturation, Logistique, Production, Atelier), les limites des preuves de ce lot.
- [ ] `docs/decisions.md`, `docs/avancement.md`, `docs/suivi-prod/a-faire/commun.md` (modules restants) et
  `docs/suivi-prod/a-faire/ventes.md` s'il existe : les trois comportements conservés signalés à David (liste des
  devis d'un profil limité sans représentant, PDF d'une offre envoyée sans contrôle, dépôt de documents sans droit).
- [ ] Commit « Droits : guide et suivi après la conversion des Ventes ».

## Après les tâches

Relecture d'ensemble, parcours Playwright rejoués sur l'application locale, branche poussée, demande de fusion.
