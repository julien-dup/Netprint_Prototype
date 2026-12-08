# Service unique des droits

Tous les contrôles de droits passent par un seul service, `IDroits` (Noyau). Conception d'ensemble (modèle neuf, espace
Administration, bascule par client) : `docs/superpowers/specs/2026-12-08-administration-droits-design.md`. Ce guide décrit
**ce que fait le code aujourd'hui** (étape 1 du chantier : service et catalogue, position `Ancien`, module des Commandes
converti) et **comment convertir un module**.

Rien ne change pour les utilisateurs : en position `Ancien`, chaque droit se lit dans les anciennes tables (PRT000P1,
AI00F, B000F) et rend **la même réponse qu'avant**. Seuls changent le type de l'exception de refus et, pour une API, le
code 403.

## 1. Le service `IDroits`

L'utilisateur et la société viennent de la session (`IUtilisateurCourant`), jamais d'un paramètre.

| Méthode | Rôle |
| --- | --- |
| `PeutAsync(droit)` | Vrai si l'utilisateur a le droit |
| `ExigerAsync(droit, message?)` | Lève `AccesRefuseException` sinon. Sans `message` : « Vous n'êtes pas autorisé : {libellé du droit}. » |
| `PorteeAsync(droit)` | `Portee` des données (§ 4) |
| `DroitsAsync(droits)` | Parmi les droits demandés, ceux que l'utilisateur a : pour griser les boutons d'un écran |

Un code de droit inconnu lève `InvalidOperationException` (« Droit inconnu : … ») : erreur de programmation, jamais un
« permis » silencieux. Il en va de même d'un code **déclaré deux fois**, d'un `DroitAcces` de module absent de ses
`Droits`, ou d'un `DroitAcces` de forme `Atelier` (pas encore lue : le module serait montré à tous) : le démarrage échoue
(`ValidationReglagesDroits` résout le catalogue au lancement).

### Un refus

`AccesRefuseException` (Socle) **hérite de `RegleMetierException`**. Conséquence :

- **un écran** qui attrape déjà `RegleMetierException` affiche le message de refus dans l'écran, comme avant (pas dans
  « Cet écran a rencontré une erreur ») ;
- **une API** doit répondre **403**, et rien ne le fait à sa place : dans chaque point d'entrée qui attrape
  `RegleMetierException` (souvent pour répondre 404), ajouter **avant** lui un `catch (AccesRefuseException)` qui répond 403
  (§ 6, étape 4).

## 2. Déclarer un droit et sa traduction

