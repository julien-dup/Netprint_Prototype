# Connexion et session

Deuxième fil rouge : ce qui se passe entre l'ouverture de l'application et l'arrivée sur l'accueil. C'est la reprise de
`FEN_Connexion` (WinDev).

## La carte du voyage

```mermaid
sequenceDiagram
    actor U as Utilisateur
    participant R as Routes.razor
    participant P as Connexion.razor<br/>(page statique)
    participant C as EndpointsCompte<br/>POST /compte/connexion
    participant A as AuthentificateurIbmi
    participant N as IUtilisateurs
    participant S as ISocietes / IDroitsSocietes
    participant DB as IBM i / DB2

    U->>R: ouvre /ventes/devis, sans session
    R-->>U: redirection /connexion?retour=/ventes/devis
    U->>P: saisit profil, mot de passe, société
    P->>C: envoi du formulaire (POST)
    C->>A: VerifierAsync(profil, mot de passe)
    A->>DB: connexion ODBC d'essai avec ce profil
    DB-->>A: acceptée (ou SQLSTATE 28xxx : refusée)
    C->>N: ExisteAsync(profil)
    N->>DB: SELECT 1 FROM AI00F WHERE RPRF = ?
    C->>S: LireNomAsync(société), ProfilAutoriseAsync(société, profil)
    S->>DB: AA0007, puis PRT000P1 « STEssss » (profil, sinon groupe AI00F)
    C->>C: SessionNetPrint.OuvrirAsync : cookie chiffré
    C-->>U: redirection vers /ventes/devis
```

## 1. Pas de session : retour à la connexion

Un écran demande une session (par défaut, tous). Sans cookie valide, `Routes.razor` affiche `RedirectionConnexion` :

```csharp title="src/NetPrint.Web/Composants/RedirectionConnexion.razor"
var retour = "/" + Navigation.ToBaseRelativePath(Navigation.Uri);
Navigation.NavigateTo($"{AuthentificationNetPrint.PageConnexion}?retour={Uri.EscapeDataString(retour)}", forceLoad: true);
```

L'adresse demandée est gardée dans `?retour=…`, pour y revenir après la connexion.

## 2. La page de connexion : un simple formulaire

[`Connexion.razor`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web/Composants/Pages/Connexion.razor)
est une page **statique** (`[ExcludeFromInteractiveRouting]`) : pas de circuit Blazor, juste du HTML.

```razor title="Connexion.razor (extrait)"
@page "/connexion"
@layout LayoutConnexion
@attribute [AllowAnonymous]
@attribute [ExcludeFromInteractiveRouting]

<form method="post" action="compte/connexion" class="fenetre connexion">
    <AntiforgeryToken />
    <input type="hidden" name="retour" value="@Retour" />
    …
    <input name="profil" maxlength="10" autocomplete="username" required autofocus value="@Profil" />
    <input name="motDePasse" type="password" autocomplete="current-password" required />
    <input name="societe" class="num6" inputmode="numeric" maxlength="4" required value="@Societe" />
    …
</form>
```

**Pourquoi une page statique ?** Une session est un **cookie** posé dans le navigateur. Un cookie ne peut être posé
que dans la réponse à une vraie requête HTTP. Un écran Blazor interactif ne fait pas de requête HTTP à chaque clic
(tout passe par le circuit) : il ne peut donc pas poser le cookie. D'où un formulaire classique, envoyé à
`/compte/connexion`.

- `@attribute [AllowAnonymous]` : la page est accessible sans session (heureusement).
- `<AntiforgeryToken />` : un jeton caché qui prouve que le formulaire vient bien de notre page, et pas d'un autre site.
- Les paramètres `[SupplyParameterFromQuery]` (`Erreur`, `Profil`, `Societe`…) servent à réafficher le message et la
  saisie après un échec (sauf le mot de passe).

## 3. Le traitement : `EndpointsCompte`

