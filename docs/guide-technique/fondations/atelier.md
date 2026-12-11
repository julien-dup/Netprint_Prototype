# Tablette d'atelier : un module en WebAssembly

*Lot SF0 du module Sorties de fabrication (03/12/2026). Décisions de Julien : voir
[l'analyse du module](../../analyse-sorties-fabrication.md), § 10.*

> **07/12/2026 : la tablette devient le module Atelier** (reprise de l'application WinDev Mobile ProduitsFinisPPG,
> [analyse](../../atelier/analyse-produits-finis-ppg.md), [lot T0](../../atelier/analyse-T0.md)). Le socle décrit ici est repris
> tel quel, avec ces changements :
> - projets `NetPrint.Modules.Atelier` (serveur, API `/api/atelier`), `.Partage` (adresses `AdressesAtelier`, contrat
>   `IAtelier`), `.Client` (WebAssembly : `RoutesAtelier`, `LayoutAtelier`, menu « Produits finis ») ; le client des sorties de
>   fabrication et leur API sont supprimés (l'écran du PC ne change pas) ;
> - connexion par les **comptes des terminaux `USERS_TAB`** (login, mot de passe MD5, droits `AUTO_*`) au lieu du profil
>   IBM i et de PRT000P1 ; le module n'a pas de `DescriptionModule` ; les droits sont contrôlés par le service à chaque appel ;
> - l'API refuse une session du bureau (403) : elle n'est ouverte qu'aux sessions d'atelier ;
> - paramètres de la tablette par société : `SAASPARDEF` / `SAASPARVAL`, domaine `ATELIER`.
>
> **07/12/2026 : lots T0 à T6 livrés** (15 fonctions du menu, voir l'[analyse](../../atelier/analyse-produits-finis-ppg.md) § 7). Mise en page portrait ;
> la page de la tablette tient dans la hauteur de l'écran (`.page-atelier` en 100dvh) et seul le corps défile (`.corps-atelier`,
> ascenseur vertical), la barre du haut reste fixe.
>
> **08/12/2026 : un socle pour six versions de tablette SSCC** (lot S0,
> [conception](../../atelier/conception-tablettes-sscc.md), [plan](../../atelier/plan-S0-socle-versions.md)) : voir
> [Socle, familles et versions](#socle-familles-et-versions) plus bas. Le module Atelier devient le socle commun ; la tablette
> « Produits finis » devient la version `PPG` de la famille Produits finis.
>
> Le reste de cette page décrit l'état du 03/12 (noms des sorties de fabrication) ; le principe est inchangé.

## Le besoin

Les opérateurs déclarent les sorties de fabrication sur une **tablette**, au pied de la machine. Le client reçoit un
**lien direct** vers le module ; la tablette n'a accès **à rien d'autre** dans NetPrint. Sur un PC, le même module tourne
comme le reste de l'application (Blazor Server).

| | PC (bureau) | Tablette (atelier) |
|---|---|---|
| Rendu | Interactive Server (circuit `/_blazor`) | **Interactive WebAssembly** (le code tourne dans le navigateur) |
| Entrée | menu, domaine Fabrication, `/fabrication/sorties` | lien `/atelier?societe=8` |
| Connexion | `/connexion` (profil, société, compte général) | `/atelier/connexion` (profil, société) |
| Session | 10 h, ou 30 jours avec « Rester connecté » | **un an**, renouvelée à l'usage : pas de déconnexion automatique |
| Accès | tous les modules autorisés au profil (PRT000P1) | **seulement** les sorties de fabrication |
| Actions | saisie, modification, SSCC, enchaînements | saisie seulement |

## Les projets

```
src/Modules/
  NetPrint.Modules.SortiesFabrication.Partage   adresses, ISortiesFabrication, objets échangés, écrans communs (SaisieSortiesFabrication) ;
                                                seule dépendance : les composants Blazor (Microsoft.AspNetCore.Components.Web)
  NetPrint.Modules.SortiesFabrication.Client    WebAssembly : RoutesAtelier, LayoutAtelier, écrans, SortiesFabricationHttp
  NetPrint.Modules.SortiesFabrication           serveur : DescriptionModule (DOS600), services, DB2, API, écrans du PC
```

- Les écrans communs au PC et à la tablette (la saisie, lot SF1) sont dans le **Partage**, bibliothèque de composants qui tourne
  aussi dans le navigateur ; le PC les affiche en mode serveur avec le service serveur, la tablette en WebAssembly avec le
  service HTTP.
- Le **client** ne référence que le Partage. Le Socle, le Noyau, Web.Commun et les autres modules tirent ASP.NET côté
  serveur et l'ODBC : ils ne tournent pas dans un navigateur, et le code des autres modules ne doit pas partir vers la
  tablette. Vérifié par `ReglesAtelier.Le_client_de_l_atelier_ne_depend_que_du_partage_du_module`.
- Les écrans parlent à **`ISortiesFabrication`**. Sur la tablette, l'implémentation est `SortiesFabricationHttp` (appels à
  `/api/fabrication/sorties/…`) ; l'API appelle l'implémentation serveur, qui porte les règles. **Aucune règle dans le
  client** : son code est téléchargé, donc lisible et modifiable par qui tient la tablette.
- Conséquence : les écrans de la tablette n'utilisent pas les composants de Web.Commun (grilles, dialogues). Ils restent en
  HTML simple avec les classes de la charte (`app.css`), ce qui convient à un écran tactile.

## Le rendu

`App.razor` choisit le composant racine à chaque requête : sous `/atelier` (sauf la page de connexion, statique), c'est
`RoutesAtelier` du client, en `InteractiveWebAssemblyRenderMode(prerender: false)` ; ailleurs, `Routes` en mode serveur.
`Program.cs` déclare les deux modes (`AddInteractiveWebAssemblyComponents`, `AddInteractiveWebAssemblyRenderMode`) et
l'assemblage du client (`AddAdditionalAssemblies`). Passer d'une partie à l'autre recharge la page.

## La connexion et l'isolation

1. Le lien `/atelier?societe=8` mène à `/atelier/connexion` (ou à la saisie si un opérateur est déjà connecté).
2. `EndpointsAtelier` contrôle la société du lien (`ISocietes.LireNomAsync` : elle doit exister dans AA0007), puis le
   compte des terminaux par `IComptesAtelier.ConnecterAsync` (module Atelier, comme PPGlogin de ProduitsFinisPPG) : login et
   mot de passe de `USERS_TAB`, au moins un droit `AUTO_*`, dépôt de réception existant. Ni profil IBM i, ni AI00F, ni
   PRT000P1 (décision de Julien du 07/12/2026). Les envois sont limités comme ceux du bureau (`LimiteConnexion`).
3. La session porte le claim **`poste` = `atelier`** (`SessionNetPrint.EstPosteAtelier`). La société est retenue sur la
   tablette (cookie `NetPrint.Atelier`) pour pré-remplir la connexion suivante.
4. **`RestrictionAtelier`** (après le déchiffrement des jetons, avant l'autorisation) ne sert à cette session que les adresses
   de `AdressesSortiesFabrication.PrefixesAtelier`, les fichiers du client (`/_framework`, `/_content`) et ceux de la charte
   (`PosteAtelier.Autorise`). Le reste : **403** pour une API ou un envoi de formulaire, retour à la saisie pour un écran. Le
   circuit `/_blazor` est refusé, donc aucun écran du PC ne peut tourner. Seule exception : la connexion du bureau (`/connexion`),
   qui remplace la session de l'atelier par une session normale du profil qui se connecte. Vérifié par
   `ReglesAtelier.Une_session_d_atelier_ne_voit_que_les_sorties_de_fabrication`.
5. « Changer d'opérateur » ramène à la page de connexion : une nouvelle connexion remplace la session ; « Déconnecter »
   ferme la session de la tablette.

C'est le **serveur** qui protège : masquer un menu ne suffit pas, puisque n'importe qui peut taper une adresse.

## Socle, familles et versions

*Lot S0, 08/12/2026.* Six applications tablette WinDev (PPG, GraphiDecor, CFP, StocksArticles, PET, Palette) gèrent le stock
par unités SSCC pour des groupes de sociétés différents, avec leurs propres règles (contrôle et saisie des SSCC surtout).
Elles sont reprises comme **une seule tablette** : un socle, une famille par groupe de versions proches, une version par
groupe de sociétés.

```
src/Modules/
  NetPrint.Modules.Atelier                        socle serveur : AtelierDb2 (connexion, USERS_TAB, paramètres), versions
                                                  déclarées, version courante, connexion, session, API /api/atelier/session,
                                                  opérations remplaçables (AddOperationAtelier), filtre de famille (ExigerFamille)
  NetPrint.Modules.Atelier.Partage                socle partagé : VersionAtelier, FonctionAtelier, SessionAtelier, IAtelier,
                                                  AdressesAtelier, exceptions, ReponsesAtelier, Composants/ (EcranAtelier,
                                                  MessagesAtelier, MenuAtelier)
  NetPrint.Modules.Atelier.Client                 coque WebAssembly : RoutesAtelier, LayoutAtelier, session (AtelierHttp)
  NetPrint.Modules.Atelier.ProduitsFinis          famille : ProduitsFinisDb2 (hérite de AtelierDb2), ProduitsFinisService,
                                                  API, Versions/Ppg/ (ce qui est propre à PPG)
  NetPrint.Modules.Atelier.ProduitsFinis.Partage  famille : AdressesProduitsFinis, IProduitsFinis, VersionsProduitsFinis.Ppg
  NetPrint.Modules.Atelier.ProduitsFinis.Client   famille : écrans (bibliothèque Razor), ProduitsFinisHttp
```

- **Version** (`VersionAtelier`) : code (`PPG`…), libellé, famille, adresse du menu, fonctions du menu. La famille la déclare
  au serveur avec ses colonnes `AUTO_*` (`AddVersionAtelier`) ; le socle lit les colonnes de toutes les versions à la connexion.
- **Version de la société** : paramètre `ATELIER` / `VERSIONS` (SAASPARVAL, codes séparés par des virgules ; script
  `db/db2/20261208-1200`). Vide : connexion refusée (pas de version par défaut). Les versions ouvertes à l'opérateur sont celles
  du paramètre dont au moins une fonction est ouverte par ses droits (`VersionsAtelier.Autorisees`).
- **Session** : une version ouverte → elle est rangée dans la session (claim `versionAtelier`) et l'opérateur arrive sur son
  menu ; plusieurs → page statique `/atelier/choix` (NetPrint.Web, `ChoixApplicationAtelier`), dont chaque bouton poste son code
  à `/compte/atelier/version` (code contrôlé côté serveur). Session sans version (tablette connectée avant S0) : la seule version
  ouverte est prise (`IVersionCourante`). Version retirée de la société : plus de version, l'API de la famille répond 403.
- **Opérations propres à une version** : la famille enregistre l'implémentation par défaut
  (`AddOperationAtelier<IOperation, Defaut>()`), la version la remplace **en entier** par un service à clé
  (`AddKeyedScoped<IOperation, ImplVersion>("CODE")`), rangé dans `Versions/<Code>/`. `UseVersionAtelier` lit la version en tête
  des appels à l'API, pour que la résolution ne fasse pas d'accès à la base. Jamais de `if (version == …)` dans le code commun.
  Premiers exemples : `IDetailSessionAtelier` (bandeau : dépôt de réception de PPG) et `IControleConnexionAtelier` (PPG : le
  dépôt de réception doit exister).
- **API d'une famille** : `app.MapApiAtelier().ExigerFamille(Famille)` : session d'atelier exigée, et version de la session
  dans la famille (sinon 403). **API propre à une version** (écrans que seule cette version a) : sous
  `/api/atelier/<famille>/<version>/…`, avec `.ExigerVersion(Code)` en plus (une autre version de la famille reçoit 403).
- **Écrans** : la coque route les écrans des familles (`AdditionalAssemblies` de `RoutesAtelier`, et `AddAdditionalAssemblies`
  de `Program.cs` côté serveur). Un écran de famille dérive d'une base de famille (`EcranProduitsFinis : EcranAtelier`).
- **Règles vérifiées** (`ReglesAtelierVersions`, `ReglesAtelier`) : le socle ne référence aucune famille ; une famille ne
  référence ni une autre famille ni la coque ; une version ne dépend pas d'une autre ; les adresses de toutes les versions sont
  servies à la tablette ; codes de version de la conception ; la coque ne référence que des Partages et des clients de famille.

**Ajouter une version** à une famille existante : déclarer sa `VersionAtelier` dans le Partage de la famille, l'enregistrer
(`AddVersionAtelier` + ses opérations à clé dans `Versions/<Code>/`), ajouter ses écrans propres sous
`/atelier/<famille>/<version>/…`, la compléter dans `ReglesAtelierVersions.Versions`, poser `VERSIONS` pour sa société.
**Ajouter une famille** : trois projets `NetPrint.Modules.Atelier.<Famille>`, `.Partage`, `.Client` sur le modèle de Produits
finis ou de Stocks articles ; `InternalsVisibleTo` de la famille (et de ses tests) dans le csproj du socle (héritage de
`AtelierDb2`, `Lecteur`) ; `AddFamille…` / `MapFamille…` dans `Program.cs` ; le client dans la coque (référence, `RoutesAtelier`, `Program.cs` de
la coque) et dans `AddAdditionalAssemblies` ; la famille dans `ReglesAtelierVersions.Familles` et `ReglesAtelier.Familles` ; `ReglesArchitecture.Modules` ; la référence
de la famille dans `NetPrint.Architecture.Tests` et `NetPrint.Parcours`.
**Familles au 10/12/2026** : Produits finis (version PPG) et Stocks articles (version STOCKSARTICLES, lots SA1 à SA6). Fonctions
communes remontées au socle au lot SA1 : consultation d'une référence et image de l'article (`AtelierService`,
`ConsultationReference`, `ImageArticle`, droit `DroitsCommuns.Consultation`), données et lecture d'une unité. Au lot SA2 :
dépôts proposés à la tablette et articles d'un OF (`IAtelier.DepotsAsync`, `ArticlesOfAsync`), écriture de la déclaration de
fabrication (`AtelierDb2.DeclarerFabricationAsync` : ligne d'OF et dépôt en données, `VerrousApplicatifs`, `ReglesDeclaration`) ;
chaque famille garde son écran et ses contrôles. Au lot SA3 : emplacement (`IAtelier.EmplacementAsync`), rangement
(`AtelierDb2.RangerAsync`, `RecalculerStocksAsync`), contrôle des statuts (`ReglesMouvementsCommuns`) et aides d'écriture des
familles (`TransactionAsync`, `UnitesMouvementAsync`, `InsererA900Async`, `InsererTransfertA700Async`…). Au lot SA4 :
`EcrireDeclarationAsync` appelable dans une transaction de la famille (préparation OPR qui déclare des unités). Au lot SA5 :
fichiers déposés sur l'IFS par la connexion DB2 (`QSYS2.IFS_WRITE_BINARY`, étiquettes carton de StocksArticles). Au 10/12 :
StocksArticles complète (13 fonctions, lots SA1 à SA6). Lot PET1 : version `PET` « Stocks articles PETREL » (société 31) dans
la famille Stocks articles, même menu ; ses écarts sont des données de la version (`IParticularitesStocks`, `Versions/Pet/` :
unités par opération, programme de réédition, lecture de l'OPR ; lots PET2 et PET3 : cartons typés, étiquette de contenu, clôture
de l'OPR avec courriel par `IMessagerie`). StocksArticles PETREL complète au 11/12. Lot GD1 : version `GRAPHIDECOR` « Produits finis GRAPHIDECOR » (société 29) dans la
famille Produits finis, même menu que PPG ; écarts en particularités (`IParticularitesProduitsFinis`, `Versions/GraphiDecor/`). Pas de
chargement différé des familles dans le navigateur (quelques centaines de Ko chacune ; à revoir au-delà de 1 Mo).

## Limites connues

- Pas de saisie hors connexion (décision du 03/12) : sans réseau, la tablette affiche « Le serveur NetPrint ne répond pas ».
- Session sans fin : un changement de mot de passe IBM i ne ferme pas les sessions déjà ouvertes sur les tablettes.
- Premier chargement de quelques Mo (le runtime .NET du navigateur), mis en cache ensuite.