Un `Droit` (Socle) porte un code stable `module.action` (minuscules, chiffres, points et tirets, au moins un point), un
libellé, un groupe d'affichage, sa **traduction vers l'ancien système** et, si besoin, `SensiblePortee` (le droit n'a de
sens que pour les données de la portée de l'utilisateur). Un code mal formé est refusé à la construction.

Cinq formes de traduction (`TraductionAncienne`) :

| Forme | Se lit | Si le droit est permis |
| --- | --- | --- |
| `Option(programme, rang)` | option 1 à 8 d'un programme PRT000P1 (1 = Total, 2 = Création, 3 = Modification, 4 = Suppression, 5 = Visualisation, 6 = Calcul, 7 = Édition, 8 = MAJ) | option différente de `**` ; **pas de ligne = permis** |
| `AucunTotal(programmes…)` | option Total de chacun des programmes : accès à un module | aucun n'est à `**` ; pas de ligne = permis |
| `LigneExigee(programme)` | existence d'une ligne PRT000P1 | une ligne existe et son Total n'est pas `**` : **refus par défaut** (comme `PRTENTRA`, `DOS901`) |
| `ToujoursPermis` | rien | toujours : module sans contrôle aujourd'hui |
| `Atelier(colonne)` | droit `AUTO_*` de USERS_TAB (tablettes) | **pas encore lue** : `NotSupportedException`, la lecture s'écrit avec la conversion du module Atelier |

Le module déclare ses droits à côté de sa `DescriptionModule`. Exemple (Commandes,
`NetPrint.Modules.Ventes.Contrats/DroitsCommandesCatalogue.cs`) :

```csharp
public const string Editer = "commandes.editer";

new(Editer, "Commandes : éditer", "Commandes", new TraductionAncienne.Option("DOS500C", 7)),
new(ForcerEncours, "Encours : forcer le dépassement", "Commandes", new TraductionAncienne.LigneExigee("DOS901")),
new(Acceder, "Commandes : accéder", "Commandes", new TraductionAncienne.AucunTotal("DOS500", "DOSMEN"), SensiblePortee: true),
```

Le catalogue (`CatalogueDroits`, singleton) réunit les droits de tous les modules et ceux du Noyau (`DroitsNoyau` :
`administration.connexions`, qui remplace l'ancien contrôle de `PRTENTRA`).

## 3. Le réglage `Droits:Modele`

| Valeur | Effet |
| --- | --- |
| absent, vide ou `Ancien` (insensible à la casse) | source ancienne : PRT000P1 et B000F |
| `Nouveau` | **le démarrage échoue** : « Droits:Modele = Nouveau : le nouveau modèle n'est pas encore disponible. » |
| toute autre valeur (faute de frappe, nombre) | **le démarrage échoue** : « Droits:Modele inconnu : « … » (Ancien ou Nouveau). » |

Le réglage est lu par `Program.cs` avant `builder.Build()` (comme `ReglagesEntra`) : une valeur refusée arrête le démarrage
avant tout service de fond (file des travaux, journal des incidents). Le service hébergé `ValidationReglagesDroits` le relit
(pour tout autre hôte qui appelle `AddNoyau`) et valide le catalogue.

Au démarrage, le journal note une ligne d'information « Droits : modèle Ancien (PRT000P1) » (elle deviendra un
avertissement quand la position `Nouveau` existera).

En position `Ancien` :

- **aucun cache** dans `IDroits` : PRT000P1 est relu à chaque contrôle, comme avant (`ModulesAutorises` garde sa mémoire
  par circuit, comme avant). Un écran qui demande plusieurs droits d'un coup (`DroitsAsync`) ne lit chaque programme
  qu'une fois pour cet appel (`ISourceDroitsGroupee`) ; rien n'est gardé d'un appel à l'autre ;
- **lecture impossible = comme avant** : un contrôle de service laisse remonter l'exception ; le masquage des modules
  (`ModulesAutorises`) garde le module affiché, le service du module contrôlant encore. Le refus sur échec de lecture
  (« droits indisponibles ») viendra avec la position `Nouveau` ;
- **mode démo sans base inchangé** (`IDroitsProgrammes`) : tout est permis, sauf les droits `LigneExigee`, refusés
  faute de ligne ;
- aucune fonction nouvelle (pas de niveau, pas de portée réglable) : elles n'existent qu'en `Nouveau`.

### Règle de lecture d'une ligne PRT000P1

Pour (programme, profil) : **la ligne du profil** (`AUSR` = profil) ; sinon **la ligne du groupe sans profil** (`AUSR` à
blanc, `AGROUP` = groupe du profil dans AI00F) ; sinon aucune ligne. C'est **la règle standard, appliquée partout depuis
le 08/12/2026** (décision de David) : par `IDroits`, et par les lecteurs pas encore convertis (`DroitsFacturationDb2`,
`OprDb2`, `SaisieEnteteDossierDb2`, `ComplementsDevisDb2`, `ProduitsDb2`, `ArticlesDb2`). Les anciennes lectures prenaient
la ligne du groupe par `AGROUP` seul, donc pouvaient retenir (au hasard du `FETCH FIRST`) la ligne personnelle d'un autre
profil du groupe. Un profil du groupe sans ligne personnelle reçoit maintenant la ligne du groupe, ou aucune. C'est le
seul changement de comportement connu ; l'effet peut aller dans les deux sens :

- **élargissement** (`DOS500C` et tout programme où l'absence de ligne vaut « permis ») : s'il n'y a pas de ligne de groupe à `AUSR` blanc, le profil passe de « restreint comme
  le collègue » à « tout permis » ;
- **perte** (`DOS901`, refus par défaut) : un profil qui forçait l'encours grâce à la ligne d'un collègue ne le peut plus.

Sur NP11F, aucune ligne de PRT000P1 n'a à la fois un profil et un groupe (constat du 08/12/2026, tous programmes) ; pour
les Commandes, `EquivalenceCommandesTests` l'**exige** (le test échoue si un profil est exposé ; ne pas retirer ce
contrôle, le dire à David). NP11F ne dit rien des bases des clients : **avant de livrer sur une base**, y passer cette
requête (`<bib>` = bibliothèque de fichiers du client), qui couvre tous les programmes :

```sql
SELECT APGM, AGROUP, AUSR FROM <bib>.PRT000P1
WHERE AUSR <> ' ' AND AGROUP <> ' '
ORDER BY APGM, AGROUP, AUSR
```

Une ligne rendue : les profils de ce groupe `AGROUP` qui n'ont pas de ligne personnelle pour ce programme changent de
réponse. À traiter avec David et le client avant la mise en service.

## 4. La portée des données

`Portee` : `Portee.Tout`, ou **limitée au représentant** (`Limitee = true`, `Representant`). Elle ne se lit que sur un droit
déclaré `SensiblePortee` ; les autres rendent `Tout`. Lecture d'origine (B000F, `PorteeAncienneDb2`), conservée telle
quelle :

- pas de ligne du profil dans la société : `Tout` ;
- `ILIMIT = 'O'` : limitée au représentant `RREPR` ;
- `ILIMIT` autre que `'O'` : `Tout`.

**Un profil limité sans représentant** (`RREPR` vide) **reste limité, au représentant 0** : il ne voit que les dossiers sans
représentant, jamais « tout ». Le module des Commandes l'exprime par `LectureDroitsCommandes.RepresentantImpose` (`null` =
pas de restriction).

