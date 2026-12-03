using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using NetPrint.Modules.SortiesFabrication;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// =====================================================================
// Connexion de l'atelier (tablette des sorties de fabrication, décisions de Julien du 03/12/2026) :
//   - un compte par opérateur : son profil IBM i et son mot de passe, mêmes contrôles qu'au bureau (VerifierConnexionAsync :
//     profil déclaré dans AI00F, société existante et autorisée) ;
//   - le profil doit avoir le droit du module (programmes PRT000P1 du module, DOS600 : « ** » en Total = refusé) ;
//   - la session porte le poste « atelier » : elle n'a accès qu'aux sorties de fabrication (RestrictionAtelier), et ne se
//     ferme pas d'elle-même (cookie conservé un an) ; « Changer d'opérateur » ramène à la connexion ;
//   - la société de la dernière connexion est retenue sur la tablette (cookie NetPrint.Atelier) pour pré-remplir la page.
// =====================================================================
public static class EndpointsAtelier
{
    public const string CookieSociete = "NetPrint.Atelier";

    public static IEndpointRouteBuilder MapEndpointsAtelier(this IEndpointRouteBuilder app)
    {
        var compte = app.MapGroup(AdressesSortiesFabrication.CompteAtelier);

        // Le jeton anti-falsification du formulaire est contrôlé automatiquement (UseAntiforgery + [FromForm])
        compte.MapPost("/connexion", ConnexionAsync).AllowAnonymous();

        compte.MapPost("/deconnexion", async (HttpContext http) =>
        {
            await SessionNetPrint.FermerAsync(http);
            return Results.LocalRedirect("~" + AdressesSortiesFabrication.ConnexionAtelier);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute());

        return app;
    }

    private static async Task<IResult> ConnexionAsync(
        HttpContext http,
        [FromForm] FormulaireConnexionAtelier f,
        IAuthentificateur authentificateur,
        IUtilisateurs utilisateurs,
        ISocietes societes,
        IDroitsSocietes droits,
        IDroitsProgrammes droitsProgrammes,
        IEnumerable<DescriptionModule> modules,
        ILogger<FormulaireConnexionAtelier> log,
        CancellationToken ct)
    {
        var profil = (f.Profil ?? "").Trim().ToUpperInvariant();

        // En cas d'erreur : retour sur la page de connexion de l'atelier avec le message et la saisie (sauf le mot de passe)
        IResult Echec(string message) => Results.LocalRedirect(
            $"~{AdressesSortiesFabrication.ConnexionAtelier}?erreur={Uri.EscapeDataString(message)}" +
            $"&profil={Uri.EscapeDataString(profil)}&societe={Uri.EscapeDataString(f.Societe ?? "")}");

        if (profil == "" || profil.Length > 10) return Echec("Le profil est obligatoire (10 caractères maximum).");
        if (string.IsNullOrEmpty(f.MotDePasse)) return Echec("Le mot de passe est obligatoire.");
        if (!int.TryParse(f.Societe, out var societe) || societe is <= 0 or > 9999) return Echec("Le code société est obligatoire.");

        // 1 à 3. Comme au bureau : profil et mot de passe, profil déclaré (AI00F), société existante et autorisée
        var (erreur, nomSociete) = await EndpointsCompte.VerifierConnexionAsync(profil, f.MotDePasse, societe, authentificateur,
            utilisateurs, societes, droits, log, ct);
        if (erreur is not null || nomSociete is null) return Echec(erreur ?? "Connexion impossible.");

        // 4. Droit du module (programmes PRT000P1 du module : l'un d'eux à « ** » en Total suffit à refuser)
        var module = modules.Single(m => m.Code == SortiesFabricationModule.Code);
        try
        {
            foreach (var programme in module.Programmes)
                if ((await droitsProgrammes.LireAsync(programme, profil, ct)).Total)
                {
                    log.LogWarning("Atelier : profil {Profil} refusé ({Programme} à « ** » dans PRT000P1)", profil, programme);
                    return Echec($"Votre profil n'a pas accès aux sorties de fabrication ({programme}).");
                }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Lecture des droits du profil {Profil} impossible", profil);
            return Echec("Lecture des droits impossible. Réessayez dans quelques instants.");
        }

        // 5. Session de l'atelier (sans déconnexion automatique) et société retenue sur la tablette
        await SessionNetPrint.OuvrirAsync(http, new UtilisateurConnecte(profil, societe, nomSociete, 0), resterConnecte: true, atelier: true);
        http.Response.Cookies.Append(CookieSociete, societe.ToString(), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = http.Request.IsHttps,
            IsEssential = true,
            Expires = DateTimeOffset.UtcNow.AddYears(1),
        });
        log.LogInformation("Atelier : connexion du profil {Profil}, société {Societe}", profil, societe);
        return Results.LocalRedirect("~" + AdressesSortiesFabrication.EcranAtelier);
    }
}

// Champs du formulaire de connexion de l'atelier (noms = attributs « name » de ConnexionAtelier.razor)
public sealed class FormulaireConnexionAtelier
{
    public string? Profil { get; set; }
    public string? MotDePasse { get; set; }
    public string? Societe { get; set; }
}
