# Le Noyau et Web.Commun

Deux projets partagés par tous les modules :

- **`NetPrint.Noyau`** : le **métier** commun à plusieurs modules (sociétés, tiers, articles…) ;
- **`NetPrint.Web.Commun`** : les **morceaux d'écran** communs (dialogues, notifications, grilles, bouton « … »).

## Le Noyau

Le Noyau répond à la question : « ce besoin sert-il à plusieurs modules ? ». Si oui, il est dans le Noyau, pas dans un
module. Un client sert aux devis, aux commandes, aux BL et aux factures : il est dans le Noyau.

Les services sont déclarés dans [`NoyauModule.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Noyau/NoyauModule.cs),
branché par `builder.Services.AddNoyau();` dans `Program.cs`.

| Dossier | Service | Sert à | Tables principales |
| --- | --- | --- | --- |
| `Societes/` | `ISocietes` | nom et identité de la société (en-têtes de documents, logo) | AA0007 |
| `Tiers/` | `ITiers`, `IContactsTiers` | recherche et fiche des clients et prospects, destinataires des envois | AA0003, AX00F, PRT051F |
| `Articles/` | `IArticles` | recherche et fiche des articles | |
| `ListesDeChoix/` | `IListesDeChoix` | toutes les recherches F4 / bouton « … » (clients, papiers, opérations…) | reprise des `FEN_Rec*` de ComposantsExternes |
| `Messagerie/` | `IMessagerie`, `IJournalEnvois` | envoi d'e-mails par le SMTP de la société, journal des envois | FAC010, ENV100 |
| `Utilisateurs/` | `IUtilisateurs` | profils | AI00F |
| `Parametres/` | `IParametresSaas` | paramètres de l'application (à la place des `.ini` WinDev) | SAASPARDEF, SAASPARVAL |
| `Evenements/` | `IEvenements` | événements et commentaires d'un objet | EVE300 |
| `Stock/`, `Papier/`, `Canevas/`, `Compteurs/` | | réservé et attendu de stock, conversions de quantités de papier, canevas de texte, n° de dossier | STOCK03, STOCK04, STO141B, ARC010F… |

Le Noyau suit les mêmes règles qu'un module : une interface publique, une implémentation `internal` qui lit la société
dans la session, du SQL paramétré. Un exemple complet et court :
[`Societes/Societes.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Noyau/Societes/Societes.cs).

