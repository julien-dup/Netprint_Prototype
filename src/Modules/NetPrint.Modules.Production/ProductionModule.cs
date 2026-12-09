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
            Description: "OF et commandes simples : liste, fiche du dossier et de ses chapitres, articles à fabriquer",
            DroitAcces: DroitsProductionCatalogue.Acceder,   // service unique de droits (ex-programme DOSMEN)
            Droits: DroitsProductionCatalogue.Tous));

        services.AddScoped<ConsultationDossiersDb2>();
        services.AddScoped<ChapitresDossierDb2>();
        services.AddScoped<SaisieEnteteDossierDb2>();
        services.AddScoped<ISaisieEnteteDossier, SaisieEnteteDossierService>();    // DOS500 option 02 (lot P2a)
        services.AddScoped<OuvertureOfDb2>();
        services.AddScoped<IOuvertureOf, OuvertureOfService>();                    // DOS500 origine L (lots P2b, P2c)
        services.AddScoped<CopieDossierDb2>();
        services.AddScoped<ICopieDossier, CopieDossierService>();                  // DOS500 options 03 et RN (lot P2d)
        services.AddScoped<RechargementDevisDb2>();
        services.AddScoped<IRechargementDevis, RechargementDevisService>();        // DOS510 F17, rechargement depuis le devis (lot R1)
        services.AddScoped<CreationDepuisDevisDb2>();
        services.AddScoped<ICreationDepuisDevis, CreationDepuisDevisService>();    // DOS500 création, origine D (lot P2e)
        services.AddScoped<ElementsDossierDb2>();
        services.AddScoped<IElementsDossier, ElementsDossierService>();            // DOS520 (lot P3a)
        services.AddScoped<TexteLibreDossierDb2>();
        services.AddScoped<PropositionTexteLibreDb2>();                           // DOS596 SPCRE (lot P4f)
        services.AddScoped<ITexteLibreDossier, TexteLibreDossierService>();        // DOS596 (lot P4a)
        services.AddScoped<ArcDossierDb2>();
        services.AddScoped<IArcDossier, ArcDossierService>();                    // ARC d'une fabrication simple (ARC100, lot P8a)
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
        services.AddScoped<EditionsDossierDb2>();
        services.AddScoped<OutillageDossierDb2>();
        services.AddScoped<BagDossierDb2>();
        services.AddScoped<MaquettesDossierDb2>();
        services.AddScoped<MessagesEvenementsDb2>();
        services.AddScoped<MessagesEvenements>();                                  // e-mails internes des événements (TRTMSG, lot P7f)
        services.AddScoped<SousTraitancesDossierDb2>();
        services.AddScoped<FicheCompositionDb2>();
        services.AddScoped<CreationDossierViergeDb2>();
        services.AddScoped<ICreationDossierVierge, CreationDossierViergeService>(); // dossier sans source (DOS500 origine à blanc, lot P2f)
        services.AddScoped<IFicheComposition, FicheCompositionService>();         // fiche de composition (AFC010, lot P7e)
        services.AddScoped<ISousTraitancesDossier, SousTraitancesDossierService>(); // sous-traitances d'un dossier (DOS540, lot P7d)
        services.AddScoped<IMaquettesDossier, MaquettesDossierService>();         // maquettes d'un dossier (DOSMAQ, lot P7c)
        services.AddScoped<IBagDossier, BagDossierService>();                     // BAG d'un article (DOS595, lot P7b)
        services.AddScoped<IOutillageDossier, OutillageDossierService>();         // outillage d'un dossier (DOSAFC, lot P7a)
        services.AddScoped<IEditionsDossier, EditionsDossierService>();             // éditions DOS514 et DOSREPP (lot P6e)
        services.AddScoped<OutilsElementDb2>();
        services.AddScoped<IOutilsElement, OutilsElementService>();                // outil, forme de découpe, PDF (lot P3d)
        services.AddScoped<IConsultationDossiers, ConsultationDossiersService>();   // DOS500S, DOS510, HistoriqueDossiers (lot P1)
        services.AddScoped<IDossiersFabrication, DossiersFabricationService>();     // OF d'une commande (liens croisés)
        services.AddScoped<IRechercheModule, RechercheProduction>();                 // recherche unique : n° de dossier
        services.AddScoped<VerrouPrtlckDossierDb2>();
        services.AddSingleton<DossiersOuverts>();                                   // fiches qui détiennent un verrou PRTLCK
        services.AddScoped<IVerrouDossier, VerrouDossierService>();                 // verrou du dossier (DOS510 SPMAJE, revue du 16/11)
        services.AddScoped<Ecrans.Dossiers.EtatListeDossiers>();
        services.AddSingleton<Ecrans.Dossiers.MemoireListesDossiers>();             // dernière liste de chaque utilisateur                     // critères et liste conservés pendant la session
        services.AddScoped<DemandesOfDb2>();
        services.AddScoped<ReferencesProductionDb2>();
        services.AddScoped<IInitialisationProduction, InitialisationProductionService>();   // demandes d'OF (NEG515, NEG510 F10)
        return services;
    }

    public static IEndpointRouteBuilder MapModuleProduction(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/production").RequireAuthorization();

        // Réponse PDF commune : droit refusé → 403, règle métier (dossier absent…) → 404, fichier illisible → 502
        static async Task<IResult> Pdf(Func<Task<DocumentGenere>> generer, HttpContext http)
        {
            try
            {
                return DocumentsPdf.Reponse(http, await generer());
            }
            catch (AccesRefuseException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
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

        // PDF d'un outil, d'une forme de découpe ou de son étude, lu dans le répertoire paramétré (lot P3d)
        api.MapGet("/outils/{numero:int}/pdf", (int numero, HttpContext http, IOutilsElement o, CancellationToken ct) =>
            Pdf(() => o.PdfAsync(DocumentOutil.Outil, numero, ct), http));
        api.MapGet("/formes/{numero:int}/pdf", (int numero, HttpContext http, IOutilsElement o, CancellationToken ct) =>
            Pdf(() => o.PdfAsync(DocumentOutil.Forme, numero, ct), http));
        api.MapGet("/formes/{numero:int}/etude", (int numero, HttpContext http, IOutilsElement o, CancellationToken ct) =>
            Pdf(() => o.PdfAsync(DocumentOutil.EtudeForme, numero, ct), http));

        // Éditions d'un dossier (lot P6e) : articles à fabriquer (DOS514), répartition (DOSREPP)
        api.MapGet("/dossiers/{numero:int}/{cle}/articles-a-fabriquer/pdf", (int numero, string cle, HttpContext http, IEditionsDossier e, CancellationToken ct) =>
            Pdf(() => e.ArticlesAFabriquerAsync(numero, cle, ct), http));
        api.MapGet("/dossiers/{numero:int}/{cle}/repartition/pdf", (int numero, string cle, HttpContext http, IEditionsDossier e, CancellationToken ct) =>
            Pdf(() => e.RepartitionAsync(numero, cle, ct), http));
        // ARC d'une fabrication simple (ARC100, lot P8a) : texte enregistré ; ?apercu=true : filigrane « APERÇU »
        api.MapGet("/dossiers/{numero:int}/{cle}/arc/pdf", (int numero, string cle, bool? apercu, HttpContext http, IArcDossier a, CancellationToken ct) =>
            Pdf(() => a.EditerAsync(numero, cle, apercu ?? false, ct), http));
        return app;
    }
}
