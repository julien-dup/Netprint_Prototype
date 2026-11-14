using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Production;

// Branchement du module dans NetPrint.Web : builder.Services.AddModuleProduction();
// Écrans : dossiers de fabrication (types 1 et 2 de AB001, lot P1 en lecture) ; services : initialisation de la production
// demandée par la vente (IInitialisationProduction), OF d'une commande pour les liens croisés (IDossiersFabrication).
public static class ProductionModule
{
    public static IServiceCollection AddModuleProduction(this IServiceCollection services)
    {
        services.AddSingleton(new DescriptionModule(
            Code: "PRODUCTION-DOSSIERS",
            Nom: "Dossiers de fabrication",
            Url: "/production/dossiers",
            Icone: "factory",
            Ordre: 1,
            Domaine: DomainesModule.Fabrication,
            Assemblage: typeof(ProductionModule).Assembly,
            Description: "OF et commandes simples : liste, fiche du dossier et de ses chapitres, articles à fabriquer"));

        services.AddScoped<ConsultationDossiersDb2>();
        services.AddScoped<ChapitresDossierDb2>();
        services.AddScoped<SaisieEnteteDossierDb2>();
        services.AddScoped<ISaisieEnteteDossier, SaisieEnteteDossierService>();    // DOS500 option 02 (lot P2a)
        services.AddScoped<OuvertureOfDb2>();
        services.AddScoped<IOuvertureOf, OuvertureOfService>();                    // DOS500 origine L (lots P2b, P2c)
        services.AddScoped<CopieDossierDb2>();
        services.AddScoped<ICopieDossier, CopieDossierService>();                  // DOS500 options 03 et RN (lot P2d)
        services.AddScoped<CreationDepuisDevisDb2>();
        services.AddScoped<ICreationDepuisDevis, CreationDepuisDevisService>();    // DOS500 création, origine D (lot P2e)
        services.AddScoped<ElementsDossierDb2>();
        services.AddScoped<IElementsDossier, ElementsDossierService>();            // DOS520 (lot P3a)
        services.AddScoped<TexteLibreDossierDb2>();
        services.AddScoped<ITexteLibreDossier, TexteLibreDossierService>();        // DOS596 (lot P4a)
        services.AddScoped<DonneesFabricationDb2>();
        services.AddScoped<IDonneesFabrication, DonneesFabricationService>();      // DOS570 (lot P4b)
        services.AddScoped<MatieresDossierDb2>();
        services.AddScoped<IMatieresDossier, MatieresDossierService>();            // DOS530 (lot P4c)
        services.AddScoped<TexteTechniqueDossierDb2>();
        services.AddScoped<ITexteTechniqueDossier, TexteTechniqueDossierService>(); // DOS560 (lot P4d)
        services.AddScoped<ReservationsDossierDb2>();
        services.AddScoped<IReservationsDossier, ReservationsDossierService>();    // réservations de stock (ReservationsStocks, lot P6d)
        services.AddScoped<ArticlesAFabriquerDb2>();
        services.AddScoped<IArticlesAFabriquer, ArticlesAFabriquerService>();       // articles à fabriquer d'un OF (DOS591, lot P6b)
        services.AddScoped<RepartitionDossierDb2>();
        services.AddScoped<IRepartitionDossier, RepartitionDossierService>();       // répartition des articles par planche (DOSREP, lot P6c)
        services.AddScoped<OutilsElementDb2>();
        services.AddScoped<IOutilsElement, OutilsElementService>();                // outil, forme de découpe, PDF (lot P3d)
        services.AddScoped<IConsultationDossiers, ConsultationDossiersService>();   // DOS500S, DOS510, HistoriqueDossiers (lot P1)
        services.AddScoped<IDossiersFabrication, DossiersFabricationService>();     // OF d'une commande (liens croisés)
        services.AddScoped<IRechercheModule, RechercheProduction>();                 // recherche unique : n° de dossier
        services.AddScoped<Ecrans.Dossiers.EtatListeDossiers>();                     // critères et liste conservés pendant la session
        services.AddScoped<DemandesOfDb2>();
        services.AddScoped<ReferencesProductionDb2>();
        services.AddScoped<IInitialisationProduction, InitialisationProductionService>();   // demandes d'OF (NEG515, NEG510 F10)
        return services;
    }

    public static IEndpointRouteBuilder MapModuleProduction(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/production").RequireAuthorization();

        // PDF d'un outil, d'une forme de découpe ou de son étude, lu dans le répertoire paramétré (lot P3d)
        static async Task<IResult> Pdf(DocumentOutil document, int numero, HttpContext http, IOutilsElement outils, CancellationToken ct)
        {
            try
            {
                return DocumentsPdf.Reponse(http, await outils.PdfAsync(document, numero, ct));
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Results.Text($"Lecture du PDF impossible (répertoire inaccessible ?) : {ex.Message}", "text/plain; charset=utf-8",
                    statusCode: StatusCodes.Status502BadGateway);
            }
        }
        api.MapGet("/outils/{numero:int}/pdf", (int numero, HttpContext http, IOutilsElement o, CancellationToken ct) => Pdf(DocumentOutil.Outil, numero, http, o, ct));
        api.MapGet("/formes/{numero:int}/pdf", (int numero, HttpContext http, IOutilsElement o, CancellationToken ct) => Pdf(DocumentOutil.Forme, numero, http, o, ct));
        api.MapGet("/formes/{numero:int}/etude", (int numero, HttpContext http, IOutilsElement o, CancellationToken ct) => Pdf(DocumentOutil.EtudeForme, numero, http, o, ct));
        return app;
    }
}