!!! tip "WinDev"
    Le Noyau joue le rôle des **composants externes** partagés entre projets WinDev (ComposantsExternes, les
    collections de procédures communes). La différence : un module ne peut pas « remonter » ; le Noyau ne connaît
    aucun module (test d'architecture `Le_noyau_ne_depend_d_aucun_module`).

## Web.Commun : les morceaux d'écran communs

Branché par `builder.Services.AddInterfaceNetPrint();` dans `Program.cs`
(dans [`Interface.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web.Commun/Interface.cs)).

### Dialogues et notifications

La charte interdit les fenêtres `alert` et `confirm` du navigateur. On utilise deux services :

```csharp
await Dialogues.AlerterAsync("Le devis est verrouillé par DUPONT.");                 // ≈ Info()
if (await Dialogues.ConfirmerAsync("Supprimer ce document ?", boutonOk: "Supprimer"))  // ≈ OuiNon()
{
    // …
}
Notifications.Succes("Devis enregistré.");          // message temporaire en bas à droite (4 s)
Notifications.Erreur("Envoi impossible : …");       // en rouge (8 s)
```

**Comment ça marche.** `Dialogues` est un service `Scoped` (un par utilisateur). `ConfirmerAsync` range la demande
dans `Courante` et prévient la zone d'affichage `ZoneDialogues.razor` (posée une fois dans la mise en page), qui dessine
la fenêtre. La méthode rend une `Task<bool>` qui **ne se termine qu'au clic** sur Confirmer ou Annuler. L'écran qui
a écrit `await Dialogues.ConfirmerAsync(…)` attend donc la réponse, comme avec `OuiNon()` en WinDev, sans bloquer le
reste de l'application.

Les fenêtres de choix (F4) fonctionnent de la même façon : `FenetresChoix.ChoisirAsync(liste)` rend la ligne choisie, ou
`null` si l'utilisateur annule. Le composant `BoutonRecherche` l'appelle pour vous.

### Les composants à poser dans un écran

| Composant | Rôle | Exemple d'usage |
| --- | --- | --- |
| `BoutonRecherche` | bouton « … » d'une zone (et F4) : ouvre la liste de choix et renvoie la ligne choisie | `<BoutonRecherche Liste="ListeChoix.Client" OnChoix="…" />` |
| `EnteteColonne` | titre de colonne d'une grille : tri, filtre, largeur réglable à la souris | grilles des listes (devis, commandes, BL…) |
| `Explication` | icône ⓘ avec la définition du terme, tirée du glossaire | `<Explication Terme="devis.type" />` |
| `Evenements` | liste et saisie des événements et commentaires (EVE300) d'un objet | fiche commande |
| `SaisieFormat` | saisie d'un format largeur × hauteur (× 3e côté) sur une ligne | devis, dossiers |
| `DefilementHorizontal` | grille plus large que sa place : chevrons « / » à côté, sans barre horizontale | `<DefilementHorizontal><TableOperations … /></DefilementHorizontal>` |

### Les grilles

Les listes reprennent le comportement des tables WinDev :

- **tri et filtres par colonne**, en mémoire sur les lignes déjà chargées (`FiltresColonnes.cs`) ;
- **préférences par utilisateur et par société** (colonnes masquées, largeurs, tri, valeurs par défaut de l'écran) :
  `IPreferencesGrilles`, rangées côté serveur dans `App_Data/preferences/<profil>-<société>.json`. Elles remplacent
  les `.ini` du poste WinDev ;
- **liste virtualisée** : seules les lignes visibles sont dessinées, même avec 10 000 lignes (`<Virtualize>` de
  Blazor, aidé par `ListeAffichee.cs`).

### Défilement horizontal : des chevrons, jamais de barre (règle de la charte, 23/11)

La barre de défilement horizontale est souvent hors de vue (en bas d'une longue grille) et peu pratique. Dans toute
l'application, un bloc plus large que sa place défile par **deux chevrons « et »** posés sur ses côtés : un clic fait
défiler de 80 % de la largeur visible ; un chevron s'estompe en butée ; rien n'apparaît si le bloc tient en entier.

Deux mécanismes, dans cet ordre de préférence :

1. **Grilles et tableaux larges : le composant `DefilementHorizontal`** (Web.Commun). Les chevrons sont à côté de la
   grille et restent au milieu de sa partie visible quand on descend dans la page.
   ```razor
   <DefilementHorizontal>
       <table class="grille grille-detail">…</table>
   </DefilementHorizontal>
   ```
   Pour un bloc qui défile aussi verticalement (liste à hauteur limitée, en-têtes figés), passer ses classes au bloc
   qui défile : `<DefilementHorizontal ClasseContenu="zone-defilement">` (le défilement vertical et l'en-tête figé
   sont gardés).
2. **Tout le reste : automatique** (`saisie.js`). Tout bloc dont le style permet le défilement horizontal
   (`overflow-x` ou `overflow` à `auto` / `scroll`) et qui déborde reçoit une marge intérieure de 28 px de chaque côté
   et ses chevrons dans cette marge (couche `#np-chevrons`, hors du DOM de Blazor) ; sa barre horizontale est masquée
   (`data-np-chevrons`). Il n'y a rien à écrire.

Règles pour les nouveaux écrans :

- ne jamais compter sur la barre horizontale ; ne pas la réafficher (`scrollbar-width`, `::-webkit-scrollbar`) ;
- grille susceptible de déborder (beaucoup de colonnes, texte long) : l'envelopper dans `DefilementHorizontal` ;
- un seul niveau de défilement horizontal : un bloc large ne doit pas élargir son parent (sinon deux paires de
  chevrons). Donner `min-width: 0` aux colonnes flex et une largeur bornée (`max-width: 100%`) aux cartes ;
- laisser au moins 20 px entre deux blocs côte à côte pour les chevrons ;
- textes repris du 5250 : retirer à l'affichage les tirets et flèches de remplissage (« NB DE FERS ------> »), qui
  élargissent les colonnes pour rien.

Limites connues : Firefox ne sait pas masquer seulement la barre horizontale d'un bloc qui défile dans les deux sens
(elle reste visible, fine) ; dans une grille `DefilementHorizontal` sans `ClasseContenu`, l'en-tête ne reste pas figé
quand c'est la page qui défile verticalement.

### Le glossaire

Chaque module fournit ses définitions par une `ISourceGlossaire` (par exemple `GlossaireDevis` pour les Ventes).
Le composant `Explication` va les chercher par leur clé (« devis.client-prospect »). Une notion a ainsi le même texte
partout. Les textes du devis sont relus par le métier : voir [Explications des données clés](../../compte-rendu-explications.md).
