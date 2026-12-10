# Service unique des droits

Tous les contrôles de droits passent par un seul service, `IDroits` (Noyau). Conception d'ensemble (modèle neuf, espace
Administration, bascule par client) : `docs/superpowers/specs/2026-12-08-administration-droits-design.md`. Ce guide décrit
**ce que fait le code aujourd'hui** (étape 1 du chantier : service et catalogue, position `Ancien`, modules des Commandes
et de Ventes convertis, § 5) et **comment convertir un module**.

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

Sept formes de traduction (`TraductionAncienne`) :

| Forme | Se lit | Si le droit est permis |
| --- | --- | --- |
| `Option(programme, rang)` | option 1 à 8 d'un programme PRT000P1 (1 = Total, 2 = Création, 3 = Modification, 4 = Suppression, 5 = Visualisation, 6 = Calcul, 7 = Édition, 8 = MAJ) | option différente de `**` ; **pas de ligne = permis** |
| `OptionEtTotal(programme, rang)` | option 2 à 8 d'un programme **et** son option Total (rang 1 refusé à la construction : utiliser `Option`) | ni le Total ni l'option du rang ne valent `**` ; **pas de ligne = permis**. Un Total à `**` refuse donc tout le programme, une option seule à `**` ne refuse que son action |
| `AucunTotal(programmes…)` | option Total de chacun des programmes : accès à un module | aucun n'est à `**` ; pas de ligne = permis |
| `LigneExigee(programme)` | existence d'une ligne PRT000P1 | une ligne existe et son Total n'est pas `**` : **refus par défaut** (comme `PRTENTRA`, `DOS901`) |
| `ToujoursPermis` | rien | toujours : module sans contrôle aujourd'hui |
| `SeulementNouveau` | rien | jamais : droit qui n'existe que dans le nouveau modèle (droits `mcp.*` du serveur MCP) |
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
connexions Microsoft, articles, tiers ; § 5).

## 3. Le réglage `Droits:Modele`

| Valeur | Effet |
| --- | --- |
| absent, vide ou `Ancien` (insensible à la casse) | source ancienne : PRT000P1, B000F et lignes de société |
| `Nouveau` (insensible à la casse) | source nouvelle : tables `DRT*` (ouverte le 09/12/2026) |
| toute autre valeur (faute de frappe, nombre) | **le démarrage échoue** : « Droits:Modele inconnu : « … » (Ancien ou Nouveau). » |

Le réglage est lu par `Program.cs` avant `builder.Build()` (comme `ReglagesEntra`) : une valeur refusée arrête le démarrage
avant tout service de fond (file des travaux, journal des incidents). Le service hébergé `ValidationReglagesDroits` le relit
(pour tout autre hôte qui appelle `AddNoyau`) et valide le catalogue.

