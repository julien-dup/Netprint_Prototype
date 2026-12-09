using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Modules.Logistique.Donnees;
using NetPrint.Modules.Logistique.Services;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Logistique;

// Branchement du module dans NetPrint.Web : builder.Services.AddModuleLogistique(); app.MapModuleLogistique();
public static class LogistiqueModule
{
    public static IServiceCollection AddModuleLogistique(this IServiceCollection services)
    {
        services.AddSingleton(new DescriptionModule(
            Code: "LOGISTIQUE-BL",
            Nom: "Bons de livraison",
            Url: "/logistique/bl",
            Icone: "truck",
            Ordre: 6,
            Domaine: DomainesModule.Logistique,
            Assemblage: typeof(LogistiqueModule).Assembly,
            Description: "Saisie, édition et envoi des BL, retours de marchandises",
            DroitAcces: DroitsLogistiqueCatalogue.AccederBl,   // service unique de droits (ex-programmes PCCONSBL, EXP010)
            Droits: DroitsLogistiqueCatalogue.Bl));

        services.AddSingleton(new DescriptionModule(
            Code: "LOGISTIQUE-LIVRAISONS",
            Nom: "Livraisons à effectuer",
            Url: "/logistique/livraisons",
            Icone: "calendar-clock",
            Ordre: 3,
            Domaine: DomainesModule.Logistique,
            Assemblage: typeof(LogistiqueModule).Assembly,
            Description: "Lignes à livrer : stock, en-cours, OPR, pré-BL, création du BL",
            DroitAcces: DroitsLogistiqueCatalogue.AccederLivraisons,   // ex-programme PCLIVREFF
            Droits: DroitsLogistiqueCatalogue.Livraisons));

        services.AddSingleton(new DescriptionModule(
            Code: "LOGISTIQUE-OPR",
            Nom: "Ordres de préparation",
            Url: "/logistique/opr",
            Icone: "clipboard-check",
            Ordre: 4,
            Domaine: DomainesModule.Logistique,
            Assemblage: typeof(LogistiqueModule).Assembly,
            Description: "OPR : lignes à préparer par client, adresse, date et transporteur",
            DroitAcces: DroitsLogistiqueCatalogue.AccederOpr,   // ex-programme OPR100
            Droits: DroitsLogistiqueCatalogue.Opr));

        services.AddSingleton(new DescriptionModule(
            Code: "LOGISTIQUE-PREBL",
            Nom: "Pré-BL palettes",
            Url: "/logistique/prebl",
            Icone: "scan-barcode",
            Ordre: 5,
            Domaine: DomainesModule.Logistique,
            Assemblage: typeof(LogistiqueModule).Assembly,
            Description: "Palettes code-barre pointées sur les terminaux, transformation en BL",
            DroitAcces: DroitsLogistiqueCatalogue.AccederPreBl,   // aucun programme avant : toujours permis ; ses écrans appliquent les droits des OPR
            Droits: DroitsLogistiqueCatalogue.PreBl));

        services.AddScoped<ConsultationBlDb2>();
        services.AddScoped<IConsultationBl, ConsultationBlService>();   // ConsultationBL / EXP010S
        services.AddScoped<IRechercheModule, RechercheLogistique>();   // recherche unique de la barre d'application (Portail-b)
        services.AddScoped<Ecrans.Bl.EtatListeBl>();                    // critères et liste conservés pendant la session
        services.AddScoped<EditionBlDb2>();
        services.AddScoped<IEditionBl, EditionBlService>();             // EXP030 / EXP035P2
        services.AddScoped<IEnvoiBl, EnvoiBlService>();                 // EXP010S option EE (envoi par e-mail)
        services.AddScoped<SaisieBlDb2>();
        services.AddScoped<ISaisieBl, SaisieBlService>();               // EXP010, cahier des charges lot 1
        services.AddScoped<IBlDivers, BlDiversService>();               // BL divers (EXP010 état D)
        services.AddScoped<IRetourBl, RetourBlService>();               // retours de marchandises (EXP010S RM, ConsultationBL)
        services.AddScoped<PreparationDb2>();
        services.AddScoped<IPreparation, PreparationService>();           // EXP078
        services.AddScoped<LivraisonsDb2>();
        services.AddScoped<ILivraisons, LivraisonsService>();              // LivraisonsAEffectuer
        services.AddScoped<Ecrans.Livraisons.EtatLivraisons>();
        services.AddScoped<OprDb2>();
        services.AddScoped<IOpr, OprService>();                             // WinDev OPR (ordres de préparation)
        services.AddScoped<IEditionOpr, EditionOprService>();               // OPR150
        services.AddScoped<ILivraisonOpr, LivraisonOprService>();           // FEN_BonLivraison, FEN_CreationBL, FEN_DetailBL
        services.AddScoped<Ecrans.Opr.EtatListeOpr>();
        services.AddScoped<PreBlDb2>();
        services.AddScoped<IPreBl, PreBlService>();                         // WinDev PreBL / PreBLSansPalette
        services.AddScoped<ISaisiePreBl, SaisiePreBlService>();             // FEN_CreationPREBL, FEN_SaisiePREBL
        services.AddScoped<IEditionPreBl, EditionPreBlService>();           // EXP530NAV / EXP535P2
        services.AddScoped<IEnvoiPreBl, EnvoiPreBlService>();               // FEN_EnvoideBL (envoi groupé)
        services.AddScoped<Ecrans.PreBl.EtatListePreBl>();
        return services;
    }

