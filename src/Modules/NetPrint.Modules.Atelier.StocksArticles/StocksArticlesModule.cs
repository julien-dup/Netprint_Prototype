using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.StocksArticles.Donnees;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;
using NetPrint.Modules.Atelier.StocksArticles.Versions.Pet;
using NetPrint.Modules.Atelier.Services;
using static NetPrint.Modules.Atelier.AtelierModule;

namespace NetPrint.Modules.Atelier.StocksArticles;

// Famille « Stocks articles » de la tablette (reprise de StocksArticles, 08/12/2026 ; analyse
// docs/atelier/stocks-articles/analyse.md). Branchement dans NetPrint.Web, après le socle (AtelierModule) :
// builder.Services.AddFamilleStocksArticles(); app.MapFamilleStocksArticles();
// Versions de la famille : STOCKSARTICLES (PRINTOR, société 8) et PET « Stocks articles PETREL » (société 31, lot PET1).
public static class StocksArticlesModule
{
    public static IServiceCollection AddFamilleStocksArticles(this IServiceCollection services)
    {
        services.AddScoped<StocksArticlesDb2>();
        services.AddScoped<IStocksArticles, StocksArticlesService>();
        services.AddVersionAtelier(VersionsStocksArticles.StocksArticles, StocksArticlesDb2.ColonnesDroits);
        services.AddOperationAtelier<IParticularitesStocks, ParticularitesStocksArticles>();

        // Version PET « Stocks articles PETREL » : mêmes droits ; ses particularités remplacent celles de la famille
        services.AddVersionAtelier(VersionsStocksArticles.Petrel, StocksArticlesDb2.ColonnesDroits);
        services.AddKeyedScoped<IParticularitesStocks, ParticularitesPet>(VersionsStocksArticles.Petrel.Code);
        return services;
    }

    // API de la famille (/api/atelier/stocks-articles/…), réservée aux sessions dont la version appartient à la famille ;
    // les fonctions arrivent avec les lots SA1 (consultations), SA2 (déclaration de fabrication), SA3 (mises en stock et transferts), SA4 (prépa), SA5 (conditionnement), SA6 (sortie destruction, inventaire)
    public static IEndpointRouteBuilder MapFamilleStocksArticles(this IEndpointRouteBuilder app)
    {
        var api = app.MapApiAtelier().MapGroup("/stocks-articles").ExigerFamille(VersionsStocksArticles.Famille);

        // Lot SA1 : consultations (SSCC en paramètre de requête : l'adresse n'est jamais ouverte dans le navigateur)
        api.MapGet("/unite", (string? sscc, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.FicheUniteAsync(sscc ?? "", ct))));
        api.MapPost("/etiquette", (ReeditionEtiquette demande, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ReediterEtiquetteAsync(demande.Sscc, ct))));
        api.MapGet("/emplacement", (string? code, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ContenuEmplacementAsync(code ?? "", ct))));

        // Lot SA2 : déclaration de fabrication
        api.MapGet("/declaration/contexte", (IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ContexteDeclarationAsync(ct))));
        api.MapPost("/declaration/controle", (ControleDeclaration controle, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerDeclarationAsync(controle, ct))));
        api.MapPost("/declaration", (DeclarationStocks declaration, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.DeclarerFabricationAsync(declaration, ct))));

        // Lot SA3 : mises en stock et transferts (fonctions 2, 4, 5 : type dans la demande ; fonction 6)
        api.MapPost("/mouvement/controle", (ControleMouvement controle, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerMouvementAsync(controle, ct))));
        api.MapPost("/mouvement", (MouvementStocks mouvement, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ValiderMouvementAsync(mouvement, ct))));
        api.MapGet("/emplacement/unites", (string? code, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.UnitesEmplacementAsync(code ?? "", ct))));
        api.MapPost("/transfert-emplacement", (TransfertEmplacementStocks transfert, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.TransfererEmplacementAsync(transfert, ct))));

        // Lot SA4 : sortie de stock - prépa
        api.MapGet("/opr", (int? numero, string? article, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.OprAsync(numero ?? 0, article ?? "", ct))));
        api.MapGet("/opr/stock", (string? article, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.StockArticleAsync(article ?? "", ct))));
        api.MapPost("/opr/controle", (ControlePrepa controle, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerPrepaAsync(controle, ct))));
        api.MapPost("/opr/prepa", (PrepaStocks prepa, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PreparerAsync(prepa, ct))));

        // Lot SA5 : conditionnement
        api.MapGet("/cartons", (int? opr, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ConditionnementAsync(opr ?? 0, ct))));
        api.MapGet("/carton", (string? code, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ContenuCartonAsync(code ?? "", ct))));
        api.MapPost("/carton/nouveau", (NouveauCarton c, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.NouveauCartonAsync(c.Opr, c.Matiere, ct))));
        // Lot PET2 (StocksArticles PETREL) : types de carton, poids proposé à la clôture
        api.MapGet("/cartons/types", (IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.TypesCartonAsync(ct))));
        api.MapGet("/carton/poids", (int? opr, int? carton, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PoidsCartonAsync(new CartonOpr(opr ?? 0, carton ?? 0), ct))));
        // Lot PET3 (StocksArticles PETREL) : clôture de l'OPR
        api.MapPost("/opr/cloture", (ClotureOpr c, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.CloturerOprAsync(c, ct))));
        api.MapPost("/carton/controle", (UnitesCarton u, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerCartonAsync(u, ct))));
        api.MapPost("/carton/ajout", (UnitesCarton u, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.AjouterUnitesAsync(u, ct))));
        api.MapPost("/carton/retrait", (UnitesCarton u, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.RetirerUnitesAsync(u, ct))));
        api.MapPost("/carton/suppression", (CartonOpr c, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.SupprimerCartonAsync(c, ct))));
        api.MapPost("/carton/cloture", (ClotureCarton c, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.CloturerCartonAsync(c, ct))));
        api.MapPost("/carton/ouverture", (CartonOpr c, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.OuvrirCartonAsync(c, ct))));
        api.MapPost("/carton/etiquette", (CartonOpr c, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.EditerEtiquetteCartonAsync(c, ct))));

        // Lot SA6 : sortie destruction
        api.MapPost("/sortie/controle", (SortieStocks sortie, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerSortieAsync(sortie, ct))));
        api.MapPost("/sortie", (SortieStocks sortie, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.SortirAsync(sortie, ct))));
        api.MapGet("/inventaire", (int? numero, string? emplacement, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerInventaireAsync(numero ?? 0, emplacement ?? "", ct))));
        api.MapPost("/inventaire/pointage", (PointageInventaire pointage, IStocksArticles s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PointerAsync(pointage, ct))));
        return app;
    }
}
