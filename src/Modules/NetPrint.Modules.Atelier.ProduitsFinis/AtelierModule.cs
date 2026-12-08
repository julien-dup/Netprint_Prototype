using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.ProduitsFinis;

// Branchement du module dans NetPrint.Web : builder.Services.AddModuleAtelier(); app.MapModuleAtelier();
// Tablette « Produits finis » (reprise de ProduitsFinisPPG, décisions de Julien du 07/12/2026). Pas de DescriptionModule :
// le module n'a pas d'écran au bureau ni de programme PRT000P1 ; l'accès est réglé par la connexion de l'atelier
// (USERS_TAB) et les droits AUTO_*, contrôlés par le service.
public static class AtelierModule
{
    public static IServiceCollection AddModuleAtelier(this IServiceCollection services)
    {
        services.AddScoped<AtelierDb2>();
        services.AddScoped<IAtelier, AtelierService>();
        services.AddScoped<IComptesAtelier, ComptesAtelier>();
        return services;
    }

    // API du module, appelée par la tablette (client WebAssembly). Session d'atelier exigée : 401 sans session, 403 pour une
    // session du bureau ou un droit refusé ; refus métier : 400 avec RefusApi (message et SSCC en cause).
    public static IEndpointRouteBuilder MapModuleAtelier(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(AdressesAtelier.Api).RequireAuthorization();
        api.AddEndpointFilter(async (contexte, suite) =>
            contexte.HttpContext.User.EstPosteAtelier()
                ? await suite(contexte)
                : (object?)Results.Text("Réservé aux tablettes de l'atelier.", "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden));

        api.MapGet("/session", (IAtelier s, CancellationToken ct) => Repondre(async () => Results.Ok(await s.SessionAsync(ct))));

        // SSCC en paramètre de requête (l'adresse n'est jamais ouverte dans le navigateur)
        api.MapGet("/unite", (string? sscc, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.FicheUniteAsync(sscc ?? "", ct))));

        api.MapPost("/controle", (ControleUnites controle, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.ControlerAsync(controle, ct))));

        api.MapPost("/declaration", (DeclarationFabrication declaration, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.DeclarerFabricationAsync(declaration, ct))));

        api.MapGet("/reference", (string? article, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.StockReferenceAsync(article ?? "", ct))));

        api.MapGet("/emplacement", (string? code, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.ContenuEmplacementAsync(code ?? "", ct))));

        api.MapPost("/etiquette", (ReeditionEtiquette demande, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.ReediterEtiquetteAsync(demande.Sscc, ct))));

        // Lot T3 : rangement et transferts
        api.MapGet("/stock/emplacement", (string? code, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.EmplacementAsync(code ?? "", ct))));
        api.MapGet("/stock/depots", (IAtelier s, CancellationToken ct) => Repondre(async () => Results.Ok(await s.DepotsAsync(ct))));
        api.MapGet("/stock/of", (string? of, string? article, string? indice, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.ArticlesOfAsync(of ?? "", article ?? "", indice ?? "", ct))));
        api.MapPost("/stock/stockage", (MouvementEmplacement m, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.StockerAsync(m, ct))));
        api.MapPost("/stock/rangement", (MouvementEmplacement m, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.TransfererEmplacementAsync(m, ct))));
        api.MapPost("/stock/transfert-detail", (TransfertDepotDetail t, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.TransfererDepotDetailAsync(t, ct))));
        api.MapPost("/stock/transfert-global", (TransfertDepotGlobal t, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.TransfererDepotGlobalAsync(t, ct))));
        api.MapPost("/stock/entree-simple", (EntreeSimple e, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.EntreeSimpleAsync(e, ct))));

        // Lot T6 : expédition
        api.MapGet("/prebl/{numero:int}", (int numero, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.PreBlAsync(numero, ct))));
        api.MapPost("/prebl/pointage", (PointagePreBl p, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.PointerPreBlAsync(p, ct))));
        api.MapPost("/prebl/depointage", (PointagePreBl p, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.DepointerPreBlAsync(p, ct))));
        api.MapPost("/prebl/picking", (PickingPreBl p, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.PickingPreBlAsync(p, ct))));
        api.MapPost("/prebl/chargement", (ChargementPreBl c, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.ChargerPreBlAsync(c, ct))));
        api.MapPost("/prebl/fiche", (FicheExpedition f, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.EditerFicheExpeditionAsync(f, ct))));

        // Lot T5 : palettes
        api.MapPost("/palettes/fusion", (FusionPalettes f, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.FusionnerPalettesAsync(f, ct))));
        api.MapPost("/palettes/groupee", (IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.CreerPaletteGroupeeAsync(ct))));
        api.MapPost("/palettes/grouper", (Groupage g, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.GrouperAsync(g, ct))));
        api.MapPost("/palettes/degrouper", (Groupage g, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.DegrouperAsync(g, ct))));
        api.MapPost("/palettes/prelevement", (Prelevement p, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.PreleverAsync(p, ct))));

        // Lot T4 : Kimmel
        api.MapGet("/kimmel/transit", (IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.EmplacementsTransitAsync(ct))));
        api.MapPost("/kimmel/envoi", (MouvementEmplacement m, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.EnvoyerKimmelAsync(m, ct))));
        api.MapPost("/kimmel/reception", (ReceptionKimmel r, IAtelier s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.RecevoirKimmelAsync(r, ct))));

        return app;
    }

    private static async Task<IResult> Repondre(Func<Task<IResult>> traitement)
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