Au démarrage, le journal note la position : un **avertissement** en `Ancien` (« Droits : position Ancien (droits de
l'ancien système)… », garde-fou contre la cohabitation), une ligne d'information en `Nouveau`.

### Position `Nouveau`

La source est `SourceDroitsNouvelleDb2` : elle interroge le modèle lu dans les tables `DRT*` (règles de
`SourceDroitsNouvelle`, § 7), gardé en mémoire pour toute l'application par `CacheModeleNouveau`.

- **Position figée au démarrage** (`PositionDroits`) : modifier le réglage pendant que l'application tourne ne change rien,
  il faut redémarrer.
- **Cache** : le modèle est relu au plus tard toutes les 5 minutes, et aussitôt après chaque écriture d'administration
  validée sur ce serveur (`ModeleNouveauDb2` vide le cache). Une seule relecture à la fois ; à l'échéance, les autres
  contrôles continuent avec le modèle en mémoire. Avec plusieurs serveurs sur la même base, un changement fait sur l'un est
  vu par les autres à l'échéance.
- **Lecture impossible** (base en panne, modèle incohérent après une seconde lecture) : si un modèle a déjà été lu, il
  continue de servir, même juste après une écriture, et l'erreur est écrite au journal ; nouvel essai 30 secondes plus tard.
  Sinon l'action est refusée par `DroitsIndisponiblesException` (« Droits indisponibles : la lecture des droits a échoué… ») :
  une règle métier affichée telle quelle, qui n'est pas un « accès refusé ». À la connexion, `ControleAcces` la traite
  comme une panne de lecture. Limites connues, au suivi commun : les API la rendent comme une règle métier ordinaire
  (404 ou 400, pas 503), et la recherche générale répond « aucun résultat » pendant la panne.
- **Société** : ouverte si l'utilisateur est actif et présent sur la société (le code de sa présence est le profil de la
  session).
- **Profil déclaré** (10/12/2026) : à la connexion, `IUtilisateurs.ExisteAsync` ne lit plus `AI00F` mais le nouveau
  modèle : un utilisateur actif porte ce code sur au moins une société (ou c'est le super-administrateur). Un utilisateur
  créé dans les écrans se connecte donc sans ligne `AI00F`. Son mail externe (`EmailAsync`, expéditeur des envois) vient
  aussi de sa fiche ; code inconnu du modèle, ou porté par deux personnes selon la société : `AI00F`, comme avant.
  Preuve sur NP11F : un utilisateur d'essai sans profil `AI00F` s'est connecté sur sa société et a été refusé sur une
  autre (puis retiré).
- **Mode démo sans base** : tout est permis.
- **Droits du serveur MCP** : la table `DRTRES` est mise d'accord avec la position à chaque démarrage (publiée en
  `Nouveau`, vidée en `Ancien`, en 20 secondes au plus, sans jamais empêcher de démarrer), puis à chaque écriture
  d'administration. **Une base = une position** : deux applications réglées différemment sur la même base (NP11F partagée)
  se défont l'une l'autre cette table à chaque démarrage.
- **Aucun utilisateur dans le nouveau modèle** (reprise jamais jouée) : erreur au journal au démarrage ; personne ne peut se
  connecter, il faut revenir en `Ancien` pour jouer la reprise.
- **Reprise** : elle ne s'écrit plus que **forcée** (l'ancien système n'est plus la référence ; voir § 7, « Reprise forcée ») ;
  la simulation reste lisible.
- Les écrans Utilisateurs et Services disent que les changements s'appliquent aussitôt.

**Ce qui ne passe pas encore par le nouveau modèle**, même en `Nouveau` :

- la tablette d'atelier lit toujours `USERS_TAB` (comptes et droits `AUTO_*`) : module Atelier à convertir ;
- le module Sorties de fabrication est masqué d'après `PRT000P1` (`DOS600`) ;
- le compte Microsoft reste lié à un code par société (`PRTENTU`), pas à l'utilisateur lui-même ;
- la connexion par mot de passe suppose toujours un profil IBM i du même nom que le code (c'est l'IBM i qui vérifie le
  mot de passe) : un utilisateur créé dans NetPrint sans profil IBM i se connecte par son compte Microsoft ;
- l'écran « Connexions Microsoft » affiche les familles MCP d'après `PRT000P1` ;
- les sessions IBM i et tablette ne sont pas revérifiées toutes les 15 minutes (seules les sessions Microsoft le sont) ;
- une personne dont le code diffère d'une société à l'autre : le changement de société et le périmètre d'un administrateur
  posent la question avec le code de la session, donc la refusent sur les sociétés où elle porte un autre code (§ 7).

**Basculer une base** (NP11F d'abord) : jouer la reprise et lire son rapport d'écarts (écran Reprise) ; appliquer le script
`DRTRES` ; mettre `Droits:Modele` à `Nouveau` (`dotnet user-secrets set "Droits:Modele" "Nouveau"` dans `src/NetPrint.Web`,
ou la variable `Droits__Modele`) et redémarrer. Retour arrière : remettre `Ancien` et redémarrer ; les changements faits
entre-temps dans l'administration ne s'appliquent alors plus, droits MCP compris (la table `DRTRES` est vidée au démarrage). Essai du 09/12/2026 sur NP11F : démarrage, publication des
droits MCP (0 ligne), 17 parcours Playwright joués sans échec ni erreur au journal.

En position `Ancien` :

- **aucun cache** dans `IDroits` : PRT000P1 est relu à chaque contrôle, comme avant (`ModulesAutorises` garde sa mémoire
  par circuit, comme avant). Un écran qui demande plusieurs droits d'un coup (`DroitsAsync`) ne lit chaque programme
  qu'une fois pour cet appel (`ISourceDroitsGroupee`) ; rien n'est gardé d'un appel à l'autre ;
- **lecture impossible = comme avant** : un contrôle de service laisse remonter l'exception ; le masquage des modules
  (`ModulesAutorises`) garde le module affiché, le service du module contrôlant encore. Le refus sur échec de lecture
  (« droits indisponibles ») n'existe qu'en position `Nouveau` ;
- **mode démo sans base inchangé** (`IDroitsProgrammes`) : tout est permis, sauf les droits `LigneExigee`, refusés
  faute de ligne ;
- aucune fonction nouvelle (pas de niveau, pas de portée réglable) : elles n'existent qu'en `Nouveau`.

### Règle de lecture d'une ligne PRT000P1

Pour (programme, profil) : **la ligne du profil** (`AUSR` = profil) ; sinon **la ligne du groupe sans profil** (`AUSR` à
blanc, `AGROUP` = groupe du profil dans AI00F) ; sinon aucune ligne. C'est **la règle standard, appliquée partout depuis
le 08/12/2026** (décision de David) : par `IDroits`. Les anciennes lectures prenaient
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
représentant, jamais « tout ». Le module des Commandes l'exprime par `RepresentantImpose.Depuis` (Noyau ; `PorteeRepresentant.RepresentantImpose` côté Ventes ; `null` =
pas de restriction).

## 5. Les modules convertis

Convertis (leur `DescriptionModule` porte `DroitAcces` et `Droits`, plus de `Programme`) : Commandes, EDI, Devis,
Disponibilité, Clients, Articles, Produits, Proformas, Facturation, les quatre modules de la Logistique, les dossiers de
fabrication, et les droits du Noyau. Le test d'architecture `Un_module_converti_n_a_plus_de_programme` exige ces quatorze
modules (`PRODUCTION-DOSSIERS`, `VENTES`,
`VENTES-COMMANDES`, `VENTES-EDI`, `VENTES-DISPONIBILITE`, `VENTES-CLIENTS`, `VENTES-ARTICLES`, `VENTES-PRODUITS`,
`VENTES-PROFORMAS`, `FACTURATION`, `LOGISTIQUE-BL`, `LOGISTIQUE-LIVRAISONS`, `LOGISTIQUE-OPR`, `LOGISTIQUE-PREBL`).

| Module (code) | Droit (code) : libellé | Se lit (programme PRT000P1) |
| --- | --- | --- |
| Commandes (`VENTES-COMMANDES`) | `commandes.acceder` : Commandes : accéder (portée) | `AucunTotal` DOS500, DOSMEN |
| | `commandes.creer` : créer ; `commandes.solder` : solder et réactiver | `Option` DOS500C rang 2 (les deux) |
| | `commandes.modifier` : modifier ; `commandes.supprimer` : supprimer ; `commandes.editer` : éditer | `Option` DOS500C rangs 3, 4, 7 |
| | `commandes.forcer-encours` : Encours : forcer le dépassement | `LigneExigee` DOS901 |
| EDI (`VENTES-EDI`) | `edi.acceder` : EDI : accéder | `AucunTotal` PCTABBORDE |
| Devis (`VENTES`) | `devis.acceder` : Devis : accéder (portée) | `AucunTotal` DEV100, PCCONSDEVI |
| | `devis.creer` : créer ; `devis.modifier` : modifier ; `devis.detail` : voir le détail ; `devis.editer` : éditer (récapitulatif, offre) | `OptionEtTotal` DEV100 rangs 2, 3, 5, 7 |
| | `documents.supprimer` : Documents : supprimer (devis, clients, prospects) | `Option` PCDOCUMENT rang 1 |
| Disponibilité (`VENTES-DISPONIBILITE`) | `disponibilite.acceder` : Disponibilité : accéder | `AucunTotal` PCNAVIG |
| Clients (`VENTES-CLIENTS`) | `clients.acceder` : Clients : accéder | `ToujoursPermis` (aucun programme) |
| Articles (`VENTES-ARTICLES`) | `articles.acceder` : Articles : accéder | `AucunTotal` PCCONSART |
| Produits (`VENTES-PRODUITS`) | `produits.acceder` : Produits : accéder | `AucunTotal` MOD500 |
| | `produits.modifier` : modifier (dont tarifs, réactivation) ; `produits.cloturer` : clôturer | `OptionEtTotal` MOD500 rangs 3, 4 |
| Proformas (`VENTES-PROFORMAS`) | `proformas.acceder` : Proformas : accéder | `AucunTotal` PCPROFORMA |
| Facturation (`FACTURATION`) | `facturation.acceder` : Facturation : accéder (portée) | `AucunTotal` PCCONSFACT, FAC080 |
| | `factures.creer` : créer ; `factures.modifier` : modifier ; `factures.supprimer` : supprimer | `OptionEtTotal` FAC150 rangs 2, 3, 4 |
| | `factures.editer-definitif` : éditer en définitif (dont annuler une édition) | `Option` FAC200 rang 1 (le Total, pas l'option Édition) |
| | `factures.facturation-automatique` : lancer la facturation automatique | `Option` FAC400 rang 1 |
| | `factures.envoi-automatique` : lancer l'envoi automatique | `Option` PCFACAUTO rang 1 |
| | `comptabilisation.preparer` : préparer, journal et messages inter-sociétés | `Option` FAC210 rang 1 |
| | `comptabilisation.comptabiliser` : comptabiliser | `OptionEtTotal` FAC210 rang 8 (Total ou MAJ) |
| | `factures.creer-compteurs` : créer les compteurs | `OptionEtTotal` FAC040 rang 2 |
| Bons de livraison (`LOGISTIQUE-BL`) | `bl.acceder` : Bons de livraison : accéder (portée) | `AucunTotal` PCCONSBL, EXP010 |
| Livraisons à effectuer (`LOGISTIQUE-LIVRAISONS`) | `livraisons.acceder` : accéder (portée ; aussi la liste de préparation) | `AucunTotal` PCLIVREFF |
| Ordres de préparation (`LOGISTIQUE-OPR`) | `opr.acceder` : accéder (portée ; aussi celle des pré-BL) | `AucunTotal` OPR100 |
| | `opr.creer` : créer ; `opr.modifier` : modifier et livrer (dont transformer un pré-BL) ; `opr.supprimer` ; `opr.editer` | `OptionEtTotal` OPR100 rangs 2, 3, 4, 7 |
| Pré-BL palettes (`LOGISTIQUE-PREBL`) | `prebl.acceder` : accéder (ses écrans appliquent les droits `opr.*`) | `ToujoursPermis` (aucun programme avant) |
| Dossiers de fabrication (`PRODUCTION-DOSSIERS`) | `dossiers.acceder` : Dossiers de fabrication : accéder | `AucunTotal` DOSMEN |
| | `dossiers.creer` : créer (dont copier, renouveler, ouvrir un OF) ; `dossiers.modifier` : modifier (en-tête et chapitres) ; `dossiers.editer` : éditer | `OptionEtTotal` DOS500C rangs 2, 3, 7 |
| | `reservations.creer`, `reservations.modifier`, `reservations.supprimer` : réservations de stock d'un dossier | `OptionEtTotal` STO100 rangs 2, 3, 4 |
| Noyau | `administration.connexions` : Administrer les connexions Microsoft | `LigneExigee` PRTENTRA |
| | `articles.modifier` : Articles : modifier (dont réactivation) ; `articles.cloturer` : Articles : clôturer | `OptionEtTotal` SPF010 rangs 3, 4 |
| | `tiers.consulter` : Clients et prospects : consulter (portée) | `ToujoursPermis` |

Les catalogues sont `DroitsCommandesCatalogue`, `DroitsDevisCatalogue` et `DroitsVentesCatalogue` (dans
`NetPrint.Modules.Ventes.Contrats`), `DroitsFacturationCatalogue` (dans `NetPrint.Modules.Facturation.Contrats`) et `DroitsNoyau`. Les droits des articles (modifier, clôturer) sont ceux du Noyau
(service des articles) ; le module `VENTES-ARTICLES` n'a que l'accès. Les droits « portée » (`SensiblePortee`) sont
`commandes.acceder`, `devis.acceder`, `facturation.acceder` et `tiers.consulter`.

Écarts voulus de la conversion de Ventes (par rapport à la lecture d'avant) :

- messages de refus des devis : la parenthèse « (programme DEV100, PRT000P1) » disparaît ;
- message de refus d'un module converti (valable pour chaque module converti : Devis, Disponibilité, Articles, Produits, Proformas, Clients…) : avant « Votre profil n'a pas accès au module « Produits » (MOD500, PRT000P1). », après « Vous n'avez pas accès au module « Produits ». » (écrans et API) ;
- refus d'une saisie de devis : `AccesRefuseException` au lieu d'`InvalidOperationException` (même message à l'écran) ;
  récapitulatif PDF refusé : 403 de l'API au lieu de 502 ;
- `devis.acceder` regarde `DEV100` **et** `PCCONSDEVI` (les services ne regardaient que `DEV100`) : la recherche globale
  n'interroge plus les devis d'un profil à qui le module est interdit par `PCCONSDEVI` ;
- produits, articles et documents en mode démo sans base : tout est permis (ils tentaient une connexion) ;
- l'option Création de `MOD500` et de `SPF010` était lue et jamais utilisée : elle n'est pas reprise.

### La façade `DroitsDevis` et `RepresentantImpose.Depuis`

`DroitsDevis` (Ventes, `Services/DroitsDevis.cs`) **reste** : c'est une façade mince sur `IDroits` (`LireAsync` : les cinq
droits des devis en un appel, `RepresentantImposeAsync` : « mes devis »). Elle est injectée dans plusieurs services des
devis, dont celui des Offres (`OffresDevisService`, domaine de Julien) : en la gardant, leurs appelants ne changent pas.
Son paramètre `profil` n'est plus lu (l'utilisateur vient de la session).

`RepresentantImpose.Depuis(portee)` (Noyau) est la **conversion commune** portée → représentant imposé (`null` = pas de
restriction ; limitée sans représentant = 0) : utilisée par les tiers du Noyau et, par `PorteeRepresentant`, par les
devis et les commandes.

### Les Commandes, module pilote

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

### Commandes : ce que la preuve sur NP11F établit, et ses limites

`EquivalenceCommandesTests` (tests de Ventes, lecture seule) compare, pour **tous les profils d'AI00F**, la réponse de
chaque droit des Commandes et de l'EDI à une réponse de référence recalculée en mémoire par `EquivalenceAncienne`, sans
réutiliser le code testé ; de même la portée, pour les sociétés 1, 8 et 25, contre B000F. Un écart est un défaut de la
traduction.

Constat sur NP11F au 08/12/2026 :

- **droits d'accès** (`DOS500`, `DOSMEN`, `PCTABBORDE`), lus par ligne du profil ou ligne de groupe : prouvés par la base
  (45 profils, 90 comparaisons sur les 2 droits d'accès). Les 270 autres comparaisons (droits sur `DOS500C` et `DOS901`) ne
  prouvent que le cas « pas de ligne » : aucune ligne `DOS500C` = permis, aucune ligne `DOS901` = forçage refusé ;
- **règle de groupe corrigée** : aucun profil exposé, **exigé** par le test (voir § 3) ;
- **portée** : couple (société, profil) absent de B000F (185 sur 192) et non limité, prouvés. Aucun profil limité à ligne B000F unique ; trois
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

### Commandes : limites des preuves

- **Seulement sur un poste qui a la base** (`[FactDb2]`, ignorés par l'intégration continue) : toute l'équivalence avec
  PRT000P1 et B000F, la préséance, et « solder exige `commandes.solder` et non `commandes.creer` » côté service
  (`SaisieLignesDb2Tests` ; le test bUnit ne couvre que le bouton).
- **Nulle part** : le 403 des trois API d'ARC des Commandes (`VentesModule.cs`), faute de banc d'essai d'API ; la résolution
  de `IDroits` dans l'application réelle (seul `CablageDroitsTests` construit le graphe, avec des substituts) : à vérifier
  en rejouant les parcours Playwright des Commandes.
- **Hors des données de test** : les bases des clients (requête du § 3 avant chaque livraison).

### Ventes et Noyau : limites des preuves (08/12/2026)

Tests : `EquivalenceVentesTests` (tests de Ventes) et `EquivalenceNoyauTests` (tests du Noyau), qui partagent
`EquivalenceAncienne` ; en plus, sans base, une table de traduction **écrite à la main** par module
(`La_traduction_des_droits_est_celle_d_aujourd_hui`) comparée aux catalogues dans les deux sens.

Ce que NP11F prouve (lecture seule) :

- **45 profils** d'AI00F, aucune comparaison exclue, **aucun écart** : 585 comparaisons pour les 13 droits de Ventes,
  180 pour les 4 droits du Noyau ;
- lignes PRT000P1 trouvées (personnelles / de groupe) : `DEV100` 9 / 2, `PCCONSDEVI` 3 / 0, `PCDOCUMENT` 1 / 0, `MOD500` 1 / 1,
  `PCNAVIG` 3 / 0, `PCPROFORMA` 1 / 0, `PCCONSART` 5 / 0, `PRTENTRA` 1 / 0 ; aucun profil exposé à la règle de groupe sur
  ces programmes ;
- refus et permis présents pour les quatre droits `OptionEtTotal` de `DEV100` ; 9 profils sont refusés sur au moins un
  d'eux ;
- portée des devis et des tiers : 64 profils (AI00F et B000F) x 3 sociétés (1, 8, 25) = 192 comparaisons chacun, aucun
  écart ; 185 couples (société, profil) absents de B000F sur 192, **aucun limité à une ligne B000F unique**, trois (société, profil) à lignes
  divergentes (1/MBRUN, 1/XTREMOSA, 8/BESSERO), dont deux avec une portée limitée obtenue.

Ce que NP11F ne prouve **pas** (prouvé seulement par les tests sans base) :

- le refus venu de l'**option seule** : sur la base, presque tous les refus viennent du Total à `**` ; seul le rang 3 de
  `DEV100` (`devis.modifier`, 1 profil) est prouvé par l'option. Les rangs 2, 5 et 7 de `DEV100` et les rangs 3 et 4 de
  `MOD500` ne le sont que sans base (`SourceDroitsAncienneTests`, `DroitsDevisTests`, `DroitsProduitsTests`) ;
- **`SPF010` n'a aucune ligne** : `articles.modifier` et `articles.cloturer` ne prouvent que « pas de ligne = permis »
  (rangs et refus par le Total : sans base) ;
- `clients.acceder` et `tiers.consulter` (`ToujoursPermis`) ne prouvent rien sur PRT000P1 ;
- les autres refus reposent sur 1 à 5 profils ;
- la lecture d'une ligne B000F limitée **unique** (aucun cas sur la base) : `PorteeAncienneDb2Tests`, sans base ;
- comme pour les Commandes : tout ce qui est `[FactDb2]` n'est pas rejoué par l'intégration continue, le 403 des API et
  la résolution de `IDroits` dans l'application réelle se vérifient en rejouant les parcours Playwright.

Comportements conservés tels quels (pas des écarts : non corrigés par ce lot, signalés à David dans
`docs/suivi-prod/a-faire/ventes.md`, § 1.20) : la liste des devis d'un profil limité sans représentant n'est pas
filtrée ; le PDF d'une offre déjà envoyée ne contrôle ni le droit ni le représentant ; le dépôt de documents n'a aucun droit
propre, et la préparation d'une modification de produit, de tarif ou d'article n'est contrôlée que par l'écran.

### Facturation : conversion et limites des preuves (08/12/2026)

Un seul lecteur de PRT000P1 (`DroitsFacturationDb2`, supprimé) et un seul du représentant limité (dans
`ConsultationFacturesDb2`, supprimé) servaient six services : toutes leurs règles s'expriment par les formes existantes.
Chaque refus garde son message d'avant, mot pour mot (« … (FAC200). », « … (FAC150). »…). Le représentant imposé se lit par
`IDroits.RepresentantImposeAsync` (`Services/PorteeFactures.cs`), **une fois par action** : les envois groupés et les pièces
inter-sociétés ne le relisent plus à chaque facture (`EditionFacturesService.EditerAsync` a une variante interne qui le
reçoit). Outillage de test propre au module : `DroitsSimules` et `DroitsRefuses` de
`tests/NetPrint.Modules.Facturation.Tests` (faux écrits à la main, sans NSubstitute ; compteurs `ProgrammesLus` et
`LecturesPortee`).

Écarts voulus : message de refus du module sans programme ; API `/api/facturation/journal-partiel` refusée par le droit :
403 au lieu de 400 ; mode démo sans base : droits permis (le lecteur tentait une connexion) ; profil lu sans ses espaces
en trop.

Ce que NP11F prouve (`EquivalenceFacturationTests`, lecture seule) : 45 profils x 10 droits = 450 comparaisons, aucun
écart, aucun profil exposé à la règle de groupe ; lignes PRT000P1 trouvées : `PCCONSFACT` 3, `FAC080` 1, `PCFACAUTO` 3
(toutes personnelles) ; 2 profils refusés sur `facturation.acceder` et 2 sur `factures.envoi-automatique` ; portée : 192
comparaisons sans écart (mêmes trois couples à lignes B000F divergentes que pour les devis).

Ce que NP11F ne prouve **pas** : **`FAC150`, `FAC200`, `FAC400`, `FAC210` et `FAC040` n'ont aucune ligne** sur la base.
Créer, modifier, supprimer une facture, éditer en définitif, lancer la facturation automatique, préparer et comptabiliser,
créer un compteur ne sont prouvés que par les tests sans base (`DroitsFacturationTests`, avec la table de traduction écrite
à la main de `DroitsFacturationCatalogueTests`). La portée sur la base passerait aussi avec une lecture qui ne limiterait
jamais (aucun profil limité à ligne B000F unique) : la limite au représentant est prouvée sans base
(`PorteeAncienneDb2Tests`) et par `PorteeFacturesTests` (portée simulée sur des factures réelles). Sans test : le 403 de
l'API, l'envoi automatique et les pièces inter-sociétés avec un profil limité (même variante d'édition que l'envoi manuel,
qui est testé), le refus d'accès à une facture au niveau du service de saisie.

Comportements conservés tels quels (signalés à David dans `docs/suivi-prod/a-faire/facturation.md`) : « éditer en
définitif » et « lancer la facturation automatique » lisent l'option Total, pas l'option Édition ; la recherche globale
montre les numéros de facture à un profil à qui le module est interdit ; une facture introuvable est tenue pour
accessible ; un profil limité peut comptabiliser toutes les factures mais l'édition des pièces inter-sociétés d'un autre
représentant échoue après l'écriture ; les boutons de la fiche d'une facture ne sont pas grisés d'après les droits.

### Logistique : conversion et limites des preuves (09/12/2026)

Deux lecteurs supprimés : les options PRT000P1 d'`OPR100` (`OprDb2.OptionsProgrammeAsync`, `ReglesOpr.Droits`) et le
représentant limité (`ConsultationBlDb2.RepresentantImposeAsync`, appelé par les BL, les livraisons, la préparation, les
OPR et les pré-BL). Ils servaient dix services. Tout s'exprime par les formes existantes. La façade est
`Services/DroitsLogistique.cs` : `DroitsOprAsync` (les cinq droits des OPR en une lecture du programme, rien sans l'accès)
et `RepresentantBlAsync`, `RepresentantLivraisonsAsync`, `RepresentantOprAsync` (portée du droit d'accès). Les lectures de
`Donnees/` reçoivent le représentant imposé au lieu du profil. Chaque refus garde son message.

Écarts voulus : un refus de droit est une `AccesRefuseException` (API `/api/logistique/…` : 403 au lieu de 404) ; le
module des pré-BL, qui n'avait aucun programme, déclare `prebl.acceder`, toujours permis dans l'ancien système (il sort de
`ModulesSansProgramme`, désormais vide) ; le profil est coupé de ses espaces pour lire PRT000P1 (sans effet) ; en mode
démo sans base, les droits des OPR répondent « permis » au lieu de tenter une connexion. Le représentant se lit par
`PorteeAncienneDb2`, dont la requête est celle de l'ancienne lecture de la Logistique : aucun écart.

Ce que NP11F prouve (`EquivalenceLogistiqueTests`, lecture seule) : 45 profils x 8 droits = 360 comparaisons, aucun écart,
aucun profil exposé à la règle de groupe ; lignes PRT000P1 : `PCCONSBL` 3, `EXP010` 3, `PCLIVREFF` 3, `OPR100` 1
personnelle et 1 de groupe ; 2 profils refusés sur chaque accès ; portée : 192 comparaisons par droit d'accès, sans écart.

Ce que NP11F ne prouve **pas** : les refus des droits `opr.creer`, `opr.modifier`, `opr.supprimer`, `opr.editer` n'y
viennent que du Total (aucune ligne `OPR100` n'interdit une option seule) : les rangs 2, 3, 4 et 7 sont prouvés sans base
(`OprTests.Droits_OPR100`, table de traduction de `DroitsLogistiqueCatalogueTests`). Aucun profil limité à ligne B000F
unique : la limite au représentant est prouvée sans base, et aucun test n'envoie un représentant jusqu'aux filtres SQL des
BL, des livraisons et de la préparation (comme avant). Les refus des services des OPR et des pré-BL (type, message, accès
contrôlé avant l'action) sont dans `DroitsLogistiqueRefusTests`, sans base. Sans test : le 403 des API, un refus affiché
dans un écran, les livraisons à effectuer et la fiche de préparation dans un parcours.
Parcours : `LogistiqueTests` (les trois listes s'ouvrent et cherchent avec les droits de l'utilisateur).

Comportements conservés tels quels : consulter, saisir, éditer et envoyer un BL ne demandent aucun droit fin (seulement
l'accès au module) ; les livraisons à effectuer non plus ; les pré-BL s'ouvrent à tous mais leurs actions suivent les
droits des OPR ; l'API `/api/logistique/preparation` est rattachée au module des BL (sa porte est `bl.acceder`, alors que
l'écran qui l'appelle est celui des livraisons) ; la recherche par numéro montre les numéros de BL à un profil à qui le
module est refusé.

### Production : conversion et limites des preuves (09/12/2026)

Un seul lecteur de PRT000P1 (`SaisieEnteteDossierDb2.PermisAsync`, supprimé) servait vingt et un services, qui reçoivent
maintenant `IDroits`. Il refusait quand l'option **ou** le Total valait `**` : forme `OptionEtTotal`. Les dossiers lisent
`DOS500C`, le programme des commandes, mais **avec** le Total : ce sont d'autres droits que `commandes.*` (forme `Option`).
Chaque refus garde son message. Le représentant imposé n'a pas bougé : il se lit toujours par
`ITiers.RepresentantImposeAsync` (droit `tiers.consulter` du Noyau).

Écarts voulus : un refus de droit est une `AccesRefuseException` (l'API des PDF de la production avait déjà son 403) ;
le profil est coupé de ses espaces pour lire PRT000P1 (sans effet) ; mode démo sans base : droits permis ; le message
« module refusé » du menu et de l'API ne cite plus « (DOSMEN, PRT000P1) », comme pour les autres modules convertis.

Ce que NP11F prouve (`EquivalenceProductionTests`, lecture seule) : 45 profils x 7 droits = 315 comparaisons, aucun écart,
aucun profil exposé à la règle de groupe ; `DOSMEN` : 1 ligne de groupe (1 profil refusé) ; `STO100` : 1 ligne
personnelle (1 profil refusé par le Total).

Ce que NP11F ne prouve **pas** : **`DOS500C` n'a aucune ligne** sur la base : créer, modifier et éditer un dossier ne sont
prouvés que sans base (`DroitsProductionCatalogueTests` : table de traduction écrite à la main, option et Total, refus des
réservations, de l'en-tête et de la création). Aucune ligne `STO100` n'interdit une option seule. L'équivalence sur la base
prouve la lecture de PRT000P1 pour la traduction du catalogue ; le choix du programme et du rang n'est prouvé que par la
table écrite à la main. Sans test : le refus des dix-huit autres services (même forme de contrôle), un refus affiché dans
un écran, les indicateurs « peut créer / modifier / supprimer » des réservations.

À la bascule : une reprise déjà écrite dans les tables `DRT*` ne connaît pas les droits ajoutés depuis (`dossiers.*`,
`reservations.*`, ceux de la Logistique) : la rejouer après chaque conversion, tant qu'elle est rejouable ; ensuite, la
forcer (ce qui a été changé dans NetPrint sur les utilisateurs et services repris est perdu) ou cocher ces droits dans les services.

`DroitsSimules` et `DroitsRefuses` ont leur partie commune dans un fichier lié depuis le 09/12/2026
(`DroitsSimulesCommuns.cs`, étape 5 ci-dessous) : Ventes, Facturation, Logistique et Production n'en gardent que quelques lignes.

### Administration : qui peut quoi (règles revues le 09/12/2026)

- **Services** (créer, régler, supprimer) : communs à toutes les sociétés, donc réservés à qui administre **toutes les sociétés
  du serveur**.
- **Profil `NP11`, super-administrateur** (décisions de David du 09/12/2026) : livré avec NetPrint, c'est le premier
  utilisateur d'une nouvelle installation. **Par règle du code** (`SourceDroitsNouvelle`), en position `Nouveau` il a accès à
  toutes les sociétés et y a `administration.utilisateurs` et `administration.connexions`, même sur une base vide, même
  désactivé, même si une exception les lui retire : il ne peut pas être verrouillé dehors. Ses droits métier et MCP
  viennent du modèle, comme pour tout le monde. La reprise l'écrit aussi dans le modèle (présent sur toutes les sociétés,
  constat « Administrateur livré ») pour que les écrans le montrent. Sur NP11F, déjà reprise et administrée, les 18
  exceptions ont été écrites en SQL le 09/12/2026, tracées dans `DRTHIS`.
- **Ce statut ne se donne pas** : le code `NP11` est réservé à l'utilisateur repris de ce profil (personne d'autre ne peut
  le prendre sur une société), et un compte Microsoft ne se rattache au profil `NP11` que par `NP11` lui-même. Reste le mot
  de passe : `NP11` est un profil IBM i partagé, et son mot de passe vaut droit d'administration complet. **Condition de mise
  en service** (David, 09/12/2026) : le changer, il est trop simple aujourd'hui, même chez les clients (suivi commun).
- **Nouvelle installation** (aucune reprise) : en position `Nouveau`, l'administration s'écrit sans reprise préalable ;
  `NP11` se connecte, crée les services et les utilisateurs. En position `Ancien`, rien ne s'écrit avant la reprise.
- **Identité d'un utilisateur** (nom, initiales, mails, désactivation) : commune à toutes les sociétés ; elle se modifie par
  qui administre **toutes les sociétés de cet utilisateur** (`IdentiteOuverte`, jugé dans la transaction), et non plus
  toutes celles du serveur. Sinon la fiche la montre en lecture et dit pourquoi.
- **Créer un utilisateur** : ouvert à tout administrateur. Qui n'administre pas tout le serveur le place aussitôt sur l'une
  de ses sociétés, avec son code (même transaction) : un utilisateur sans société lui serait introuvable.
- **Société d'un utilisateur** (ajout, réglage, retrait) : sur les sociétés que l'on administre.
- Mise en page des formulaires : classes `champs-grille` et `champ-pile` (libellé au-dessus du champ, grille régulière) ;
  les listes des écrans d'administration portent `zone-defilement` pour montrer leur barre de défilement.

### Serveur MCP : droits et table publiée (09/12/2026)

Les droits du serveur MCP (PHP, dépôt `mcp-netprint`) sont déclarés par le Noyau (`DroitsMcp`, groupe « MCP ») : une
lecture par famille d'outils (`mcp.chiffre-affaires.lire`, `mcp.devis.lire`, `mcp.commandes.lire`, `mcp.entites.lire`,
`mcp.production.lire`, `mcp.achats.lire`, `mcp.clients.lire`) et une écriture pour les familles qui écrivent
(`mcp.devis.ecrire`, `mcp.commandes.ecrire`). Forme `SeulementNouveau` : il n'y aura jamais de lignes `MCP*` dans PRT000P1
(décision de David du 08/12/2026), donc refus pour tous en position `Ancien`, et la reprise ne les donne à personne. Le
découpage lecture / écriture par famille et les droits par société sont confirmés par David (09/12/2026). Ils se
règlent dans l'écran des services (et en exception personnelle) comme les autres.

Le serveur MCP ne calcule aucun droit : il lit la table **`DRTRES`** (utilisateur `UID`, société `RSOC`, code `DCODE`),
une ligne par droit `mcp.*` qu'un utilisateur actif a sur une société ; pas de ligne = refusé. Le web la recalcule dans la
transaction de chaque écriture d'administration et de la reprise (`ModeleNouveauDb2.PublierDroitsResultantsAsync`, par
`SourceDroitsNouvelle.Resultants` : la règle n'est écrite qu'une fois), en n'écrivant que les lignes qui changent. Script :
`db/db2/20261209-1800_DRTRES_droits_resultants.sql` (table journalisée, appliquée sur NP11F le 09/12/2026) ; **sans cette
table, toute écriture d'administration échoue** : l'appliquer avant de livrer. La table ne porte que les droits MCP
(`DroitsMcp.Publies` = tous les droits de `DroitsMcp.Tous`).

**Rien n'est publié tant que `Droits:Modele` vaut `Ancien`** : la table est tenue vide (vidée à chaque démarrage et à chaque écriture), pour qu'un droit MCP réglé à l'écran
ne prenne pas effet avant la bascule (comme tous les réglages du nouveau modèle). En position `Nouveau`, une première
publication est faite au démarrage (`ValidationReglagesDroits`) : sans écriture d'administration, la table resterait vide.

Preuves : `Les_droits_MCP_publies_suivent_chaque_changement` (écriture sur NP11F, données d'essai : membre, direction,
table vidée par une écriture en position `Ancien`, exception en moins, suppression du service), tests sans base du calcul, de la reprise et de l'ancienne source ; parcours des
services (les neuf droits sont dans la grille). L'écran « Connexions Microsoft » affiche encore les sept familles d'après
PRT000P1 (« Refusé ») : à remplacer par ces droits (reste à faire, voir § 3, « Position `Nouveau` »).

### Connexion et sociétés (09/12/2026)

Le droit d'un profil sur une société (connexion, changement de société, sociétés proposées à un compte Microsoft, périmètre
d'un administrateur) se demande toujours à `IDroitsSocietes`, qui interroge maintenant la source des droits :
`ISourceDroits.SocieteAutoriseeAsync(profil, société)`. Le profil et la société sont des paramètres, parce que la question
se pose avant toute session sur cette société.

- **Position `Ancien`** : `SocietesAnciennesDb2`, le SQL de l'ancienne lecture déplacé sans changement. Ligne `STEssss` du
  profil **avec `AGROUP` à blanc**, sinon celle de son groupe ; interdite si le Total vaut `**` ; sans ligne, autorisée.
  Ce n'est pas la règle standard des programmes : une ligne à profil et groupe renseignés est ignorée, comme avant et comme
  dans la reprise (`AncienSysteme.LigneSociete`).
- **Position `Nouveau`** : l'utilisateur est actif et présent sur la société (`SourceDroitsNouvelle.Presence`).
- **Reprise** : son rapport compare toujours avec l'ancien système, quelle que soit la position de l'interrupteur
  (`RepriseDroitsService` lit les sociétés par `SourceDroitsAncienne`).

Preuve sur NP11F (`EquivalenceSocietesTests`, lecture seule, règle de référence récrite dans le test) : 11 sociétés (les 9
qui ont une ligne `STE`, et 2 sans) × 45 profils = 495 comparaisons, 6 refus, aucun écart. Limite : NP11F n'a que des
lignes `STE` de profil (12) ; la branche « ligne du groupe » et le cas « ligne à profil et groupe ignorée » de ce SQL ne
sont prouvés nulle part : ils sont seulement repris tels quels (le test sans base de la reprise porte sur
`AncienSysteme.LigneSociete`, pas sur ce SQL).

Écarts voulus, de texte seulement : les messages « accès au module refusé » (écrans et API) et « administration des
connexions Microsoft » ne citent plus le programme ni PRT000P1 (« Vous n'avez pas accès au module « … ». », pour tous les
modules) ; les journaux « société refusée » non plus.

## 6. Convertir un module, pas à pas

Une demande de fusion par module, par son développeur. Le comportement des droits ne change pas.

1. **Déclarer le catalogue du module** : une classe dans son projet `.Contrats`, comme `DroitsCommandesCatalogue` : un
   code par contrôle d'aujourd'hui (même granularité), le libellé, le groupe, la traduction qui reproduit **exactement** la
   lecture actuelle (programme et option PRT000P1, ou `AucunTotal` pour l'accès), `SensiblePortee` si le module limite au
   représentant. Un droit d'accès par module (jamais de forme `Atelier` : refusé au démarrage).

   Une lecture « option et Total » (refusée si le Total ou l'option vaut `**`) s'écrit `OptionEtTotal`, comme les devis,
   les produits et les articles. **Une lecture d'aujourd'hui qui ne s'exprime par aucune des six formes** : **ne pas la
   forcer** dans une forme approchée. Le signaler (demande de fusion, suivi du module) :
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
     internes au Noyau, ouvert aux projets de tests du Noyau, de Ventes, de la Facturation, de la Logistique et de la Production. Ajouter le
     projet de tests du module dans `src/NetPrint.Noyau/NetPrint.Noyau.csproj` :

     ```xml
     <InternalsVisibleTo Include="NetPrint.Modules.Facturation.Tests" />
     ```

   - **`EquivalenceAncienne`** (référence indépendante) : la lier dans le projet de tests du module (elle vit dans
     `NetPrint.Noyau.Tests`, les projets de tests ne se référencent pas) :

     ```xml
     <Compile Include="..\NetPrint.Noyau.Tests\Droits\EquivalenceAncienne.cs" Link="Droits\EquivalenceAncienne.cs" />
     ```

   - **`DroitsSimules` et `DroitsRefuses`** : le vrai `ServiceDroits` sur des options PRT000P1 et une portée simulées, et
     un `IDroits` qui refuse des codes choisis, pour les tests des services et des écrans. La partie commune est dans
     `tests/NetPrint.Noyau.Tests/Droits/DroitsSimulesCommuns.cs`, liée par fichier comme `EquivalenceAncienne`. Pour un
     nouveau module : lier ce fichier dans le projet de tests, puis écrire les deux classes dérivées en recopiant celles
     d'un module voisin (`tests/NetPrint.Modules.Production.Tests/DroitsSimules.cs`, une vingtaine de lignes : catalogue
     construit par `AddModule…`, utilisateur factice par défaut, `BaseDeTest` du projet).
   - **La table de traduction écrite à la main** : chaque module en a une (`La_traduction_des_droits_est_celle_d_aujourd_hui`
     dans `EquivalenceVentesTests` et `EquivalenceNoyauTests`), qui décrit droit par droit la forme, le programme, le rang et
     la portée, et la compare au catalogue **dans les deux sens** (`EcartsDeTraduction`) : elle est exigée pour chaque module.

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

## 7. Le nouveau modèle et la reprise (étape 3, en cours)

Posés le 08/12/2026 ; ils décident depuis l'ouverture de la position `Nouveau` (09/12/2026, § 3), là où `Droits:Modele` vaut `Nouveau`.

- **Modèle** (`Noyau/Droits/Nouveau`, tables `DRT*`, script `db/db2/20261208-1700_DRT_modele_de_droits.sql`) : un
  utilisateur commun au serveur (`DRTUTI`) ; sur chaque société où il travaille, une **présence** (`DRTPRE` : son code,
  celui écrit dans les tables métier, son représentant, sa portée réglée) ; des **services** communs au serveur (`DRTSRV`)
  qui donnent des droits par niveau (`DRTSRD` : 1 membre, 2 chef de service, 3 direction, cumulatifs) ; des
  **affectations** par société (`DRTAFF`) ; des **exceptions personnelles** en plus ou en moins (`DRTEXC`) ; un
  historique (`DRTHIS`). `ModeleNouveau.Erreurs()` : un modèle incohérent (doublon, référence perdue) n'est jamais lu.
- **Lecture** (`SourceDroitsNouvelle`) : refus par défaut ; sans présence sur la société, ou désactivé, rien n'est permis ;
  une exception décide seule, sinon un service doit donner le droit au niveau de l'utilisateur ; portée réglée sur la
  présence, sinon celle du niveau (chef, direction ou service qui ne limite pas ses membres : tout ; sinon ses dossiers).
- **Reprise** (`Noyau/Droits/Reprise`, `IRepriseDroits`) : `SimulerAsync` n'écrit rien ; `ExecuterAsync` écrit les
  tables, **rejouable** (chacun est retrouvé par son origine « AI00F:… » et garde son identifiant) et **refusée dès
  qu'un changement d'administration figure dans l'historique**. Un utilisateur par profil AI00F ; un service par groupe
  AI00F, plus « Sans groupe » ; les exceptions sont la différence entre la réponse du profil et celle de son service ;
  sociétés d'après `STEssss` ; portée d'après B000F, réglée seulement là où elle diffère de celle du service.
- **Rapport** (`RapportReprise`) : ce qui est construit, les constats, et les écarts entre la réponse d'aujourd'hui (vrais
  lecteurs) et celle du modèle **relu dans la base**. Constats à lire avant une bascule : interdictions non reprises
  (modules à convertir, programmes que le web ne lit pas), liens B000F non repris, représentant à trancher, et deux
  propositions que la reprise ne décide jamais seule : **fusion** des profils d'une même personne (même nom, un profil par
  société) et **regroupement** des membres d'un service aux exceptions identiques (un groupe fourre-tout ne fait pas un
  service).
- **Sur NP11F** (08/12) : 45 utilisateurs, 400 présences, 7 services, 455 exceptions ; 14 000 comparaisons de droits
  (1 306 refus), 405 d'accès aux sociétés, 400 de portée : **aucun écart**. Limites : la comparaison ne porte que sur les
  droits du catalogue ; aucun profil AI00F n'est limité à son représentant sur cette base (portée limitée prouvée sans
  base) ; tablettes et connexions Microsoft viennent à l'étape 4.
- **Écran Administration › Utilisateurs et droits** (`/administration/utilisateurs`, menu utilisateur ; 08/12, consultation,
  puis réglage d'une société, voir plus bas) : liste des utilisateurs du modèle et fiche d'un utilisateur, une société à la fois (code, représentant, portée,
  services et niveau, exceptions) avec ses **droits résultants** : pour chaque droit du catalogue, la réponse du nouveau
  modèle et d'où elle vient (`SourceDroitsNouvelle.Expliquer`, `AdministrationDroitsService`). Accès : droit
  `administration.utilisateurs` (en position `Ancien` : la ligne `PRTENTRA` du profil, comme les connexions Microsoft).
  Maquettes des écrans suivants (modification, services, reprise, connexions) validées par David le 08/12.
- **Sociétés administrées** (David, 08/12) : le droit d'administration est donné par société, et un administrateur ne
  voit, chez un utilisateur, **que les sociétés qu'il administre** : la sienne, plus celles où il a accès (`STEssss`) et où
  la source lui donne `administration.utilisateurs` (`AdministrationDroitsService.PerimetreAsync`, relu à chaque appel).
  Liste, recherche par code, compteurs et fiche sont filtrés par le service ; un utilisateur présent sur aucune de ces
  sociétés n'est pas listé et sa fiche est introuvable. Qui administre toutes les sociétés du serveur voit tout, y compris
  les utilisateurs sans aucune société et les présences sur une société qui n'existe plus ; si la liste des sociétés est vide,
  le périmètre reste la société de la session. L'écran annonce le périmètre sous la recherche (calculé une fois par recherche). Limite connue : en position
  `Nouveau`, la question est posée avec le code de la session, donc refusée là où la personne porte un autre code ; à
  reprendre avec la lecture par utilisateur.
- **Écran Administration › Services et droits** (`/administration/services`, menu utilisateur ; 08/12, **lecture seule**) :
  liste des services (communs au serveur, donc montrés à tout administrateur) et fiche d'un service : la grille **droits ×
  niveaux** en ronds de deux couleurs (plein = donné à partir de ce niveau, clair = hérité du niveau en dessous ; le texte
  caché du rond sert à l'export Excel), tout le catalogue ou seulement les droits donnés, les codes du service qui ne
  sont plus au catalogue, et ses **membres** sur les sociétés administrées (une ligne par personne et par niveau, avec ses
  sociétés, ses codes et le nombre de ses exceptions). `AdministrationDroitsService.RechercherServicesAsync`,
  `LireServiceAsync`.
- **Réglage d'un utilisateur sur une société** (08/12, premières écritures de l'administration) : portée, services et
  niveaux, exceptions personnelles. L'écran tient un **brouillon** (● et fond jaune sur ce qui est modifié), montre
  l'**aperçu** des droits résultants avant d'enregistrer (`ApercuAsync`, rien n'est écrit), et demande confirmation dans
  l'écran avant de quitter une société ou une fiche non enregistrée. Il envoie l'état voulu d'un bloc
  (`ReglageSociete`) ; `AdministrationDroitsService.EnregistrerAsync` en déduit les changements (`Appliquer`, fonction
  pure), les contrôle et `ModeleNouveauDb2.EcrireChangementsAsync` les écrit et les trace dans `DRTHIS` (action `M`, une
  ligne par changement : sujet, avant, après, administrateur, utilisateur, société, service) **dans la même
  transaction**, le modèle étant relu dans cette transaction. Règles : société dans le périmètre de l'administrateur
  (`AccesRefuseException` sinon) ; personne ne se retire son propre droit d'administration ; le dernier administrateur
  actif d'une société le reste (contrôlés dès l'aperçu) ; le modèle obtenu doit rester cohérent ; l'écran envoie aussi le
  réglage qu'il a lu, et s'il a changé depuis (autre administrateur) rien n'est écrit (« rouvrez la fiche ») ; la
  transaction verrouille d'abord les services (mise à jour à vide de `DRTSRV`, verrous rendus à la validation), ce qui
  met tous les changements d'administration l'un derrière l'autre. **Le premier enregistrement ferme la reprise** (elle écraserait les réglages) : l'écran le dit
  et le fait confirmer (`RepriseRejouableAsync`). En position `Ancien`, ces réglages préparent la bascule et ne
  s'appliquent pas.
- **Utilisateur : société, code, représentant, identité, activation, création** (08/12). Sur les sociétés qu'il
  administre, un administrateur **ajoute** l'utilisateur à une société (code obligatoire, 10 caractères sans espace, unique
  sur la société ; représentant de 1 à 999 ou aucun ; il n'y a encore aucun droit), règle son **code** et son
  **représentant** (dans le brouillon de la société) et le **retire** de la société (présence, services et exceptions de
  cette société ; confirmation dans l'écran). **Identité** (nom, initiales, fabricant, mails), **désactivation /
  réactivation** et **création** sont communes au serveur : réservées à qui administre toutes les sociétés
  (`FicheUtilisateur.IdentiteModifiable`, `MessageServeurUtilisateur`). Un utilisateur créé n'a aucune société : seul
  l'administrateur du serveur le voit, jusqu'à ce qu'il lui en ajoute une. On ne se désactive pas soi-même ; la
  désactivation, le retrait d'une société et le changement de code passent le même contrôle du droit d'administration,
  jugé par présence (le droit suit la personne quand un autre change son code) ; mais on ne change pas son propre code
  sur la société où l'on est connecté, et on ne s'en retire pas (la session tient à ce couple société + code). Un code
  ne prend que des lettres sans accent, des chiffres et `_ # $ @ . -`. Historique : une ligne par champ d'identité modifié, par
  société ajoutée ou retirée. Non vérifié : que le représentant existe dans B000F.
- **Copier les droits d'un utilisateur sur un autre** (§ 5.4, `CopierDroitsAsync`, `CopierDroits`) : sur chaque société
  de la source que l'administrateur administre, la cible reçoit ses services et niveaux, sa portée et ses exceptions, **à
  la place** des siens ; là où elle n'est pas encore, elle est ajoutée avec le code saisi, sans représentant. Son code et
  son représentant existants ne bougent pas, ni ses autres sociétés. Une seule transaction, une ligne d'historique par
  changement avec sa société (`ChangementDroits.SurSociete`), dont le sujet commence par « Copie de … ». C'est une copie,
  pas un lien. La source se choisit parmi les utilisateurs actifs que l'administrateur voit (`FicheUtilisateur.SourcesCopie`).
- **Modifier et créer un service** (08/12) : nom, « membres limités à leurs dossiers », et droits par niveau en cliquant
  les ronds de la grille (un clic donne le droit à partir de ce niveau, le rond plein le retire) ; création d'un service
  vide depuis la recherche. Réservé à qui **administre toutes les sociétés du serveur** (un service leur est commun,
  § 5.8) : `FicheService.Modifiable`, `AccesRefuseException` sinon ; les autres administrateurs lisent, l'écran dit
  pourquoi. Mêmes mécanismes que le réglage d'un utilisateur : brouillon, état lu renvoyé (`ExigerServiceInchange`),
  `AppliquerService` (pure), historique `DRTHIS` avec `HSID`, confirmation du premier enregistrement. Le droit
  d'administration est protégé sur **toutes** les sociétés (`ControlerAdministrationPartout`) : on ne se le retire pas
  en modifiant son service, et aucune société ne perd son dernier administrateur. Les droits d'un service qui ne sont
  plus au catalogue ne se règlent pas et ne sont pas touchés. **Rien ne s'écrit avant la première reprise** (utilisateurs
  comme services : `ModeleNouveauDb2.MessageSansReprise`), et la reprise prend le même verrou que ces écritures. Pas encore faits :
  modèles types, « comparer au modèle type ».
- **Dupliquer et supprimer un service** (09/12), même réserve (administrer toutes les sociétés). **Dupliquer**
  (`DupliquerServiceAsync`, `Dupliquer`) crée un service qui donne les mêmes droits du catalogue aux mêmes niveaux, avec
  la même option « membres limités », **sans aucun membre** ; une ligne d'historique « Service créé » dit de qui il est la
  copie et ce qu'il donne ; refus si le service copié a changé depuis l'affichage. **Supprimer** (`SupprimerServiceAsync`, `SansService`) retire le service, ses droits et ses
  affectations ; l'écran alerte avec le nombre de membres et **propose de les réaffecter à un autre service** (David,
  09/12/2026 ; `reaffecterA`, `Deplacer`) : ils y passent au même niveau, sur les mêmes sociétés, et celui qui y était
  déjà garde le plus haut de ses deux niveaux. Sans service choisi, ils perdent ce que le service leur donnait. Refus si le service ou ses affectations (personnes, sociétés, niveaux : `ExigerMembresInchanges`,
  pas seulement leur nombre) ont changé depuis l'affichage, et si la
  suppression retirait son droit d'administration à celui qui la fait ou au dernier administrateur d'une société
  (`ControlerAdministrationPartout`). Le garde-fou d'administration est jugé après réaffectation. Historique : une ligne par affectation retirée ou réaffectée, sur l'utilisateur et sa société
  (chaque administrateur la retrouve dans son journal), puis « Service supprimé » avec le nom et les droits qu'il
  donnait (le journal affiche ensuite « service n° … (retiré) »). `DRTAFF` référence `DRTSRV` en `ON DELETE RESTRICT` :
  les affectations sont supprimées d'abord, dans la même transaction ; `DRTSRD` suit par `CASCADE`.
- Dans les quatre écrans d'administration, les messages et les confirmations sont regroupés dans un bandeau collé en
  haut de la zone qui défile (`.bandeau-admin`) : rendus au-dessus de la recherche, ils resteraient hors de vue une
  fois la fiche ouverte.
- **Écran Administration › Journal des droits** (`/administration/journal`, menu utilisateur ; 08/12, lecture seule) :
  l'historique `DRTHIS` sur une période (30 derniers jours proposés), avec un texte cherché dans toutes les colonnes : date,
  par qui, nature (reprise ou modification), utilisateur, société, service, sujet, avant, après ; les identifiants sont
  remplacés par les noms. Garde-fou : les 10 000 changements les plus récents de la période sont examinés (périmètre et
  texte compris), et l'écran le dit s'il y en avait davantage. La visibilité se juge au présent. Un administrateur d'une partie des
  sociétés voit les changements faits sur ses sociétés, ceux des services et la reprise (communs au serveur), et
  l'identité des seuls utilisateurs qu'il voit (`AdministrationDroitsService.JournalAsync`, `Journal`).
- **Écran Administration › Reprise des droits** (`/administration/reprise`, menu utilisateur ; 08/12) : l'**état** de la
  reprise sur la base (jamais faite, rejouable, fermée depuis telle date ; dernier passage, compteurs), sa **simulation**
  (rien n'est écrit) et son **rejeu** (confirmation dans l'écran), avec la comparaison aux réponses d'aujourd'hui, la
  grille des **écarts** et celle des **constats**, filtrable par nature. `AdministrationRepriseService` contrôle les
  droits (`IRepriseDroits` n'en contrôle aucun) : l'état pour tout administrateur ; simuler et rejouer seulement pour qui
  administre **toutes** les sociétés du serveur (la reprise porte sur tous les profils et son rapport les cite). Les
  fusions de profils et les regroupements proposés par les constats ne se décident pas encore dans l'écran.
- **Reprise forcée** (décision de David du 10/12/2026 ; `AdministrationRepriseService.ForcerAsync`, bouton « Forcer la
  reprise… », proposé quand le rejeu simple est fermé : droits déjà administrés dans NetPrint, ou position `Nouveau`).
  Elle passe outre les deux refus et réécrit ce qui vient de l'ancien système (utilisateurs et services d'origine
  `AI00F:`) d'après ses droits d'aujourd'hui. **Perdu** pour eux : sociétés ajoutées, codes changés, services affectés,
  exceptions, portées, représentants, noms, initiales et mails corrigés, droits et réglages de leurs services (dont les
  droits `mcp.*`, que l'ancien système ne connaît pas) ; un utilisateur ou un service disparu de l'ancien système est
  supprimé. **Gardé** : les utilisateurs et services créés dans NetPrint (leurs droits suivent ceux des services repris où
  ils sont affectés ; affectés à un service disparu, ils en sont retirés sans ligne au journal), l'état actif ou inactif,
  le journal. Les comptes Microsoft restent liés par code (`PRTENTU`) : après un code changé dans NetPrint, la liaison ne
  mène plus à personne et se refait. En position `Nouveau`, les droits d'administration donnés dans NetPrint à des
  utilisateurs repris tombent aussi ; `NP11` garde les siens par règle. L'écran avertit, avec le nombre de
  changements enregistrés depuis la dernière reprise (`ChangementsDepuisRepriseAsync`), et fait confirmer par un bouton
  rouge. **Refusée** si l'ancien système donne, sur une société, un code qu'un utilisateur créé dans NetPrint porte déjà
  (`CodesDejaPris` : le message les nomme). Elle laisse dans le journal une ligne « Reprise forcée de l'ancien système » ;
  la base reste « à forcer » ensuite (les changements d'administration restent au journal). Le parcours ouvre
  l'avertissement et annule : l'écriture forcée elle-même n'est couverte par aucun test automatique.
- Tests : `NouveauModeleTests` (sans base) ; `ReglageAdministrationEcritureTests` (écriture réelle d'un réglage et d'un service, défaite à
  la fin, lignes d'historique de l'essai retirées pour garder la reprise rejouable ; `NETPRINT_TESTS_ECRITURE=1`) ; `SimulationRepriseTests` (sur la base ; l'écriture se lance avec
  `NETPRINT_TESTS_ECRITURE=1` et ne touche que les tables `DRT*`).

## 8. Ce qui reste

- **Modules à convertir** (`LecteursRestants` est vide depuis le 09/12/2026 : plus aucun fichier hors de l'ancien système
  ne cite PRT000P1 ni ILIMIT. La règle ne voit que ces mots : deux lectures indirectes, par `IDroitsProgrammes`, restent,
  `ModulesAutorises` pour les Sorties de fabrication ci-dessous, et `AdministrationEntraService` pour les familles MCP des
  « droits résultants », qui sont des lignes PRT000P1 par nature) :
  - **Atelier** : droits `AUTO_*` de USERS_TAB (forme `Atelier`, pas encore lue), avec Julien ;
  - **Sorties de fabrication** : dernier module à déclarer un `Programme` (`DOS600`) au lieu d'un `DroitAcces`, avec Julien ;
    c'est pour lui seul que `ModulesAutorises` lit encore `IDroitsProgrammes`.
- **Position `Nouveau`** : ouverte le 09/12/2026 (§ 3). Restent, pour qu'elle couvre tout : tablettes, moyens de connexion
  rattachés à l'utilisateur, revérification des sessions IBM i et tablette, familles MCP de l'écran « Connexions
  Microsoft » (liste au § 3). Modèles types de services : au backlog.
- **Bascule par client** : reprise des anciens droits, rapport d'écarts, puis `Droits:Modele` = `Nouveau`.
- **Nettoyage final** de la position `Ancien` (traduction, anciens services), inscrit dans
  `docs/suivi-prod/a-faire/commun.md`.

## 9. Pièces

| Pièce | Rôle |
| --- | --- |
| `Socle/Droits/Droit.cs`, `TraductionAncienne.cs`, `Portee.cs` | Un droit, ses six traductions, la portée |
| `Socle/Communs.cs` | `AccesRefuseException` (hérite de `RegleMetierException`) |
| `Noyau/Droits/IDroits.cs` | `IDroits`, `ISourceDroits`, implémentation du service |
| `Noyau/Droits/CatalogueDroits.cs`, `DroitsNoyau.cs` | Réunion des droits des modules, contrôles de démarrage |
| `Noyau/Droits/ReglagesDroits.cs` | Lecture de `Droits:Modele`, refus de démarrer |
| `Noyau/Droits/SourceDroitsAncienne.cs`, `PorteeAncienneDb2.cs` | Position `Ancien` : PRT000P1 (par `IDroitsProgrammes`) et B000F |
| `Ventes.Contrats/DroitsCommandesCatalogue.cs` | Droits des Commandes et de l'EDI, modèle à suivre |
| `Ventes.Contrats/DroitsDevisCatalogue.cs`, `DroitsVentesCatalogue.cs` | Droits des devis, documents, produits, disponibilité, proformas, clients, articles (accès) |
| `Ventes/Services/DroitsDevis.cs` | Façade des droits des devis sur `IDroits` (gardée pour ses appelants, dont les Offres) |
| `Noyau/Droits/RepresentantImpose.cs` | Portée → représentant imposé, règle commune |
| `Ventes/Services/LectureDroitsCommandes.cs` | Représentant imposé et droits des boutons |
| `Web/Composants/ModulesAutorises.cs`, `Web/Compte/AdressesProtegeesWeb.cs` | Masquage des modules, 403 des API |
| `tests/NetPrint.Noyau.Tests/Droits/EquivalenceAncienne.cs` | Référence indépendante, partagée par fichier lié |
| `tests/NetPrint.Architecture.Tests/ReglesDroits.cs` | Interdit toute nouvelle lecture de PRT000P1 / ILIMIT (`LecteursRestants`) |
