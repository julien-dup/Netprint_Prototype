using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// =====================================================================
// Connexion de l'atelier (tablette « Produits finis ») :
//   - compte des terminaux USERS_TAB (login, mot de passe MD5, droits AUTO_*), comme PPGlogin de l'application
//     ProduitsFinisPPG (décision de Julien du 07/12/2026, qui remplace pour la tablette le profil IBM i du 03/12) ;
//   - la société du lien doit exister (AA0007) ;
//   - la session porte le poste « atelier » : elle n'a accès qu'aux fonctions de la tablette (RestrictionAtelier), et ne se
//     ferme pas d'elle-même (cookie conservé un an) ; « Changer d'opérateur » ramène à la connexion ;
//   - la société de la dernière connexion est retenue sur la tablette (cookie NetPrint.Atelier) pour pré-remplir la page ;
//   - versions de tablette (08/12/2026, conception § 6.4) : une seule ouverte à l'opérateur → elle est rangée dans la session
//     et l'opérateur arrive sur son menu ; plusieurs → écran de choix (/atelier/choix), dont le formulaire est posté ici.
// =====================================================================
public static class EndpointsAtelier
{
    public const string CookieSociete = "NetPrint.Atelier";

    public static IEndpointRouteBuilder MapEndpointsAtelier(this IEndpointRouteBuilder app)
    {
        var compte = app.MapGroup(AdressesAtelier.CompteAtelier);

        // Le jeton anti-falsification du formulaire est contrôlé automatiquement (UseAntiforgery + [FromForm])
        compte.MapPost("/connexion", ConnexionAsync).AllowAnonymous().RequireRateLimiting(LimiteConnexion.Strategie);

        compte.MapPost("/deconnexion", async (HttpContext http) =>
        {
            await SessionNetPrint.FermerAsync(http);
            return Results.LocalRedirect("~" + AdressesAtelier.ConnexionAtelier);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute());
        compte.MapPost("/version", ChoixVersionAsync).WithMetadata(new RequireAntiforgeryTokenAttribute());

        return app;
    }

    private static async Task<IResult> ConnexionAsync(
        HttpContext http,
        [FromForm] FormulaireConnexionAtelier f,
        IComptesAtelier comptes,
        ISocietes societes,
        ILogger<FormulaireConnexionAtelier> log,
        CancellationToken ct)
    {
        // Login tel quel (USERS_TAB.LOGIN, comparé à l'identique comme le PHP), sans les blancs (SansEspace du WinDev)
        var login = (f.Profil ?? "").Trim();

        // En cas d'erreur : retour sur la page de connexion de l'atelier avec le message et la saisie (sauf le mot de passe)
        IResult Echec(string message) => Results.LocalRedirect(
            $"~{AdressesAtelier.ConnexionAtelier}?erreur={Uri.EscapeDataString(message)}" +
            $"&profil={Uri.EscapeDataString(login)}&societe={Uri.EscapeDataString(f.Societe ?? "")}");

        if (login == "" || login.Length > 30) return Echec("L'utilisateur est obligatoire.");
        if (string.IsNullOrEmpty(f.MotDePasse)) return Echec("Le mot de passe est obligatoire.");
        if (!int.TryParse(f.Societe, out var societe) || societe is <= 0 or > 9999) return Echec("Le code société est obligatoire.");

        // 1. La société doit exister (AA0007)
        string? nomSociete;
        try
        {
            nomSociete = await societes.LireNomAsync(societe, ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Atelier : lecture de la société {Societe} impossible", societe);
            return Echec("Lecture de la société impossible. Réessayez dans quelques instants.");
        }
        if (nomSociete is null) return Echec($"La société {societe} n'existe pas.");

        // 2. Compte des terminaux (USERS_TAB), versions de tablette de la société ouvertes par ses droits AUTO_*
        var (erreur, _, versions) = await comptes.ConnecterAsync(login, f.MotDePasse, societe, ct);
        if (erreur is not null) return Echec(erreur);

        // 3. Session de l'atelier (sans déconnexion automatique), avec la version si elle est seule, et société retenue
        var version = versions.Count == 1 ? versions[0] : null;
        await SessionNetPrint.OuvrirAsync(http, new UtilisateurConnecte(login, societe, nomSociete, 0), resterConnecte: true,
            atelier: true, versionAtelier: version?.Code);
        http.Response.Cookies.Append(CookieSociete, societe.ToString(), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = http.Request.IsHttps,
            IsEssential = true,
            Expires = DateTimeOffset.UtcNow.AddYears(1),
        });
        log.LogInformation("Atelier : connexion de {Login}, société {Societe}, version {Version}", login, societe,
            version?.Code ?? "à choisir");
        return Results.LocalRedirect("~" + (version?.AdresseMenu ?? AdressesAtelier.Choix));
    }

    // Choix de l'application (écran /atelier/choix) : le code doit être une version ouverte à l'opérateur (un code forgé est
    // refusé, la session reste inchangée) ; la session est rouverte avec la version, puis menu de la version
    private static async Task<IResult> ChoixVersionAsync(
        HttpContext http,
        [FromForm] FormulaireChoixVersion f,
        IComptesAtelier comptes,
        ILogger<FormulaireChoixVersion> log,
        CancellationToken ct)
    {
        if (!http.User.EstPosteAtelier()) return Results.LocalRedirect("~" + AdressesAtelier.ConnexionAtelier);
        var u = http.User.Utilisateur();
        var versions = await comptes.VersionsAsync(u.Profil, u.Societe, ct);
        var version = versions.FirstOrDefault(v => v.Code.Equals((f.Code ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        if (version is null)
        {
            log.LogWarning("Atelier : version {Code} refusée à {Login}, société {Societe}", f.Code, u.Profil, u.Societe);
            return Results.LocalRedirect(
                $"~{AdressesAtelier.Choix}?erreur={Uri.EscapeDataString("Cette application n'est pas ouverte à votre compte.")}");
        }
        await SessionNetPrint.OuvrirAsync(http, u, resterConnecte: true, atelier: true, versionAtelier: version.Code);
        return Results.LocalRedirect("~" + version.AdresseMenu);
    }
}

// Champ du formulaire de choix de l'application (écran /atelier/choix)
public sealed class FormulaireChoixVersion
{
    public string? Code { get; set; }
}

// Champs du formulaire de connexion de l'atelier (noms = attributs « name » de ConnexionAtelier.razor)
public sealed class FormulaireConnexionAtelier
{
    public string? Profil { get; set; }
    public string? MotDePasse { get; set; }
    public string? Societe { get; set; }
}
