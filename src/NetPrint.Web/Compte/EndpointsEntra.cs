using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// =====================================================================
// Connexion par Microsoft Entra ID (spec 2026-12-04-connexion-entra-id-design, § 5.3) :
//   - GET  /compte/entra?retour=     : départ vers Microsoft (schéma OpenID Connect « Entra ») ; &scope=User.ReadBasic.All
//                                      demande en plus le droit de l'annuaire (écran d'administration) ;
//   - GET  /compte/entra/retour      : identité Microsoft (cookie temporaire « Entra.Externe »), organisation et
//                                      correspondances ; refus → /connexion?erreur ; une société → session ouverte ;
//                                      plusieurs → page /connexion/societe (par la page relais PageSuite) ;
//   - POST /compte/entra/societe     : société choisie, recontrôlée (ConnexionEntraService.OuvrirAsync), session ouverte.
// L'identité vient toujours du cookie Entra.Externe, jamais du formulaire. Rien n'est déclaré en mode IbmI.
// =====================================================================
public static class EndpointsEntra
{
    public const string Depart = "/compte/entra";
    public const string PageChoixSociete = "/connexion/societe";
    // Dernière société ouverte par Microsoft sur ce navigateur (n° seul), proposée au prochain choix
    public const string CookieDerniereSociete = "NetPrint.DerniereSociete";

    private const string MessageExpire = "La connexion Microsoft n'a pas abouti ou a expiré. Recommencez.";
    private const string MessageLecture = "Lecture des correspondances Microsoft impossible. Réessayez dans quelques instants.";

    public static IEndpointRouteBuilder MapEndpointsEntra(this IEndpointRouteBuilder app)
    {
        // Mode IbmI : aucun schéma Microsoft enregistré (ConnexionEntra.AjouterConnexionEntra), donc aucun point d'entrée
        if (!app.ServiceProvider.GetRequiredService<ReglagesEntra>().EntraActif) return app;

        // scope : droit supplémentaire demandé à Microsoft (consentement incrémental de l'annuaire, écran d'administration) ;
        // seul AnnuaireEntra.Droit est accepté, toute autre valeur est ignorée
        app.MapGet(Depart, (HttpContext http, string? retour, string? scope) =>
        {
            var proprietes = new OpenIdConnectChallengeProperties
            {
                RedirectUri = $"{http.Request.PathBase}{Depart}/retour?retour={Uri.EscapeDataString(AdresseRetour.Locale(retour))}",
            };
            if (AnnuaireEntra.DroitsDemandes(scope) is { } droits) proprietes.Scope = [.. droits];
            return Results.Challenge(proprietes, [ConnexionEntra.Schema]);
        }).AllowAnonymous();

        app.MapGet(Depart + "/retour", RetourAsync).AllowAnonymous();

        // Le jeton anti-falsification du formulaire est contrôlé automatiquement (UseAntiforgery + [FromForm])
        app.MapPost(Depart + "/societe", SocieteAsync).AllowAnonymous();

        return app;
    }

    // Identité prouvée par Microsoft (cookie Entra.Externe, 10 minutes) ; null si absente, expirée ou incomplète
    public static async Task<IdentiteEntra?> IdentiteExterneAsync(HttpContext http)
    {
        var resultat = await http.AuthenticateAsync(ConnexionEntra.SchemaExterne);
        return resultat.Succeeded && resultat.Principal is { } p ? IdentiteEntra.Lire(p) : null;
    }

    public static int? DerniereSociete(HttpContext http) =>
        int.TryParse(http.Request.Cookies[CookieDerniereSociete], out var s) && s is > 0 and <= 9999 ? s : null;