[`src/NetPrint.Web/Compte/EndpointsCompte.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Web/Compte/EndpointsCompte.cs)
reçoit le formulaire.

```csharp
compte.MapPost("/connexion", ConnexionAsync).AllowAnonymous();
```

`ConnexionAsync` reçoit les champs du formulaire dans un objet `FormulaireConnexion` (les noms des propriétés
correspondent aux attributs `name` du HTML), et les services dont elle a besoin, par injection :

```csharp
private static async Task<IResult> ConnexionAsync(
    HttpContext http,
    [FromForm] FormulaireConnexion f,
    IAuthentificateur authentificateur,
    IUtilisateurs utilisateurs,
    ISocietes societes,
    IDroitsSocietes droits,
    ILogger<FormulaireConnexion> log,
    CancellationToken ct)
```

Puis, dans l'ordre :

### a. Contrôle des saisies

```csharp
if (profil == "" || profil.Length > 10) return Echec("Le profil est obligatoire (10 caractères maximum).");
if (string.IsNullOrEmpty(f.MotDePasse)) return Echec("Le mot de passe est obligatoire.");
if (!int.TryParse(f.Societe, out var societe) || societe is <= 0 or > 9999) return Echec("Le code société est obligatoire.");
```

`Echec(message)` renvoie vers `/connexion?erreur=…&profil=…&societe=…` : la page se réaffiche avec le message.
Les champs du formulaire sont tous des `string?` pour pouvoir renvoyer un message clair si la saisie n'est pas un nombre.

### b. Vérification du profil et du mot de passe

```csharp
switch (await authentificateur.VerifierAsync(profil, f.MotDePasse, ct))
{
    case ResultatAuthentification.Refuse:
        return Echec("Profil ou mot de passe incorrect.");
    case ResultatAuthentification.Indisponible:
        return Echec("Le serveur IBM i ne répond pas. Réessayez dans quelques instants.");
}
```

`AuthentificateurIbmi` (dans le Socle, `Session/Authentificateur.cs`) reprend le `SQLConnecte` du composant Connexion
WinDev : il **ouvre une connexion ODBC d'essai avec le profil et le mot de passe saisis**. Si l'IBM i l'accepte, le
mot de passe est bon.

- Le mot de passe n'est **ni stocké ni gardé** : il sert à cet essai, puis disparaît.
- Une erreur SQLSTATE `28xxx` veut dire « autorisation refusée » ; toute autre erreur veut dire « IBM i injoignable ».
- En **mode démo** (développement seulement), le mot de passe n'est pas vérifié. Avec une chaîne DB2, AI00F et le droit
  sur la société restent contrôlés : le profil doit exister dans AI00F. Sans chaîne DB2, rien n'est contrôlé.

Ensuite, l'application travaille avec **son propre compte de service** (`ConnectionStrings:Db2`), pas avec le profil
de l'utilisateur.

### c. Le profil doit être déclaré dans NetPrint (AI00F)

```csharp
if (!await utilisateurs.ExisteAsync(profil, ct))
    return Echec("Votre profil n'est pas déclaré dans NetPrint. Demandez sa création à votre administrateur.");
```

Comme MenuNetprint : un profil IBM i valide mais **absent d'AI00F** n'entre pas. Sans ce contrôle, il entrerait sans
groupe (`AI00F.AGROUP`) ni ligne PRT000P1, donc avec tous les droits (« aucune ligne = tout permis », comme le 5250).
Ajouté le 27/11 ; parcours Playwright `ConnexionTests`. Contrôlé à la connexion seulement : un profil retiré d'AI00F
garde sa session jusqu'à son expiration (10 h, ou 30 jours avec « Rester connecté »).

### d. La société doit exister, et le profil y avoir droit

```csharp
nomSociete = await societes.LireNomAsync(societe, ct);
autorise = nomSociete is not null && await droits.ProfilAutoriseAsync(societe, profil, ct);
// …
if (nomSociete is null) return Echec($"La société {societe} n'existe pas.");
if (!autorise) return Echec($"Votre profil n'est pas autorisé sur la société {societe}.");
```

`IDroitsSocietes` (Noyau, `Societes/DroitsSocietes.cs`, 27/11) lit dans PRT000P1 la ligne du programme `STE` + n° de
société sur 4 chiffres (`STE0008`) : celle du profil, sinon celle de son groupe AI00F, comme PRT810 de NP11. La société
est interdite quand l'option Total (AOPT01) vaut `**` ; pas de ligne : autorisée. Même contrôle dans la page Paramètres
(changement de société). Il n'est pas refait pendant la session : une société retirée à un profil le reste jusqu'à sa
prochaine connexion.

### e. Ouverture de la session

```csharp
await SessionNetPrint.OuvrirAsync(http, new UtilisateurConnecte(profil, societe, nomSociete, compteGeneral), f.ResterConnecte);
return Results.LocalRedirect("~" + retour);
```

`LocalRedirect` n'accepte qu'une adresse de l'application (`AdresseRetour.Locale`, Socle, vérifie qu'elle commence par
un seul `/` et ne contient ni blanc ni caractère de contrôle) : un lien piégé ne peut pas renvoyer l'utilisateur vers un
autre site après sa connexion.

Les envois de ce formulaire sont limités à 5 essais par minute et par adresse IP (`LimiteConnexion`, réglable par
`Authentification:EssaisParMinute`). La connexion par compte Microsoft (Entra ID), qui peut remplacer ce formulaire, est
décrite dans [Connexion Microsoft Entra ID](../fondations/connexion-entra.md).

## 4. Ce qu'il y a dans la session

[`SessionNetPrint.OuvrirAsync`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Session/SessionNetPrint.cs)
range les informations dans des **claims** (des couples nom / valeur) :

| Claim | Valeur |
| --- | --- |
| `Name` | le profil IBM i (`DUPONT`) |
| `societe` | le code société (`8`) |
| `nomSociete` | le nom réduit (AA0007.SRS) |
| `compteGeneral` | le compte général (411000 par défaut) |
| `compteClient` | le compte client par défaut (0 : aucun) |

Ces claims sont **chiffrés** dans le cookie `NetPrint.Session`. Le navigateur le renvoie à chaque requête, mais ne peut
ni le lire ni le modifier. Le cookie est illisible par JavaScript (`HttpOnly`), limité au site (`SameSite=Strict`),
valable 10 heures et renouvelé tant qu'on travaille ; « Rester connecté » le garde 30 jours.

!!! tip "WinDev"
    C'est l'équivalent des variables globales remplies par `FEN_Connexion` (profil, société…), à une différence près :
    elles ne vivent pas dans la mémoire d'un exécutable, mais dans le cookie. Plusieurs onglets partagent donc la même
    session, et un redémarrage du serveur ne déconnecte personne (si les clés de chiffrement sont gardées dans un
    dossier : réglage `DataProtection:Dossier` en recette).

## 5. Relire la session dans un module

Un service ne lit jamais le cookie lui-même. Il passe par `IUtilisateurCourant` (voir [Le Socle](../fondations/socle.md#lutilisateur-connecte-iutilisateurcourant)) :

```csharp
var u = await utilisateur.ExigerAsync();   // u.Profil, u.Societe, u.CompteGeneral…
```

## Changer de société, se déconnecter

- **Paramètres** (menu utilisateur, page `/parametres`) : un autre formulaire statique, envoyé à `/compte/parametres`.
  Il ouvre une **nouvelle session** pour le même profil avec la nouvelle société ou les nouveaux comptes, sans
  redemander le mot de passe. Après un changement de société, retour à l'accueil : les écrans ouverts n'ont plus de sens.
- **Se déconnecter** : un formulaire dans le menu utilisateur, envoyé à `/compte/deconnexion`, qui supprime le cookie.

!!! example "Point d'arrêt"
    Poser un point d'arrêt sur la première ligne de `ConnexionAsync` dans `EndpointsCompte.cs`. Se déconnecter, puis
    se reconnecter : on s'arrête avant même que la page d'accueil s'affiche. Survoler `f` : on voit ce que le navigateur
    a envoyé.
