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
« permis » silencieux. Il en va de même d'un code **déclaré deux fois**, ou d'un `DroitAcces` de module absent de ses
`Droits` : le démarrage échoue (`ValidationReglagesDroits` résout le catalogue au lancement).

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

Au démarrage, le journal note une ligne d'information « Droits : modèle Ancien (PRT000P1) » (elle deviendra un
avertissement quand la position `Nouveau` existera).

En position `Ancien` :

- **aucun cache** dans `IDroits` : PRT000P1 est relu à chaque contrôle, comme avant (`ModulesAutorises` garde sa mémoire
  par circuit, comme avant) ;
- **lecture impossible = comme avant** : un contrôle de service laisse remonter l'exception ; le masquage des modules
  (`ModulesAutorises`) garde le module affiché, le service du module contrôlant encore. Le refus sur échec de lecture
  (« droits indisponibles ») viendra avec la position `Nouveau` ;
- **mode démo sans base inchangé** (`IDroitsProgrammes`) : tout est permis, sauf les droits `LigneExigee`, refusés
  faute de ligne ;
- aucune fonction nouvelle (pas de niveau, pas de portée réglable) : elles n'existent qu'en `Nouveau`.

### Règle de lecture d'une ligne PRT000P1

Pour (programme, profil) : **la ligne du profil** (`AUSR` = profil) ; sinon **la ligne du groupe sans profil** (`AUSR` à
blanc, `AGROUP` = groupe du profil dans AI00F) ; sinon aucune ligne. **Correction de ce lot** : l'ancienne lecture des
Commandes prenait la ligne du groupe par `AGROUP` seul, donc pouvait retenir la ligne personnelle d'un autre profil du
groupe. Aucun profil de NP11F n'est concerné (le test d'équivalence le constate).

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
de `Programme`. Les services, écrans et API des commandes et de l'EDI n'ouvrent plus ni PRT000P1 ni B000F.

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

NP11F **n'a ni ligne `DOS500C`, ni ligne `DOS901`, ni profil limité exploitable**. Ces cas ne sont donc pas prouvés par la
base : ils le sont par les tests sans base (`SourceDroitsAncienneTests` : lecture de chaque rang d'option, refus par défaut
d'une `LigneExigee`, `AucunTotal` ; `ConsultationCommandesServiceTests` : profil limité sans représentant = représentant 0).
Les tests d'équivalence le disent dans leur sortie, sans échouer. **Non prouvé sans base** : la règle « la ligne du profil
remplace celle du groupe » (elle vit dans la requête de `DroitsProgrammesDb2`, que seule NP11F exerce, et seulement pour les
profils qui s'y trouvent) et la lecture de B000F d'un profil limité (`PorteeAncienneDb2`) ; le SQL de cette lecture est
celui d'origine.

## 6. Convertir un module, pas à pas

Une demande de fusion par module, par son développeur. Le comportement des droits ne change pas.

1. **Déclarer le catalogue du module** : une classe dans son projet `.Contrats`, comme `DroitsCommandesCatalogue` : un
   code par contrôle d'aujourd'hui (même granularité), le libellé, le groupe, la traduction qui reproduit **exactement** la
   lecture actuelle (programme et option PRT000P1, ou `AucunTotal` pour l'accès), `SensiblePortee` si le module limite au
   représentant. Un droit d'accès par module.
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

   Sans cela, le refus tombe dans le `catch` suivant (404, ou 500 s'il n'y en a pas). Un écran n'a rien à ajouter.
5. **Test d'équivalence sur NP11F**, sur le modèle de `EquivalenceCommandesTests` : lier `EquivalenceAncienne` dans le projet
   de tests du module (il vit dans `NetPrint.Noyau.Tests`, les projets de tests ne se référencent pas) :

   ```xml
   <Compile Include="..\NetPrint.Noyau.Tests\Droits\EquivalenceAncienne.cs" Link="Droits\EquivalenceAncienne.cs" />
   ```

   puis comparer, pour tous les profils, `source.PeutAsync` à `eq.Permis`, et la portée à B000F. Écrire à part, sans base, ce
   que NP11F ne contient pas et que le code permet de tester (rangs d'option, refus par défaut, représentant d'un profil limité).
6. **Retirer de `LecteursRestants`** (`tests/NetPrint.Architecture.Tests/ReglesDroits.cs`) les fichiers du module qui ne
   lisent plus `PRT000P1` ni `ILIMIT`. Le test d'architecture échoue dans les deux sens : un **nouveau** fichier qui lit ces
   tables, ou un fichier de la liste qui ne les lit plus (le retirer).
7. `dotnet build NetPrint_Prototype.slnx`, `dotnet test NetPrint_Prototype.slnx`.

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