    public static IEndpointRouteBuilder MapModuleLogistique(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/logistique").RequireAuthorization();

        // BL en PDF, sans écriture : GET /api/logistique/bl/165139/pdf?apercu=1 (aperçu : filigrane)
        api.MapGet("/bl/{numero:int}/pdf", async (int numero, int? apercu, HttpContext http, IEditionBl edition, CancellationToken ct) =>
        {
            try
            {
                // Remarque de David (13/11) : l'impression joint le certificat et la liste de colisage demandés par la fiche client ;
                // l'aperçu ne montre que le BL
                return DocumentsPdf.Reponse(http, apercu == 1 ? await edition.EditerAsync(numero, true, ct) : await edition.ImprimerAsync(numero, false, ct));
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (System.Data.Odbc.OdbcException ex)
            {
                return Results.Text($"Édition du BL impossible : {ex.Message}", "text/plain; charset=utf-8",
                    statusCode: StatusCodes.Status502BadGateway);
            }
        });

        // PDF d'un BL tel qu'il a été envoyé (journal ENV100) : GET /api/logistique/bl/165139/envois/12/pdf
        api.MapGet("/bl/{numero:int}/envois/{id:long}/pdf", async (int numero, long id, HttpContext http, IEnvoiBl envoi, CancellationToken ct) =>
        {
            try
            {
                return await envoi.PdfEnvoyeAsync(numero, id, ct) is { } pdf ? DocumentsPdf.Reponse(http, pdf) : Results.NotFound();
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
        });

        // OPR en PDF, sans écriture : GET /api/logistique/opr/65980/pdf?ajouts=1 (seulement les lignes jamais éditées)
        api.MapGet("/opr/{numero:int}/pdf", async (int numero, int? ajouts, HttpContext http, IEditionOpr edition, CancellationToken ct) =>
        {
            try
            {
                return DocumentsPdf.Reponse(http, await edition.EditerAsync(numero, ajouts == 1, ct));
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (System.Data.Odbc.OdbcException ex)
            {
                return Results.Text($"Édition de l'OPR impossible : {ex.Message}", "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
            }
        });

        // Feuille de préparation d'un pré-BL : GET /api/logistique/prebl/29406/preparation?depot=61&codes=1
        api.MapGet("/prebl/{numero:int}/preparation", async (int numero, int? depot, int? codes, HttpContext http, IEditionPreBl edition, CancellationToken ct) =>
        {
            try
            {
                return DocumentsPdf.Reponse(http, await edition.FeuillePreparationAsync(numero, depot is > 0 and < 1000 ? depot : null, codes != 0, ct));
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (System.Data.Odbc.OdbcException ex)
            {
                return Results.Text($"Feuille de préparation impossible : {ex.Message}", "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
            }
        });

        // Feuille camion de pré-BL : GET /api/logistique/prebl/camion?n=29405&n=29406&valorisee=1
        api.MapGet("/prebl/camion", async (int[] n, int? valorisee, HttpContext http, IEditionPreBl edition, CancellationToken ct) =>
        {
            try
            {
                return DocumentsPdf.Reponse(http, await edition.FeuilleCamionAsync(n, valorisee == 1, ct));
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
            }
            catch (System.Data.Odbc.OdbcException ex)
            {
                return Results.Text($"Feuille camion impossible : {ex.Message}", "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
            }
        });

        // Pré-BL en PDF (EXP535P2), sans écriture : GET /api/logistique/prebl/29406/pdf
        api.MapGet("/prebl/{numero:int}/pdf", async (int numero, HttpContext http, IEditionPreBl edition, CancellationToken ct) =>
        {
            try
            {
                return DocumentsPdf.Reponse(http, await edition.EditerAsync(numero, false, ct));
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (System.Data.Odbc.OdbcException ex)
            {
                return Results.Text($"Édition du pré-BL impossible : {ex.Message}", "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
            }
        });

        // Fiche de préparation (EXP078) : GET /api/logistique/preparation?du=2023-11-01&au=2023-11-30&gen=411100&cli=376
        api.MapGet("/preparation", async (HttpContext http, IPreparation preparation, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            int? Entier(string nom) => int.TryParse(q[nom], out var n) && n > 0 ? n : null;
            string? Texte(string nom) => string.IsNullOrWhiteSpace(q[nom]) ? null : q[nom].ToString();
            if (!DateOnly.TryParse(q["du"], out var du) || !DateOnly.TryParse(q["au"], out var au))
                return Results.Text("Indiquez la période (du, au).", "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
            try
            {
                return DocumentsPdf.Reponse(http, await preparation.EditerAsync(new CriteresPreparation(du, au, Entier("gen"), Entier("cli"),
                    Entier("cde"), q["nonstockes"] == "1", Texte("fab"), Texte("ens"), Texte("art"), Entier("adr"), Texte("rfi"), Texte("appel"),
                    Entier("numopr"), Enum.TryParse<FiltreOpr>(q["opr"], out var opr) ? opr : FiltreOpr.Tous, Entier("rep")), ct));
            }
            catch (AccesRefuseException ex)   // droit refusé : 403
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            catch (RegleMetierException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
            }
        });
        return app;
    }
}