    public static void RetenirSociete(HttpContext http, int societe) =>
        http.Response.Cookies.Append(CookieDerniereSociete, societe.ToString(), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = http.Request.IsHttps,
            IsEssential = true,
            Expires = DateTimeOffset.UtcNow.AddYears(1),
        });

    // Refus : l'identité Microsoft temporaire est oubliée, retour à la page de connexion avec le message
    public static async Task<IResult> RefuserAsync(HttpContext http, string message, string retour)
    {
        await http.SignOutAsync(ConnexionEntra.SchemaExterne);
        return Results.LocalRedirect(
            $"~{AuthentificationNetPrint.PageConnexion}?erreur={Uri.EscapeDataString(message)}&retour={Uri.EscapeDataString(retour)}");
    }

    private static async Task<IResult> RetourAsync(
        HttpContext http,
        string? retour,
        ConnexionEntraService service,
        ILogger<ConnexionEntraService> log,
        CancellationToken ct)
    {
        var adresse = AdresseRetour.Locale(retour);
        var id = await IdentiteExterneAsync(http);
        if (id is null) return await RefuserAsync(http, MessageExpire, adresse);

        PreparationConnexionEntra preparation;
        try
        {
            preparation = await service.PreparerAsync(id, DerniereSociete(http), ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Connexion Entra : lecture des correspondances impossible (organisation {Tenant}, utilisateur {Objet})", id.Tenant, id.Objet);
            return await RefuserAsync(http, MessageLecture, adresse);
        }

        switch (preparation)
        {
            case PreparationConnexionEntra.Refus refus:
                log.LogWarning("Connexion Entra refusée (organisation {Tenant}, utilisateur {Objet}) : {Message}", id.Tenant, id.Objet, refus.Message);
                return await RefuserAsync(http, refus.Message, adresse);
            case PreparationConnexionEntra.ChoixSociete { Societes.Count: 1 } choix:
                return await OuvrirSessionAsync(http, id, choix.Societes[0].Societe, adresse, service, log, apresMicrosoft: true, ct);
            default:
                // Par la page relais de notre site, pas par une redirection : arrivée directe depuis Microsoft, le navigateur
                // n'enverrait pas le cookie de session (SameSite=Strict) à la page de choix, et son jeton anti-falsification
                // serait fait pour un anonyme alors que le formulaire, envoyé depuis notre site, arrive avec la session (400).
                // La page voit aussi la session déjà ouverte, et évite le choix s'il est inutile (ChoixSociete.razor).
                return PageSuite(http.Request.PathBase, $"{PageChoixSociete}?retour={Uri.EscapeDataString(adresse)}");
        }
    }

    private static async Task<IResult> SocieteAsync(
        HttpContext http,
        [FromForm] FormulaireSocieteEntra f,
        ConnexionEntraService service,
        ILogger<ConnexionEntraService> log,
        CancellationToken ct)
    {
        var adresse = AdresseRetour.Locale(f.Retour);
        var id = await IdentiteExterneAsync(http);
        if (id is null) return await RefuserAsync(http, MessageExpire, adresse);
        if (!int.TryParse(f.Societe, out var societe) || societe is <= 0 or > 9999)
            return Results.LocalRedirect(
                $"~{PageChoixSociete}?erreur={Uri.EscapeDataString("Choisissez une société.")}&retour={Uri.EscapeDataString(adresse)}");
        return await OuvrirSessionAsync(http, id, societe, adresse, service, log, apresMicrosoft: false, ct);
    }

    // Recontrôle de la société, puis session NetPrint (avec l'identité Microsoft) ; l'identité temporaire est oubliée
    private static async Task<IResult> OuvrirSessionAsync(HttpContext http, IdentiteEntra id, int societe, string retour,
        ConnexionEntraService service, ILogger log, bool apresMicrosoft, CancellationToken ct)
    {
        (string? Erreur, UtilisateurConnecte? Utilisateur) resultat;
        try
        {
            resultat = await service.OuvrirAsync(id, societe, ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Connexion Entra : lecture des correspondances impossible (organisation {Tenant}, utilisateur {Objet})", id.Tenant, id.Objet);
            return await RefuserAsync(http, MessageLecture, retour);
        }
        if (resultat.Erreur is not null || resultat.Utilisateur is not { } u)
        {
            var message = resultat.Erreur ?? "Connexion impossible.";
            log.LogWarning("Connexion Entra refusée (organisation {Tenant}, utilisateur {Objet}, société {Societe}) : {Message}",
                id.Tenant, id.Objet, societe, message);
            return apresMicrosoft
                ? await RefuserAsync(http, message, retour)
                : Results.LocalRedirect($"~{PageChoixSociete}?erreur={Uri.EscapeDataString(message)}&retour={Uri.EscapeDataString(retour)}");
        }

        // Session de travail (sans « Rester connecté ») : la session Microsoft rouvre la suivante sans saisie
        await SessionNetPrint.OuvrirAsync(http, u, resterConnecte: false, entra: id);
        await http.SignOutAsync(ConnexionEntra.SchemaExterne);
        RetenirSociete(http, societe);
        try
        {
            await service.MarquerUtilisationAsync(id, societe, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Connexion Entra : date d'utilisation de la correspondance non enregistrée");
        }
        log.LogInformation("Connexion Entra de {Profil}, société {Societe}", u.Profil, societe);

        // Arrivée directe depuis Microsoft : la chaîne de redirections vient d'un autre site, et le navigateur n'y enverrait pas
        // le cookie de session (SameSite=Strict). Une petite page de notre site relance la navigation, qui le porte alors.
        return apresMicrosoft ? PageSuite(http.Request.PathBase, retour) : Results.LocalRedirect("~" + retour);
    }

    // retour est déjà passé par AdresseRetour.Locale (aucun caractère de contrôle ni blanc) : la page ne peut mener qu'à
    // une adresse de l'application ; contrôlé une seconde fois ici, la page n'ayant pas le garde-fou de LocalRedirect
    private static IResult PageSuite(PathString baseApplication, string retour)
    {
        var a = HtmlEncoder.Default.Encode(baseApplication + AdresseRetour.Locale(retour));
        return Results.Content($"""
            <!doctype html>
            <html lang="fr"><head><meta charset="utf-8"><meta http-equiv="refresh" content="0;url={a}"><title>Connexion · NetPrint</title></head>
            <body><p><a href="{a}">Continuer vers NetPrint</a></p></body></html>
            """, "text/html; charset=utf-8");
    }
}

// Champs du formulaire de la page /connexion/societe (noms = attributs « name » de ChoixSociete.razor)
public sealed class FormulaireSocieteEntra
{
    public string? Societe { get; set; }
    public string? Retour { get; set; }
}