## 5. Les Commandes, module pilote

Ce qui est converti : `DescriptionModule` « Commandes clients » (`DroitAcces` = `commandes.acceder`, `Droits` =
`DroitsCommandesCatalogue.Commandes`) et « Tableau de bord EDI » (`edi.acceder`, `DroitsCommandesCatalogue.Edi`), à la place
de `Programme`. Les services, écrans et API des commandes et de l'EDI ne lisent plus PRT000P1, ni B000F **pour les
droits** (B000F reste lu pour le nom, le taux de commission et le type du représentant : `ArcCommandeDb2`,
`SaisieCommandesDb2`, `LignesCommandeDb2`, `RequeteListeCommandes`).

- Traduction : création et **solde / réactivation** = `DOS500C` option 2 (`commandes.creer`, `commandes.solder` : deux droits
  distincts qui se lisent pareil aujourd'hui), modification = 3, suppression = 4, édition = 7, forçage de l'encours = ligne
  `DOS901`, accès = aucun Total à `**` sur `DOS500` et `DOSMEN` ; EDI = `PCTABBORDE`.
- Le masquage des modules (`ModulesAutorises`) et le 403 des API d'un module interdit (`AdressesProtegeesWeb`) contrôlent
  un module converti par `IDroits.PeutAsync(DroitAcces)` ; un module non converti garde son contrôle par `Programme`.
  Le refus d'accès d'une API d'un module converti dit « Vous n'avez pas accès au module « … » ».

### Ce que la preuve sur NP11F établit, et ses limites

`EquivalenceCommandesTests` (tests de Ventes, lecture seule) compare, pour **tous les profils d'AI00F**, la réponse de
chaque droit des Commandes et de l'EDI à une réponse de référence recalculée en mémoire par `EquivalenceAncienne`, sans
réutiliser le code testé ; de même la portée, pour les sociétés 1, 8 et 25, contre B000F. Un écart est un défaut de la
traduction.

Constat sur NP11F au 08/12/2026 :

- **droits d'accès** (`DOS500`, `DOSMEN`, `PCTABBORDE`), lus par ligne du profil ou ligne de groupe : prouvés par la base
  (45 profils, 90 comparaisons sur les 2 droits d'accès). Les 270 autres comparaisons (droits sur `DOS500C` et `DOS901`) ne
  prouvent que le cas « pas de ligne » : aucune ligne `DOS500C` = permis, aucune ligne `DOS901` = forçage refusé ;
- **règle de groupe corrigée** : aucun profil exposé, **exigé** par le test (voir § 3) ;
- **portée** : profil absent de B000F (185) et non limité, prouvés. Aucun profil limité à ligne B000F unique ; trois
  (société, profil) ont plusieurs lignes B000F aux réponses différentes (1/MBRUN, 1/XTREMOSA, 8/BESSERO) : la portée obtenue
  doit être **l'une** des réponses possibles, et deux d'entre elles sont limitées (représentants 120 et 56). La lecture d'un
  profil limité par `PorteeAncienneDb2` a donc été exercée sur la base (constat du 08/12/2026, pas une garantie du test), sans que la ligne retenue soit déterminée (la lecture
  d'origine, `FETCH FIRST` sans ordre, ne l'était pas non plus) ;
- **préséance de la ligne du profil sur celle du groupe** : aucun cas sur les programmes des Commandes, mais
  `DroitsProgrammesDb2Tests.La_ligne_du_profil_remplace_celle_de_son_groupe` cherche dans tout PRT000P1 et vérifie que
  `IDroitsProgrammes.LireExplicitesAsync` rend la ligne du profil (8 options comparées) : 8 cas, dont 6 aux options
  différentes (`DEV100`, `PRT465`, `PRT510`). Même requête pour tous les programmes : prouvée sur la base ;
- **NP11F n'a ni ligne `DOS500C`, ni ligne `DOS901`** : rangs d'option et refus par défaut ne sont prouvés que sans base
  (`SourceDroitsAncienneTests` : chaque rang d'option, `LigneExigee`, `AucunTotal`).

Prouvé sans base : traduction d'une ligne B000F en portée, profil limité sans représentant = représentant 0 compris
(`PorteeAncienneDb2Tests`, sur `PorteeAncienneDb2.Depuis` ; `ConsultationCommandesServiceTests` côté service). Le SQL de
la lecture B000F est celui d'origine.

### Limites des preuves

- **Seulement sur un poste qui a la base** (`[FactDb2]`, ignorés par l'intégration continue) : toute l'équivalence avec
  PRT000P1 et B000F, la préséance, et « solder exige `commandes.solder` et non `commandes.creer` » côté service
  (`SaisieLignesDb2Tests` ; le test bUnit ne couvre que le bouton).
- **Nulle part** : le 403 des trois API d'ARC des Commandes (`VentesModule.cs`), faute de banc d'essai d'API ; la résolution
  de `IDroits` dans l'application réelle (seul `CablageDroitsTests` construit le graphe, avec des substituts) : à vérifier
  en rejouant les parcours Playwright des Commandes.
- **Hors des données de test** : les bases des clients (requête du § 3 avant chaque livraison).

## 6. Convertir un module, pas à pas

Une demande de fusion par module, par son développeur. Le comportement des droits ne change pas.

1. **Déclarer le catalogue du module** : une classe dans son projet `.Contrats`, comme `DroitsCommandesCatalogue` : un
   code par contrôle d'aujourd'hui (même granularité), le libellé, le groupe, la traduction qui reproduit **exactement** la
   lecture actuelle (programme et option PRT000P1, ou `AucunTotal` pour l'accès), `SensiblePortee` si le module limite au
   représentant. Un droit d'accès par module (jamais de forme `Atelier` : refusé au démarrage).

   **Une lecture d'aujourd'hui qui ne s'exprime par aucune des cinq formes** (exemples : la Production lit `DOS500C` en
   appliquant aussi le Total) : **ne pas la forcer** dans une forme approchée. Le signaler (demande de fusion, suivi du module) :
   une forme de traduction sera ajoutée avec ce module (dans `TraductionAncienne`, sa lecture dans `SourceDroitsAncienne`
   **et** sa référence dans `EquivalenceAncienne.Permis`, qui lève sinon).
2. **`DescriptionModule`** : renseigner `DroitAcces` (code du droit d'accès) et `Droits` (la liste), et **retirer
   `Programme`** (les deux ne se mélangent pas) :

   ```csharp
   DroitAcces: DroitsCommandesCatalogue.Acceder,
   Droits: DroitsCommandesCatalogue.Commandes
   ```

3. **Remplacer chaque contrôle** par `IDroits` (injecté), **en gardant le message** d'aujourd'hui : `ExigerAsync` pour un
   refus, `PeutAsync` ou `DroitsAsync` pour griser un bouton, `PorteeAsync` pour le représentant. Supprimer la lecture
   directe de PRT000P1 et de B000F, ainsi que l'ancien service de droits du module s'il n'a plus de lecteur :

   ```csharp
   await droits.ExigerAsync(DroitsCommandesCatalogue.Editer, "Vous n'êtes pas autorisé à éditer les commandes.", ct);
   ```

4. **403 dans les API** : dans chaque point d'entrée qui attrape `RegleMetierException`, ajouter avant lui :

   ```csharp
   catch (AccesRefuseException ex)
   {
       return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
   }
   ```

   Sans cela, le refus tombe dans le `catch` suivant (404, ou 500 s'il n'y en a pas).

   **Un écran** affiche le refus dans l'écran **à condition d'attraper `RegleMetierException`** autour de l'appel du service
   (sinon : « Cet écran a rencontré une erreur »). Attention aux `catch (RegleMetierException) { }` vides (recherches
   globales, `RechercheVentes`) : ils avalent désormais aussi un refus, en silence.
5. **Test d'équivalence sur NP11F**, sur le modèle de `EquivalenceCommandesTests`.
   - **`InternalsVisibleTo`** : `SourceDroitsAncienne`, `DroitsProgrammesDb2`, `PorteeAncienneDb2` et `ServiceDroits` sont
     internes au Noyau, ouvert aujourd'hui à `NetPrint.Noyau.Tests` et `NetPrint.Modules.Ventes.Tests` seulement. Ajouter le
     projet de tests du module dans `src/NetPrint.Noyau/NetPrint.Noyau.csproj` :

     ```xml
     <InternalsVisibleTo Include="NetPrint.Modules.Facturation.Tests" />
     ```

   - **`EquivalenceAncienne`** (référence indépendante) : la lier dans le projet de tests du module (elle vit dans
     `NetPrint.Noyau.Tests`, les projets de tests ne se référencent pas) :

     ```xml
     <Compile Include="..\NetPrint.Noyau.Tests\Droits\EquivalenceAncienne.cs" Link="Droits\EquivalenceAncienne.cs" />
     ```

   - **`DroitsSimules` et `DroitsRefuses`** (`tests/NetPrint.Modules.Ventes.Tests/Commandes/DroitsSimules.cs`) : le vrai
     `ServiceDroits` sur des options PRT000P1 et une portée simulées, et un `IDroits` qui refuse des codes choisis, pour les
     tests des services et des écrans. Ils dépendent des Ventes (catalogue construit par `AddModuleVentes`, utilisateur
     factice, `BaseDeTest`) : les **recopier** dans les tests du module en remplaçant le catalogue par celui du module ; si
     un troisième module en a besoin, en sortir la partie commune dans `NetPrint.Noyau.Tests` et la lier par fichier comme
     `EquivalenceAncienne`.

   Comparer ensuite, pour tous les profils, `source.PeutAsync` à `eq.Permis`, et la portée à B000F ; garder les contrôles qui
   empêchent la preuve de passer à vide (nombre de comparaisons, profils exposés à la règle de groupe). Écrire à part, sans
   base, ce que NP11F ne contient pas et que le code permet de tester (rangs d'option, refus par défaut, représentant d'un
   profil limité).
6. **Retirer de `LecteursRestants`** (`tests/NetPrint.Architecture.Tests/ReglesDroits.cs`) les fichiers du module qui ne
   lisent plus `PRT000P1` ni `ILIMIT`. Le test d'architecture échoue dans les deux sens : un **nouveau** fichier qui lit ces
   tables, ou un fichier de la liste qui ne les lit plus (le retirer).
7. **Ajouter le code du module** à la liste des modules convertis de `Un_module_converti_n_a_plus_de_programme`
   (`ReglesDroits.cs`), qui échoue si un module attendu n'est plus converti.
8. `dotnet build NetPrint_Prototype.slnx`, `dotnet test NetPrint_Prototype.slnx`, puis **rejouer les parcours Playwright du
   module** (`tests/NetPrint.Parcours`) sur l'application locale : seule vérification du graphe d'injection réel et des
   refus affichés dans les écrans.

## 7. Ce qui reste

- **Modules à convertir** (fichiers de `LecteursRestants`) : Facturation (`ConsultationFacturesDb2`, `DroitsFacturationDb2`),
  Logistique (`ConsultationBlDb2`, `OprDb2`), Production (`SaisieEnteteDossierDb2`), Ventes hors Commandes (devis :
  `DroitsDevis`, `ConsultationDevisDb2`, `ComplementsDevisDb2`, écrans des devis ; articles ; clients ; produits), et dans le
  Noyau et le Web : écriture des articles (SPF010), société refusée (STE, `DroitsSocietes`), représentant imposé de
  `TiersDb2`, `ControleAcces`, messages d'accès (`AdressesProtegeesWeb`, `EndpointsCompte`, `MainLayout`),
  `AdministrationEntra`.
- **Droits `AUTO_*` de l'atelier** : la forme `Atelier` est déclarée, sa lecture s'écrit avec la conversion du module Atelier.
- **Modèle neuf et écrans d'administration** : services, niveaux, affectations, exceptions, cache, refus « droits
  indisponibles » sur échec de lecture.
- **Bascule par client** : reprise des anciens droits, rapport d'écarts, puis `Droits:Modele` = `Nouveau`.
- **Nettoyage final** de la position `Ancien` (traduction, anciens services), inscrit dans
  `docs/suivi-prod/a-faire/commun.md`.

## 8. Pièces

| Pièce | Rôle |
| --- | --- |
| `Socle/Droits/Droit.cs`, `TraductionAncienne.cs`, `Portee.cs` | Un droit, ses cinq traductions, la portée |
| `Socle/Communs.cs` | `AccesRefuseException` (hérite de `RegleMetierException`) |
| `Noyau/Droits/IDroits.cs` | `IDroits`, `ISourceDroits`, implémentation du service |
| `Noyau/Droits/CatalogueDroits.cs`, `DroitsNoyau.cs` | Réunion des droits des modules, contrôles de démarrage |
| `Noyau/Droits/ReglagesDroits.cs` | Lecture de `Droits:Modele`, refus de démarrer |
| `Noyau/Droits/SourceDroitsAncienne.cs`, `PorteeAncienneDb2.cs` | Position `Ancien` : PRT000P1 (par `IDroitsProgrammes`) et B000F |
| `Ventes.Contrats/DroitsCommandesCatalogue.cs` | Droits des Commandes et de l'EDI, modèle à suivre |
| `Ventes/Services/LectureDroitsCommandes.cs` | Représentant imposé et droits des boutons |
| `Web/Composants/ModulesAutorises.cs`, `Web/Compte/AdressesProtegeesWeb.cs` | Masquage des modules, 403 des API |
| `tests/NetPrint.Noyau.Tests/Droits/EquivalenceAncienne.cs` | Référence indépendante, partagée par fichier lié |
| `tests/NetPrint.Architecture.Tests/ReglesDroits.cs` | Interdit toute nouvelle lecture de PRT000P1 / ILIMIT (`LecteursRestants`) |
