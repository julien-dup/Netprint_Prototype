using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Routing;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Web.Composants;

namespace NetPrint.Web.Compte;

// =====================================================================
// Adresses protégées côté serveur (décision de Julien du 27/11, voir JetonsAdresses) :
//   1. « /api/j/<jeton> » (PDF, fichiers) : jeton déchiffré et contrôlé (société et profil de la session), puis la requête
//      continue sur l'adresse claire de l'API ; jeton invalide ou d'un autre utilisateur : 404.
//   2. Adresse claire d'un écran ou d'une API à identifiant (gabarit avec paramètre, en GET) :
//      - venue de NetPrint (lien ouvert dans un nouvel onglet, clic du milieu, retour de connexion : Sec-Fetch-Site
//        « same-origin ») : redirigée vers son jeton ;
//      - tapée dans la barre d'adresse, favori, lien collé ou venu d'ailleurs (« none », « cross-site »…) : refusée.
//   3. API d'un module dont un programme PRT000P1 est interdit au profil (option Total à « ** ») ou dont le droit d'accès
//      est refusé (ModulesAutorises) : 403.
//   La navigation interne de Blazor ne passe pas par ici : MainLayout la convertit en jeton (et refuse les écrans d'un
//   module interdit).
// =====================================================================
public static class AdressesProtegeesWeb
{
    private const string CleJetonValide = "NetPrint.AdresseProtegee";

    // Program.cs, après UseAuthentication : remplace l'UseRouting implicite (la réécriture de l'API doit précéder le routage)
    public static WebApplication UseAdressesProtegees(this WebApplication app)
    {
        app.Use(async (http, suite) =>
        {
            var chemin = (http.Request.Path.Value ?? "").TrimStart('/');
            if (chemin.StartsWith(JetonsAdresses.PrefixeApi, StringComparison.OrdinalIgnoreCase))
            {
                var jetons = http.RequestServices.GetRequiredService<JetonsAdresses>();
                var u = http.User.Utilisateur();
                if (!u.EstConnecte || jetons.Clair(u, chemin) is not { } clair || JetonsAdresses.EstProtegee(clair))
                {
                    http.Response.StatusCode = StatusCodes.Status404NotFound;
                    await http.Response.WriteAsync("Lien non valide, ou ouvert par un autre utilisateur ou dans une autre société.");
                    return;
                }
                http.Request.Path = "/" + clair;
                http.Items[CleJetonValide] = true;
            }
            await suite(http);
        });

        app.UseRouting();

        app.Use(async (http, suite) =>
        {
            if (AProteger(http) is { } api)
            {
                var u = http.User.Utilisateur();
                if (VenueDeNetPrint(http.Request) && u.EstConnecte)
                {
                    var jetons = http.RequestServices.GetRequiredService<JetonsAdresses>();
                    var claire = (http.Request.Path.Value ?? "").TrimStart('/') + http.Request.QueryString.Value;
                    http.Response.Redirect(http.Request.PathBase + "/" + jetons.Proteger(u, claire));
                    return;
                }
                if (u.EstConnecte || api)
                {
                    http.Response.StatusCode = StatusCodes.Status403Forbidden;
                    http.Response.ContentType = "text/plain; charset=utf-8";
                    await http.Response.WriteAsync("Adresse non autorisée : ouvrez ce document depuis NetPrint.");
                    return;
                }
                // Session absente : la connexion reprend la main (retour sur cette adresse, alors venue de NetPrint)
            }
            if (await RefuserModuleInterditAsync(http)) return;
            await suite(http);
        });
        return app;
    }

    // API d'un module interdit au profil : réponse 403 écrite et vrai ; sinon faux (la requête continue)
    internal static async Task<bool> RefuserModuleInterditAsync(HttpContext http)
    {
        if (await ModuleInterditAsync(http) is not { } module) return false;
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        http.Response.ContentType = "text/plain; charset=utf-8";
        await http.Response.WriteAsync(module.DroitAcces != ""
            ? $"Vous n'avez pas accès au module « {module.Nom} »."
            : $"Votre profil n'a pas accès au module « {module.Nom} » ({module.Programme}, PRT000P1).");
        return true;
    }

    // API d'un module interdit au profil (programme PRT000P1 à « ** » en Total, ou droit d'accès refusé) : le module, sinon null
    private static async Task<DescriptionModule?> ModuleInterditAsync(HttpContext http)
    {
        var chemin = (http.Request.Path.Value ?? "").TrimStart('/');
        if (!chemin.StartsWith("api/", StringComparison.OrdinalIgnoreCase) || !http.User.Utilisateur().EstConnecte) return null;
        var modules = http.RequestServices.GetServices<DescriptionModule>();
        if (DescriptionModule.DeLAdresse(modules, chemin["api/".Length..]) is not { } module || (module.Programmes.Count == 0 && module.DroitAcces == "")) return null;
        var autorises = await http.RequestServices.GetRequiredService<ModulesAutorises>().LireAsync();
        return autorises.Contains(module) ? null : module;
    }

    // Écran ou API à identifiant demandé en clair : null si l'adresse n'est pas à protéger ; sinon vrai pour une API
    private static bool? AProteger(HttpContext http)
    {
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)) return null;
        if (http.Items.ContainsKey(CleJetonValide)) return null;
        if (http.GetEndpoint() is not RouteEndpoint e || e.RoutePattern.Parameters.Count == 0) return null;
        var gabarit = (e.RoutePattern.RawText ?? "").TrimStart('/');
        if (gabarit.StartsWith(JetonsAdresses.PrefixeEcran, StringComparison.OrdinalIgnoreCase)) return null;   // PageJeton
        if (gabarit.StartsWith("api/", StringComparison.OrdinalIgnoreCase)) return true;
        return e.Metadata.GetMetadata<ComponentTypeMetadata>() is not null ? false : null;
    }

    // Navigation déclenchée depuis une page de NetPrint (même origine). Navigateurs sans Sec-Fetch-Site : le Referer.
    private static bool VenueDeNetPrint(HttpRequest r)
    {
        var site = r.Headers["Sec-Fetch-Site"].ToString();
        if (site != "") return site == "same-origin";
        return Uri.TryCreate(r.Headers.Referer.ToString(), UriKind.Absolute, out var referent)
               && string.Equals(referent.Authority, r.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
