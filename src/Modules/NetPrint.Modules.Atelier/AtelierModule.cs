using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier;

// Socle de la tablette d'atelier, commun aux six versions de tablette SSCC (docs/atelier/conception-tablettes-sscc.md).
// Branchement dans NetPrint.Web : builder.Services.AddModuleAtelier() puis l'ajout de chaque famille
// (AddFamilleProduitsFinis…) ; app.UseVersionAtelier() après l'authentification ; app.MapModuleAtelier() puis chaque famille.
// Pas de DescriptionModule : la tablette n'a pas d'écran au bureau ni de programme PRT000P1 ; l'accès est réglé par la
// connexion de l'atelier (USERS_TAB), les versions de la société et les droits AUTO_*, contrôlés par le serveur.
public static class AtelierModule
{
    public static IServiceCollection AddModuleAtelier(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<AtelierDb2>(sp => new AtelierDb2(
            sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AtelierDb2>>(),
            sp.GetRequiredService<VersionsDeclarees>()));
        services.AddSingleton<VersionsDeclarees>();
        services.AddScoped<IVersionCourante, VersionCourante>();
        services.AddScoped<IComptesAtelier, ComptesAtelier>();
        services.AddScoped<AtelierService>();
        services.AddScoped<IAtelier>(sp => sp.GetRequiredService<AtelierService>());
        return services;
    }

    // Déclaration d'une version par sa famille : la version (menu, fonctions) et ses colonnes AUTO_* de USERS_TAB
    public static IServiceCollection AddVersionAtelier(this IServiceCollection services, VersionAtelier version,
        IReadOnlyDictionary<string, string> colonnesDroits)
    {
        services.AddSingleton(new VersionDeclaree(version, colonnesDroits));
        return services;
    }

    // Version de la session lue en tête des appels à l'API de la tablette, pour que les opérations remplaçables
    // (AddOperationAtelier) trouvent l'implémentation de la version sans attendre une lecture en base
    public static IApplicationBuilder UseVersionAtelier(this IApplicationBuilder app) =>
        app.Use(async (http, suite) =>
        {
            if (http.User.EstPosteAtelier() && http.Request.Path.StartsWithSegments(AdressesAtelier.Api))
                await http.RequestServices.GetRequiredService<IVersionCourante>().LireAsync(http.RequestAborted);
            await suite(http);
        });

    // API du socle : session de la tablette (bandeau, menu, choix de l'application) et fonctions communes aux versions
    public static IEndpointRouteBuilder MapModuleAtelier(this IEndpointRouteBuilder app)
    {
        var api = app.MapApiAtelier();
        api.MapGet("/session", (IAtelier s, CancellationToken ct) => RepondreAtelier(async () => Results.Ok(await s.SessionAsync(ct))));
        // Fonctions communes aux versions (lot SA1) : consultation d'une référence, image d'un article (404 sans image)
        api.MapGet("/reference", (string? article, IAtelier s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.StockReferenceAsync(article ?? "", ct))));
        api.MapGet("/article/image", (string? article, AtelierService s, CancellationToken ct) =>
            RepondreAtelier(async () => await s.ImageArticleAsync(article ?? "", ct) is { } image
                ? Results.File(image, "image/jpeg")
                : Results.NotFound()));
        // Lot SA2 : dépôts proposés à la tablette, articles d'un OF (mêmes adresses que la famille Produits finis avant)
        api.MapGet("/stock/depots", (IAtelier s, CancellationToken ct) => RepondreAtelier(async () => Results.Ok(await s.DepotsAsync(ct))));
        api.MapGet("/stock/of", (string? of, string? article, string? indice, IAtelier s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ArticlesOfAsync(of ?? "", article ?? "", indice ?? "", ct))));
        // Lot SA3 : emplacement (même adresse que la famille Produits finis avant)
        api.MapGet("/stock/emplacement", (string? code, IAtelier s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.EmplacementAsync(code ?? "", ct))));
        return app;
    }

    // Groupe de l'API de la tablette (socle et familles). Session d'atelier exigée : 401 sans session, 403 pour une session
    // du bureau ou un droit refusé ; refus métier : 400 avec RefusApi (message et SSCC en cause).
    public static RouteGroupBuilder MapApiAtelier(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(AdressesAtelier.Api).RequireAuthorization();
        api.AddEndpointFilter(async (contexte, suite) =>
            contexte.HttpContext.User.EstPosteAtelier()
                ? await suite(contexte)
                : (object?)Results.Text("Réservé aux tablettes de l'atelier.", "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden));
        return api;
    }

    // Fonctions d'une famille : seulement si la version de la session appartient à cette famille (une session sans version
    // ouverte, ou d'une autre famille, reçoit 403)
    public static RouteGroupBuilder ExigerFamille(this RouteGroupBuilder groupe, string famille)
    {
        groupe.AddEndpointFilter(async (contexte, suite) =>
        {
            var version = await contexte.HttpContext.RequestServices.GetRequiredService<IVersionCourante>()
                .LireAsync(contexte.HttpContext.RequestAborted);
            return version?.Famille == famille
                ? await suite(contexte)
                : Results.Text("Cette fonction n'appartient pas à l'application de tablette de la session.",
                    "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
        });
        return groupe;
    }

    // API propre à une version (écrans que seule cette version a, sous /api/atelier/<famille>/<version>/…) : seulement si la
    // version de la session est celle-là (une autre version de la même famille reçoit 403, conception § 6.4)
    public static RouteGroupBuilder ExigerVersion(this RouteGroupBuilder groupe, string code)
    {
        groupe.AddEndpointFilter(async (contexte, suite) =>
        {
            var version = await contexte.HttpContext.RequestServices.GetRequiredService<IVersionCourante>()
                .LireAsync(contexte.HttpContext.RequestAborted);
            return string.Equals(version?.Code, code, StringComparison.OrdinalIgnoreCase)
                ? await suite(contexte)
                : Results.Text("Cette fonction n'appartient pas à l'application de tablette de la session.",
                    "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
        });
        return groupe;
    }

    // Réponse d'un appel à l'API : refus métier → 400 (RefusApi), accès refusé → 403 (texte)
    public static async Task<IResult> RepondreAtelier(Func<Task<IResult>> traitement)
    {
        try
        {
            return await traitement();
        }
        catch (RefusAtelierException ex)
        {
            return Results.Json(new RefusApi(ex.Message, ex.Sscc), statusCode: StatusCodes.Status400BadRequest);
        }
        catch (AccesAtelierRefuseException ex)
        {
            return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
        }
    }
}
