# Fil rouge : une recherche de devis

On suit un seul geste de l'utilisateur, du début à la fin : dans **Devis**, il tape un n° de client et clique sur
**Chargement**. On traverse les trois couches d'un module (écran, service, données), le Socle et DB2.

C'est l'équivalent du bouton `BTN_Chargement` de `FEN_ConsultationDevis` en WinDev. Le détail métier de cet écran est
dans les comptes rendus du module Ventes ([Compléments de la consultation](../../compte-rendu-complements-consultation.md)).

## La carte du voyage

```mermaid
sequenceDiagram
    actor U as Utilisateur
    participant E as ConsultationDevis.razor<br/>(Écran)
    participant S as ConsultationDevisService<br/>(Service)
    participant UC as IUtilisateurCourant<br/>(Socle)
    participant D as ConsultationDevisDb2<br/>(Données)
    participant DB as DB2 NP11F

    U->>E: clic « Chargement » (submit du formulaire)
    E->>S: RechercherAsync(critères)
    S->>UC: ExigerAsync()
    UC-->>S: profil, société 8, compte 411000
    S->>D: RepresentantImposeAsync(société, profil)
    D->>DB: SELECT … FROM B000F
    S->>S: Restreindre, Controler
    S->>D: RechercherAsync(société, critères)
    D->>DB: SELECT … FROM D5000F … WHERE RSOC = ? AND …
    DB-->>D: lignes brutes
    D-->>S: LigneListeBrute (noms des zones DB2)
    S-->>E: LigneListeDevis (noms métier)
    E-->>U: la liste s'affiche
```

Les fichiers, dans l'ordre :

