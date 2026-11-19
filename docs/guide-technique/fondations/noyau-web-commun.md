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

### Les grilles

Les listes reprennent le comportement des tables WinDev :

- **tri et filtres par colonne**, en mémoire sur les lignes déjà chargées (`FiltresColonnes.cs`) ;
- **préférences par utilisateur et par société** (colonnes masquées, largeurs, tri, valeurs par défaut de l'écran) :
  `IPreferencesGrilles`, rangées côté serveur dans `App_Data/preferences/<profil>-<société>.json`. Elles remplacent
  les `.ini` du poste WinDev ;
- **liste virtualisée** : seules les lignes visibles sont dessinées, même avec 10 000 lignes (`<Virtualize>` de
  Blazor, aidé par `ListeAffichee.cs`).

### Le glossaire

Chaque module fournit ses définitions par une `ISourceGlossaire` (par exemple `GlossaireDevis` pour les Ventes).
Le composant `Explication` va les chercher par leur clé (« devis.client-prospect »). Une notion a ainsi le même texte
partout. Les textes du devis sont relus par le métier : voir [Explications des données clés](../../compte-rendu-explications.md).
