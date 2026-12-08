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

## Limites connues

- Pas de saisie hors connexion (décision du 03/12) : sans réseau, la tablette affiche « Le serveur NetPrint ne répond pas ».
- Session sans fin : un changement de mot de passe IBM i ne ferme pas les sessions déjà ouvertes sur les tablettes.
- Premier chargement de quelques Mo (le runtime .NET du navigateur), mis en cache ensuite.
