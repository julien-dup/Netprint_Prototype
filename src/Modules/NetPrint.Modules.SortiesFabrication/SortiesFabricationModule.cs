using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.SortiesFabrication.Donnees;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.SortiesFabrication;

// Branchement du module dans NetPrint.Web : builder.Services.AddModuleSortiesFabrication(); app.MapModuleSortiesFabrication();
// Module à part dans le domaine Fabrication (décision de Julien du 03/12/2026). Programme PRT000P1 : DOS600 (le programme
// 5250 des sorties de fabrication) : à « ** » en Total, le module est masqué et refusé, y compris sur la tablette.
// Lots : SF0 socle (tablette, API) ; SF1 saisie (types 1 et 2).
public static class SortiesFabricationModule
{
    public const string Code = "FABRICATION-SORTIES";

    public static IServiceCollection AddModuleSortiesFabrication(this IServiceCollection services)
    {
        services.AddSingleton(new DescriptionModule(
            Code: Code,
            Nom: "Sorties de fabrication",
            Url: AdressesSortiesFabrication.EcranPc,
            Icone: "scan-barcode",
            Ordre: 2,
            Domaine: DomainesModule.Fabrication,
            Assemblage: typeof(SortiesFabricationModule).Assembly,
            Description: "Production sortie d'un OF : quantités, dépôts, emplacements ; saisie aussi sur la tablette de l'atelier",
            Programme: "DOS600"));

        services.AddScoped<SortiesFabricationDb2>();
        services.AddScoped<ISortiesFabrication, SortiesFabricationService>();   // DOS600, WinDev SortiesFabrication (lot SF1)
        return services;
    }

    // API du module, appelée par la tablette (client WebAssembly). Session exigée (401 sinon) ; module interdit au profil :
    // 403 (AdressesProtegeesWeb). Seules adresses d'API ouvertes à une session d'atelier (RestrictionAtelier).
    // Refus métier (OF absent, soldé, modifié entre-temps…) : 400 avec le message en texte.
    public static IEndpointRouteBuilder MapModuleSortiesFabrication(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(AdressesSortiesFabrication.Api).RequireAuthorization();

        api.MapGet("/session", (ISortiesFabrication s, CancellationToken ct) => s.SessionAsync(ct));

        // OF à saisir : n° et clé en paramètres de requête (pas dans le chemin : l'adresse n'est jamais ouverte dans le navigateur)
        api.MapGet("/of", (int numero, string cle, bool? avecSoldes, ISortiesFabrication s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.ChargerAsync(numero, cle, avecSoldes ?? false, ct))));

        // Recherche d'OF : critères (RechercheOfs) en paramètres de requête, tous facultatifs
        api.MapGet("/ofs", (int? numero, int? compteGeneral, int? compteClient, string? client, string? article, int? type, bool? avecSoldes, ISortiesFabrication s,
                CancellationToken ct) =>
            s.RechercherOfsAsync(new RechercheOfs
            {
                Numero = numero, CompteGeneral = compteGeneral, CompteClient = compteClient, Client = client ?? "", Article = article ?? "", Type = type ?? 0, AvecSoldes = avecSoldes ?? false,
            }, ct));

        api.MapPost("/saisie", (SaisieSorties saisie, ISortiesFabrication s, CancellationToken ct) =>
            Repondre(async () => Results.Ok(await s.EnregistrerAsync(saisie, ct))));

        return app;
    }

    private static async Task<IResult> Repondre(Func<Task<IResult>> traitement)
    {
        try
        {
            return await traitement();
        }
        catch (SortieRefuseeException ex)
        {
            return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
