using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// Connexion / déconnexion / paramètres : le cookie de session ne peut être posé que par une vraie requête HTTP,
// d'où ces points d'entrée appelés par des formulaires (page /connexion, page /parametres, bouton « Se déconnecter »).
public static class EndpointsCompte
{
    public static IEndpointRouteBuilder MapEndpointsCompte(this IEndpointRouteBuilder app)
    {
        var compte = app.MapGroup("/compte");

        // Le jeton anti-falsification du formulaire est contrôlé automatiquement (UseAntiforgery + [FromForm])
        compte.MapPost("/connexion", ConnexionAsync).AllowAnonymous().RequireRateLimiting(LimiteConnexion.Strategie);

        compte.MapPost("/deconnexion", async (HttpContext http) =>
        {
            await SessionNetPrint.FermerAsync(http);
            // « deconnecte » : la page de connexion l'annonce et, en mode Entra, ne repart pas vers Microsoft (la session
            // Microsoft, toujours ouverte, rouvrirait aussitôt une session NetPrint)
            return Results.LocalRedirect($"~{AuthentificationNetPrint.PageConnexion}?{ParametreDeconnecte}=1");
        }).WithMetadata(new RequireAntiforgeryTokenAttribute());

        // Changement de société / compte général / compte client sans ressaisir le mot de passe
        compte.MapPost("/parametres", ParametresAsync).RequireAuthorization();

        return app;
    }

    // Le formulaire profil / mot de passe du bureau n'existe plus en mode Entra (Microsoft seul) ; l'atelier n'est pas concerné
    public static bool FormulaireAutorise(ModeConnexion mode) => mode != ModeConnexion.Entra;

    // Paramètre de /connexion posé par « Se déconnecter »
    public const string ParametreDeconnecte = "deconnecte";

    // Page /connexion en mode Entra : départ immédiat vers Microsoft, sauf s'il y a un message à afficher (erreur) ou si
    // l'utilisateur vient de se déconnecter (le SSO le reconnecterait aussitôt) : alors le bouton seul
    public static bool DepartMicrosoftImmediat(ModeConnexion mode, string? erreur, bool deconnecte) =>
        mode == ModeConnexion.Entra && string.IsNullOrEmpty(erreur) && !deconnecte;

    private static async Task<IResult> ConnexionAsync(
        HttpContext http,
        [FromForm] FormulaireConnexion f,
        IAuthentificateur authentificateur,
        ControleAcces controle,
        ReglagesEntra reglages,
        ILogger<FormulaireConnexion> log,
        CancellationToken ct)
    {
        var profil = (f.Profil ?? "").Trim().ToUpperInvariant();
        var retour = AdresseRetour.Locale(f.Retour);

        // En cas d'erreur : retour sur la page de connexion avec le message et la saisie (sauf le mot de passe)
        IResult Echec(string message) => Results.LocalRedirect(
            $"~{AuthentificationNetPrint.PageConnexion}?erreur={Uri.EscapeDataString(message)}" +
            $"&profil={Uri.EscapeDataString(profil)}&societe={Uri.EscapeDataString(f.Societe ?? "")}" +
            $"&compte={Uri.EscapeDataString(f.CompteGeneral ?? "")}&retour={Uri.EscapeDataString(retour)}");

        // Mode Entra (Microsoft seul) : le formulaire n'est pas affiché, et un envoi direct est refusé
        if (!FormulaireAutorise(reglages.Mode)) return Echec("La connexion par profil et mot de passe est fermée : utilisez votre compte Microsoft.");
        if (profil == "" || profil.Length > 10) return Echec("Le profil est obligatoire (10 caractères maximum).");
        if (string.IsNullOrEmpty(f.MotDePasse)) return Echec("Le mot de passe est obligatoire.");
        if (!int.TryParse(f.Societe, out var societe) || societe is <= 0 or > 9999) return Echec("Le code société est obligatoire.");
        var compteGeneral = 0;
        if (!string.IsNullOrWhiteSpace(f.CompteGeneral)
            && (!int.TryParse(f.CompteGeneral, out compteGeneral) || compteGeneral is < 0 or > 999999))
            return Echec("Le compte général est invalide.");

        // 1. Profil / mot de passe (jamais journalisé)
        switch (await authentificateur.VerifierAsync(profil, f.MotDePasse, ct))
        {
            case ResultatAuthentification.Refuse:
                log.LogWarning("Échec de connexion du profil {Profil}", profil);
                return Echec("Profil ou mot de passe incorrect.");
            case ResultatAuthentification.Indisponible:
                return Echec("Le serveur IBM i ne répond pas. Réessayez dans quelques instants.");
        }

        // 2 et 3. Profil déclaré (AI00F), société existante et autorisée (PRT000P1 « STEssss ») : communs avec Entra ID
        var (erreur, nomSociete) = await controle.VerifierProfilEtSocieteAsync(profil, societe, ct);
        if (erreur is not null || nomSociete is null) return Echec(erreur ?? "Connexion impossible.");

        // 4. Ouverture de la session
        await SessionNetPrint.OuvrirAsync(http, new UtilisateurConnecte(profil, societe, nomSociete, compteGeneral), f.ResterConnecte);
        log.LogInformation("Connexion du profil {Profil}, société {Societe}", profil, societe);
        return Results.LocalRedirect("~" + retour);
    }