| Étape | Fichier |
| --- | --- |
| 1. Écran | [`Ecrans/Devis/ConsultationDevis.razor`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/Modules/NetPrint.Modules.Ventes/Ecrans/Devis/ConsultationDevis.razor) |
| 2. Contrat | [`NetPrint.Modules.Ventes.Contrats/ConsultationDevis.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/Modules/NetPrint.Modules.Ventes.Contrats/ConsultationDevis.cs) |
| 3. Service | [`Services/ConsultationDevisService.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/Modules/NetPrint.Modules.Ventes/Services/ConsultationDevisService.cs) |
| 4. Données | [`Donnees/ConsultationDevisDb2.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/Modules/NetPrint.Modules.Ventes/Donnees/ConsultationDevisDb2.cs) |
| 5. Socle | [`NetPrint.Socle/Donnees/BaseDb2.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Donnees/BaseDb2.cs), [`ConnexionsDb2.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/src/NetPrint.Socle/Donnees/ConnexionsDb2.cs) |

## Étape 0 : comment l'écran sait qu'il existe

L'adresse `/ventes/devis` est déclarée en tête de l'écran :

```razor title="Ecrans/Devis/ConsultationDevis.razor"
@page "/ventes/devis"
@inject IConsultationDevis Consultation
@inject EtatConsultationDevis Etat
@inject Dialogues Dialogues
@inject Notifications Notifications
```

Les services sont fournis parce que le module les a déclarés au démarrage, dans `VentesModule.cs` :

```csharp title="VentesModule.cs (extrait)"
services.AddScoped<IConsultationDevis, ConsultationDevisService>();
services.AddScoped<ConsultationDevisDb2>();
services.AddScoped<EtatConsultationDevis>();   // critères et liste conservés pendant la session (retour du détail)
```

Comment l'application trouve un écran rangé dans le projet Ventes : voir [Menu, accueil et modules](../portail/navigation-modules.md).

## Étape 1 : l'écran

### Les critères sont liés à un objet

```razor title="Ecrans/Devis/ConsultationDevis.razor"
<form class="panneau-criteres" @onsubmit="RechercherAsync">
    <label class="champ">
        <span>N° devis</span>
        <input type="number" class="num6" @bind="C.Numero" />
    </label>
    <div class="champ">
        <span>Client <Explication Terme="devis.client-prospect" /></span>
        <div class="ligne-champs">
            <input type="number" class="num6" title="Compte général" @bind="C.CompteGeneral" />
            <input type="number" class="num7" title="Compte client (auxiliaire)" @bind="C.CompteClient" />
            <BoutonRecherche Liste="ListeChoix.Client" Titre="Rechercher un client" OnChoix='l => ChoisirClient(l)' />
        </div>
    </div>
```

`C` est l'objet `CriteresDevis` (déclaré dans le contrat). Chaque zone est liée à une propriété par `@bind`. Au
moment du clic, `C` contient déjà tout ce que l'utilisateur a saisi : pas besoin de relire les champs un par un.

`C` est rangé dans `EtatConsultationDevis` (service `Scoped`) : en revenant du détail d'un devis, l'utilisateur
retrouve ses critères.

### Le clic

Le bouton « Chargement » soumet le formulaire, ce qui appelle `RechercherAsync` :

```csharp title="Ecrans/Devis/ConsultationDevis.razor, bloc @code"
private async Task RechercherAsync()
{
    if (chargement) return;                       // un second clic pendant la recherche est ignoré
    chargement = true;                            // affiche « Chargement… », grise les boutons
    try
    {
        var resultat = await Consultation.RechercherAsync(C);
        Etat.Lignes = resultat.Lignes.ToList();
        Etat.Tronque = resultat.Tronque;          // plus de 10 000 devis : la liste est coupée
        Etat.Selection = null;
        Actualiser();                             // applique tri et filtres de colonnes
    }
    catch (RegleMetierException ex)
    {
        await Dialogues.AlerterAsync(ex.Message); // « Vous devez renseigner au moins un critère. »
    }
    catch (Exception ex)
    {
        Notifications.Erreur($"Recherche impossible : {ex.Message}");
    }
    finally
    {
        chargement = false;
    }
}
```

L'écran **ne contrôle rien lui-même** et **ne connaît pas le SQL**. Il appelle le service, puis range le résultat.
Le test d'architecture `Les_ecrans_n_accedent_jamais_a_la_base` empêche un écran d'utiliser `System.Data` ou les
classes de `Donnees/`.

!!! example "Point d'arrêt"
    Poser un point d'arrêt sur `var resultat = await Consultation.RechercherAsync(C);`. Lancer, ouvrir **Devis**,
    saisir un compte client, cliquer **Chargement**. Survoler `C` : on voit toutes les valeurs saisies.
    F11 (pas à pas détaillé) entre dans le service.

## Étape 2 : le contrat

L'écran appelle `IConsultationDevis.RechercherAsync`. C'est une interface : elle dit **quoi** (« rechercher des devis
selon ces critères, rendre une liste »), pas **comment**. Elle est dans le projet `.Contrats` pour que d'autres modules
puissent aussi l'utiliser (la Production s'en sert pour créer un dossier depuis un devis).

```csharp title="NetPrint.Modules.Ventes.Contrats/ConsultationDevis.cs"
Task<ResultatRecherche<LigneListeDevis>> RechercherAsync(CriteresDevis criteres, CancellationToken ct = default);
```

`ResultatRecherche<T>` (dans `NetPrint.Socle/Communs.cs`) porte la liste et un indicateur `Tronque`.

## Étape 3 : le service, où vivent les règles

```csharp title="Services/ConsultationDevisService.cs"
public async Task<ResultatRecherche<LigneListeDevis>> RechercherAsync(CriteresDevis criteres, CancellationToken ct = default)
{
    var u = await utilisateur.ExigerAsync();
    var c = criteres.Copier();

    Restreindre(c, await donnees.RepresentantImposeAsync(u.Societe, u.Profil, ct));
    if (c.CompteClient is > 0 && c.CompteGeneral is null or 0) c.CompteGeneral = u.CompteGeneral;

    Controler(c);

    var brut = await donnees.RechercherAsync(u.Societe, c, ct);
    return new(brut.Lignes.Select(VersLigneListe).ToList(), brut.Tronque);
}
```

Ligne par ligne :

1. **`utilisateur.ExigerAsync()`** lit l'utilisateur connecté dans la session : profil, société, compte général.
   S'il n'y a pas de session, une exception arrête tout. **La société ne vient jamais de l'écran.**
2. **`criteres.Copier()`** : le service travaille sur une copie, pour ne pas modifier sous les yeux de l'utilisateur
   les critères affichés.
3. **`Restreindre`** : si le profil est un représentant « imposé » (`B000F.ILIMIT = 'O'`), son n° de représentant
   remplace toujours celui de l'écran. C'est la règle R6 du WinDev.
4. **`Controler(c)`** : la procédure `Controle` de `FEN_ConsultationDevis`, avec les mêmes messages :

    ```csharp
    if (aucunCritere) throw new RegleMetierException("Vous devez renseigner au moins un critère.");
    if (c.CompteClient is > 0 && c.Prospect is > 0)
        throw new RegleMetierException("Vous ne pouvez pas renseigner le client et le prospect.");
    ```

5. **`donnees.RechercherAsync(u.Societe, c, ct)`** : la lecture DB2, avec la société de la session.
6. **`Select(VersLigneListe)`** : chaque ligne brute (noms des zones DB2 : `Rgen`, `Dedes1`, `Delrff`…) est
   transformée en ligne métier (`CodeClientProspect`, `Designation`, `FormatFini`, valeur du devis calculée…).
   L'écran ne voit jamais les noms des zones DB2.

!!! tip "WinDev"
    `Restreindre` et `Controler` sont `internal static` : ce sont des fonctions pures, sans base ni session. Les tests
    du module les appellent directement avec des critères fabriqués à la main. C'est l'intérêt d'avoir sorti les règles
    du code du bouton.

!!! example "Point d'arrêt"
    Dans `Controler`, poser un point d'arrêt sur le premier `throw`. Cliquer **Chargement** sans aucun critère :
    on s'y arrête, puis F5 : la fenêtre « Information » s'ouvre dans l'écran. On a vu le message traverser les couches.

## Étape 4 : les données, où vit le SQL

```csharp title="Donnees/ConsultationDevisDb2.cs"
internal sealed class ConsultationDevisDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<ResultatRecherche<LigneListeBrute>> RechercherAsync(int societe, CriteresDevis c, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        var sql = new StringBuilder($"""
            SELECT a.RGEN, a.RCLI, a.RPROSP, b.CNOM, c.DRS, a.DEDATA, a.DEDATM, a.DEDATJ, …
            FROM {b}.D5000F a
            LEFT OUTER JOIN {b}.AA0003 b ON a.RSOC = b.RSOC AND a.RGEN = b.RGEN AND a.RCLI = b.RCLI AND b.CTAG <> '*'
            …
            WHERE a.RSOC = ?
            """);
        cmd.Parameters.Valeur(societe);

        void Et(string condition, params object?[] valeurs)
        {
            sql.Append(" AND ").Append(condition);
            foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        }
        // …
        if (c.TypeDevis is "T" or "C") Et("a.RCOUT = ?", c.TypeDevis);
        // …
        sql.Append($" ORDER BY a.RDEV DESC, a.RVERS DESC, a.RHYPO DESC FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY");
```

Ce qu'il faut remarquer :

- **La requête se construit selon les critères saisis.** La petite fonction locale `Et` ajoute une condition **et** sa
  valeur en même temps : impossible d'oublier un paramètre ou de les décaler.
- **Chaque valeur passe par `?`** et `Parameters.Valeur(…)`, dans l'ordre d'apparition. Jamais de
  `"… WHERE RSOC = " + societe`.
- **`FETCH FIRST 10 001 ROWS`** : on lit une ligne de plus que le maximum. Si elle arrive, on sait que la liste est
  coupée (`Tronque: true`) sans avoir à compter.

La lecture des lignes :

```csharp
var lignes = new List<LigneListeBrute>();
await using var rd = await cmd.ExecuteReaderAsync(ct);
while (await rd.ReadAsync(ct))
{
    if (lignes.Count == LimitesRecherche.Maximum) return new(lignes, Tronque: true);
    lignes.Add(new LigneListeBrute(
        Rgen: rd.Entier(0), Rcli: rd.Entier(1), Rprosp: rd.Entier(2), Cnom: rd.Texte(3), Drs: rd.Texte(4),
        // …
    ));
}
return new(lignes, Tronque: false);
```

`rd.Entier(0)`, `rd.Texte(3)`, `rd.Nombre(14)` sont des extensions du Socle : elles gèrent les zones nulles, enlèvent les
blancs de fin des zones alpha AS400 et convertissent les zones packées. Voir [Le Socle](socle.md#lire-les-zones-db2).

!!! tip "WinDev"
    | WinDev | Ici |
    | --- | --- |
    | `HExécuteRequêteSQL(REQ, hRequêteDéfaut, sSQL)` | `cmd.CommandText = …` puis `ExecuteReaderAsync` |
    | `POUR TOUT REQ` / `HLitSuivant` | `while (await rd.ReadAsync(ct))` |
    | `REQ.RGEN` | `rd.Entier(0)` (par position de la colonne dans le `SELECT`) |
    | `HFermeConnexion` | automatique, par `await using` |

!!! example "Point d'arrêt"
    Poser un point d'arrêt sur `cmd.CommandText = sql.ToString();`. Survoler `sql` : c'est la requête exacte envoyée à
    DB2. On peut la copier dans *Exécuter des scripts SQL* d'ACS pour la tester (en remplaçant les `?` par les valeurs
    de `cmd.Parameters`).

## Étape 5 : le Socle ouvre la connexion

```csharp title="Donnees/ConsultationDevisDb2.cs"
private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
{
    var cnx = BaseDb2.Connexion(config);
    await cnx.OuvrirAsync(ct);
    return cnx;
}
```

`BaseDb2.Connexion` fabrique la connexion avec la chaîne `ConnectionStrings:Db2`. `cnx.OuvrirAsync` (et non
`OpenAsync`) passe par le point unique du Socle : un plafond de connexions simultanées, et l'exécution de la requête hors
du fil de l'écran, pour que « Chargement… » s'affiche vraiment. L'explication complète est dans
[Le Socle](socle.md#ouvrir-une-connexion-ouvrirasync).

## Le retour

Le résultat remonte les couches dans l'autre sens. Quand `RechercherAsync` de l'écran se termine, Blazor redessine
l'écran : la table des devis apparaît. Seul le HTML qui a changé part vers le navigateur.

## Ce qu'il faut retenir

| Couche | Fait | Ne fait jamais |
| --- | --- | --- |
| Écran | lie les saisies, appelle le service, affiche, gère les erreurs | contrôler une règle, écrire du SQL, choisir la société |
| Service | lit la session, applique les règles, transforme les lignes | toucher au HTML, écrire du SQL |
| Données | construit le SQL paramétré, lit DB2, rend des lignes brutes | décider d'une règle métier, lire la session |

Pour suivre à son tour un autre écran, la méthode est toujours la même : partir de `@page`, trouver le service appelé par
le bouton, puis **Ctrl+F12** (*Atteindre l'implémentation*) sur la méthode du contrat pour arriver dans le service,
et F12 sur l'appel à `donnees.…` pour arriver dans la classe de `Donnees/`. (F12 seul sur une méthode d'interface
ouvre l'interface, pas le service.)