    private static async Task<IResult> ParametresAsync(
        HttpContext http,
        [FromForm] FormulaireParametres f,
        ISocietes societes,
        IDroitsSocietes droits,
        ConnexionEntraService connexionEntra,
        ILogger<FormulaireParametres> log,
        CancellationToken ct)
    {
        var actuel = http.User.Utilisateur();
        var retour = AdresseRetour.Locale(f.Retour);
        if (retour.StartsWith(PageParametres, StringComparison.OrdinalIgnoreCase)) retour = "/";

        IResult Echec(string message) => Results.LocalRedirect(
            $"~{PageParametres}?erreur={Uri.EscapeDataString(message)}" +
            $"&societe={Uri.EscapeDataString(f.Societe ?? "")}&compteGeneral={Uri.EscapeDataString(f.CompteGeneral ?? "")}" +
            $"&compteClient={Uri.EscapeDataString(f.CompteClient ?? "")}&retour={Uri.EscapeDataString(retour)}");

        if (!int.TryParse(f.Societe, out var societe) || societe is <= 0 or > 9999) return Echec("Le code société est obligatoire.");
        var compteGeneral = 0;
        if (!string.IsNullOrWhiteSpace(f.CompteGeneral)
            && (!int.TryParse(f.CompteGeneral, out compteGeneral) || compteGeneral is < 0 or > 999999))
            return Echec("Le compte général est invalide.");
        var compteClient = 0;
        if (!string.IsNullOrWhiteSpace(f.CompteClient)
            && (!int.TryParse(f.CompteClient, out compteClient) || compteClient is < 0 or > 9999999))
            return Echec("Le compte client est invalide.");

        var authentification = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var resterConnecte = authentification.Properties?.IsPersistent ?? false;

        // Session ouverte par Microsoft Entra ID : la nouvelle société est recontrôlée par les correspondances, et le profil
        // peut changer avec elle (ligne de la société, sinon ligne « toutes ») ; la session garde l'identité Microsoft
        if (http.User.IdentiteEntraSession() is { } entra)
        {
            (string? Erreur, UtilisateurConnecte? Utilisateur) resultat;
            try
            {
                resultat = await connexionEntra.OuvrirAsync(entra, societe, ct);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Changement de société Entra : lecture des correspondances impossible");
                return Echec("Lecture des correspondances Microsoft impossible. Réessayez dans quelques instants.");
            }
            if (resultat.Erreur is not null || resultat.Utilisateur is null) return Echec(resultat.Erreur ?? "Changement de société impossible.");
            var u = resultat.Utilisateur with { CompteGeneral = compteGeneral, CompteClient = compteClient };
            await SessionNetPrint.OuvrirAsync(http, u, resterConnecte, entra: entra);
            EndpointsEntra.RetenirSociete(http, societe);
            log.LogInformation("Entra : profil {Ancien} → {Profil}, société {Ancienne} → {Societe}, compte général {CompteGeneral}, compte client {CompteClient}",
                actuel.Profil, u.Profil, actuel.Societe, societe, compteGeneral, compteClient);
            return Results.LocalRedirect("~" + (societe == actuel.Societe ? retour : "/"));
        }

        // La société doit exister (AA0007) et le profil y avoir droit (PRT000P1 « STEssss », comme à la connexion).
        // À faire : contrôler que le compte client existe dans la société.
        string? nomSociete;
        bool autorise;
        try
        {
            nomSociete = await societes.LireNomAsync(societe, ct);
            autorise = nomSociete is not null && await droits.ProfilAutoriseAsync(societe, actuel.Profil, ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Lecture de la société {Societe} impossible", societe);
            return Echec("Lecture de la société impossible. Réessayez dans quelques instants.");
        }
        if (nomSociete is null) return Echec($"La société {societe} n'existe pas.");
        if (!autorise)
        {
            log.LogWarning("Société {Societe} refusée au profil {Profil} (STE à « ** » dans PRT000P1)", societe, actuel.Profil);
            return Echec($"Votre profil n'est pas autorisé sur la société {societe}.");
        }

        // Nouvelle session pour le même profil, en gardant le choix « Rester connecté »
        await SessionNetPrint.OuvrirAsync(http,
            new UtilisateurConnecte(actuel.Profil, societe, nomSociete, compteGeneral, compteClient), resterConnecte);
        log.LogInformation("Profil {Profil} : société {Ancienne} → {Societe}, compte général {CompteGeneral}, compte client {CompteClient}",
            actuel.Profil, actuel.Societe, societe, compteGeneral, compteClient);

        // Changement de société : les écrans de l'ancienne société n'ont plus de sens, retour à l'accueil
        return Results.LocalRedirect("~" + (societe == actuel.Societe ? retour : "/"));
    }

    public const string PageParametres = "/parametres";
}

// Champs du formulaire de connexion (noms = attributs « name » de Connexion.razor).
// Tout en texte pour pouvoir renvoyer un message clair si la saisie est invalide.
public sealed class FormulaireConnexion
{
    public string? Profil { get; set; }
    public string? MotDePasse { get; set; }
    public string? Societe { get; set; }
    public string? CompteGeneral { get; set; }
    public bool ResterConnecte { get; set; }
    public string? Retour { get; set; }
}

// Champs du formulaire de la page Paramètres (noms = attributs « name » de Parametres.razor)
public sealed class FormulaireParametres
{
    public string? Societe { get; set; }
    public string? CompteGeneral { get; set; }
    public string? CompteClient { get; set; }
    public string? Retour { get; set; }
}
