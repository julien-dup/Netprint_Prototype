using NetPrint.Socle.Documents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Ventes;

// Branchement du module dans NetPrint.Web (deux lignes dans Program.cs) :
//     builder.Services.AddModuleVentes();
//     app.MapModuleVentes();
public static class VentesModule
{
    public static IServiceCollection AddModuleVentes(this IServiceCollection services)
    {
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES",
            Nom: "Devis",
            Url: "/ventes/devis",
            Icone: "file-text",
            Ordre: 1,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Consultation, saisie et contrôle du calcul des devis",
            DroitAcces: DroitsDevisCatalogue.Acceder,   // service unique de droits (ex-programmes DEV100, PCCONSDEVI)
            Droits: [.. DroitsDevisCatalogue.Tous, .. DroitsVentesCatalogue.Documents]));   // documents.supprimer : devis, clients, prospects

        services.AddScoped<IConsultationDevis, ConsultationDevisService>();
        services.AddScoped<DroitsDevis>();   // droits des devis pour les écrans et les services (DroitsDevisCatalogue)
        services.AddScoped<ConsultationDevisDb2>();
        services.AddScoped<IComplementsDevis, ComplementsDevisService>();   // texte libre, sous-totaux, coefficients…
        services.AddScoped<ComplementsDevisDb2>();
        services.AddScoped<IOffresDevis, OffresDevisService>();
        services.AddScoped<EnvoiOffresDb2>();
        services.AddScoped<ParametrageOffresDb2>();
        services.AddScoped<IParametrageOffres, ParametrageOffresService>();   // modèles d'offre et textes types (lot O5)
        services.AddScoped<IEnvoiOffres, EnvoiOffresService>();   // envoi d'une offre (ApercuNew) et envoi groupé (Envoioffres)   // offres de prix au format DOCX (lot O1 : aperçu PDF)
        services.AddScoped<OffresDb2>();
        services.TryAddSingleton<IConvertisseurPdf, ConvertisseurPdf>();   // .docx → PDF (Documents:ConvertisseurPdf : Word ou LibreOffice)
        services.AddScoped<RecapitulatifDevisService>();   // récapitulatif PDF du devis sans l'IBM i (DEV100P2 repris)
        services.AddScoped<IDecompositionDevis, DecompositionDevisService>();   // décomposition analytique, prix remis (lot E)
        services.AddScoped<DecompositionDevisDb2>();
        services.AddSingleton<ReferentielDevisDb2>();   // moteur de devis : chargement du référentiel de calcul (S1b)
        services.AddSingleton<ReferentielsDevis>();     // cache des référentiels, un par société
        services.AddSingleton<NetPrint.Socle.Incidents.ISourceAnomalies, AnomaliesReferentielDevis>();   // jointes aux incidents de la société
        services.AddSingleton<ChargementDevisDb2>();    // chargement complet d'un devis dans le modèle du moteur (S1c)
        services.AddScoped<ControleCalculDevis>();      // recalcul à blanc et comparaison avec DEV100 (S2a, écran S2d) : scoped (session, droits)
        services.AddSingleton<EnregistrementDevisDb2>(); // enregistrement de la saisie : verrou PRTLCK, empreinte, UPDATE ciblé (S4a)
        services.AddSingleton<CreationDevisDb2>();      // nouvelle version et copie d'un devis (S4b)
        services.AddScoped<IImpositionElements, ImpositionElementsService>();   // imposition d'un élément pour les dossiers (P3b)
        services.AddScoped<OutilsDevisDb2>();   // outils de l'élément (FOU001P, FDD010), recette du 27/11
        services.AddScoped<ISaisieDevis, SaisieDevisService>();       // saisie d'un devis (S3a), enregistrement (S4a)
        services.AddSingleton<SaisiesDevisOuvertes>();  // saisies qui détiennent le verrou PRTLCK (une par devis)
        services.AddSingleton<NetPrint.Web.Commun.ISourceGlossaire, GlossaireDevis>();   // textes des bulles ⓘ du devis
        services.AddScoped<EtatConsultationDevis>();   // critères et liste conservés pendant la session (retour du détail)

        // Commandes clients (négoce et produit fini) : entrée de menu et tuile d'accueil propres
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-COMMANDES",
            Nom: "Commandes clients",
            Url: "/ventes/commandes",
            Icone: "clipboard-list",
            Ordre: 2,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Commandes de négoce et de produit fini : lignes, livraisons",
            DroitAcces: DroitsCommandesCatalogue.Acceder,   // service unique de droits (ex-programmes DOS500, DOSMEN)
            Droits: DroitsCommandesCatalogue.Commandes));
        services.AddScoped<IConsultationCommandes, ConsultationCommandesService>();
        services.AddScoped<IRechercheModule, RechercheVentes>();   // recherche unique de la barre d'application (Portail-b)
        services.AddScoped<ISourceCommandes, ConsultationCommandesDb2>();
        services.AddScoped<EtatListeCommandes>();
        services.AddScoped<ISaisieCommandes, SaisieCommandesService>();   // en-tête de commande (DOS505)
        services.AddScoped<ICopieCommande, CopieCommandeService>();       // copie d'une commande (option 3 de DOS500S)
        services.AddScoped<ISourceSaisieCommandes, SaisieCommandesDb2>();
        services.AddScoped<ChangementClientDb2>();
        services.AddScoped<IChangementClientCommande, ChangementClientService>();   // changement de client (DOS505 F17)
        services.AddScoped<FacturationAutomatiqueDb2>();
        services.AddScoped<IFacturationAutomatique, FacturationAutomatiqueService>();   // facturation automatique (DOS505 F13)
        // Lignes (NEG520 / CTL520 / MAJ520), actions sur la commande (DOS500S), appels de livraison (option DE, NEG300NAV)
        services.AddScoped<SaisieLignesService>();
        services.AddScoped<ISaisieLignesCommande>(s => s.GetRequiredService<SaisieLignesService>());
        services.AddScoped<IActionsCommande>(s => s.GetRequiredService<SaisieLignesService>());
        services.AddScoped<IAppelsLivraison>(s => s.GetRequiredService<SaisieLignesService>());
        services.AddScoped<ArcCommandeDb2>();
        services.AddScoped<LancementCommandeDb2>();
        services.AddScoped<ILancementCommande, LancementCommandeService>();   // lancement en fabrication (NEG515)
        services.AddScoped<IEditionArc, EditionArcService>();   // ARC des commandes (ARC105P), PDF produit par l'application
        services.AddScoped<LignesCommandeDb2>();
        // Import de lignes depuis un fichier Excel du client (ex-ImportCommande WinDev + NEGIMP / NEG520), modèles NEGIMPM
        services.AddScoped<IImportCommande, Services.Import.ImportCommandeService>();
        services.AddScoped<ModelesImportDb2>();

        // Disponibilité article (ex-navigateur logistique) : OF, stock, commandes et appels article par article
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-DISPONIBILITE",
            Nom: "Disponibilité articles",
            Url: "/ventes/disponibilite",
            Icone: "package-search",
            Ordre: 3,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Stock par lot et par dépôt, OF, commandes et appels de livraison",
            DroitAcces: DroitsVentesCatalogue.AccederDisponibilite,   // service unique de droits (ex-programme PCNAVIG)
            Droits: DroitsVentesCatalogue.Disponibilite));
        services.AddScoped<IDisponibiliteArticles, DisponibiliteArticlesService>();
        services.AddScoped<ISourceDisponibilite, DisponibiliteArticlesDb2>();

        // Tableau de bord EDI (ex-TableauBordEDI) : lignes de commandes reçues par EDI, appels de livraison et confirmations
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-EDI",
            Nom: "Tableau de bord EDI",
            Url: "/ventes/edi",
            Icone: "inbox",
            Ordre: 4,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Commandes reçues par EDI : appels de livraison, commandes fermes, réponses",
            DroitAcces: DroitsCommandesCatalogue.AccederEdi,   // service unique de droits (ex-programme PCTABBORDE)
            Droits: DroitsCommandesCatalogue.Edi));
        services.AddScoped<ITableauBordEdi, TableauBordEdiService>();
        services.AddScoped<TableauBordEdiDb2>();
        services.AddScoped<ITraitementAppelsEdi, TraitementAppelsEdiService>();   // appel EDI traité à la main (FEN_TraitementNonCouvert)
        services.AddScoped<TraitementAppelsEdiDb2>();
        services.AddScoped<IConfirmationEdi, ConfirmationEdiService>();   // confirmation / réémission ORDRSP (FEN_Confirmation)
        services.AddScoped<ConfirmationEdiDb2>();
        services.AddScoped<DepotOrdrsp>();
        services.AddScoped<IActionsEdi, ActionsEdiService>();   // Rafraîchir, Transformer, Supprimer, changer d'assistante
        services.AddScoped<ActionsEdiDb2>();
        services.AddScoped<IEditionsEdi, EditionsEdiService>();   // éditions « À fabriquer » / « Commandes fermes »
        services.AddScoped<IRattachementEdi, RattachementEdiService>();   // rattachement sans Analyse (FEN_TraitementsCdeFerme)
        services.AddScoped<RattachementEdiDb2>();
        services.AddScoped<NetPrint.Modules.Ventes.Ecrans.Edi.EtatTableauBordEdi>();

        // Clients et prospects (ex-ConsultationClients) : recherche et fiche, tiers du Noyau
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-CLIENTS",
            Nom: "Clients",
            Url: "/ventes/clients",
            Icone: "users",
            Ordre: 5,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Clients et prospects : fiche, encours, CA, historique",
            DroitAcces: DroitsVentesCatalogue.AccederClients,   // service unique de droits (aucun programme PRT000P1 : toujours permis)
            Droits: DroitsVentesCatalogue.Clients));
        services.AddScoped<NetPrint.Modules.Ventes.Ecrans.Clients.EtatListeClients>();
        services.AddScoped<VueCommercialeClientDb2>();
        services.AddScoped<IVueCommercialeClient, VueCommercialeClientService>();
        // Articles (ex-GestionArticles) : recherche et fiche, article du Noyau
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-ARTICLES",
            Nom: "Articles",
            Url: "/ventes/articles",
            Icone: "tag",
            Ordre: 6,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Fiche article : stock, tarifs, nomenclature, références client",
            DroitAcces: DroitsVentesCatalogue.AccederArticles,   // service unique de droits (ex-programme PCCONSART)
            Droits: DroitsVentesCatalogue.Articles));            // modifier et clôturer : droits du Noyau (DroitsNoyau, SPF010)
        services.AddScoped<NetPrint.Modules.Ventes.Ecrans.Articles.EtatListeArticles>();
        services.AddScoped<AnnexesArticleDb2>();

        // Produits (ex-projet Produits, MOD010) : recherche, fiche, tarifs quantités, prix devis
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-PRODUITS",
            Nom: "Produits",
            Url: "/ventes/produits",
            Icone: "layers",
            Ordre: 7,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Fiche produit : tarifs quantités, prix devis, indices",
            DroitAcces: DroitsVentesCatalogue.AccederProduits,   // service unique de droits (ex-programme MOD500)
            Droits: DroitsVentesCatalogue.Produits));
        services.AddScoped<NetPrint.Modules.Ventes.Ecrans.Produits.EtatListeProduits>();

        // Proformas (ex-projet Proforma, PRO200) : recherche et consultation
        services.AddSingleton(new DescriptionModule(
            Code: "VENTES-PROFORMAS",
            Nom: "Proformas",
            Url: "/ventes/proformas",
            Icone: "file-clock",
            Ordre: 8,
            Domaine: DomainesModule.Ventes,
            Assemblage: typeof(VentesModule).Assembly,
            Description: "Factures proforma des clients et des prospects",
            DroitAcces: DroitsVentesCatalogue.AccederProformas,   // service unique de droits (ex-programme PCPROFORMA)
            Droits: DroitsVentesCatalogue.Proformas));
        services.AddScoped<NetPrint.Modules.Ventes.Ecrans.Proformas.EtatListeProformas>();
        services.AddScoped<ProformasDb2>();
        services.AddScoped<IProformas, ProformasService>();
        services.AddScoped<IPassageEnCommandeProforma, PassageEnCommandeProformaService>();
        services.AddScoped<IEditionProformas, EditionProformasService>();
        services.AddScoped<ProduitsDb2>();
        services.AddScoped<IProduits, ProduitsService>();
        services.AddScoped<IAnnexesArticle, AnnexesArticleService>();

        services.AddScoped<DocumentsTiersDb2>();
        services.AddScoped<IDocumentsTiers, DocumentsTiersService>();
        return services;
    }

    // Points d'API du module (assistants IA, EDI) : /api/ventes/...  Les écrans Blazor n'en ont pas besoin.
    public static IEndpointRouteBuilder MapModuleVentes(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/ventes").RequireAuthorization();

        // GET /api/ventes/devis/12647/0/2/C
        api.MapGet("/devis/{numero:int}/{version:int}/{hypothese:int}/{typeCout}",
            async (int numero, int version, int hypothese, string typeCout, IConsultationDevis devis, CancellationToken ct) =>
                await devis.LireDetailAsync(new CleDevis(numero, version, hypothese, typeCout.ToUpperInvariant()), ct)
                    is { } detail ? Results.Ok(detail) : Results.NotFound());

        // Aperçu PDF de l'offre d'une version : GET /api/ventes/devis/95875/0/offre?langue=fr&logo=true
        // (langue facultative : la première disponible, français d'abord ; logo = fond de page de l'offre, comme Offre.exe)
        api.MapGet("/devis/{numero:int}/{version:int}/offre",
            async (int numero, int version, string? langue, bool? logo, HttpContext http, IOffresDevis offres, CancellationToken ct) =>
            {
                try
                {
                    if (await offres.ApercuAsync(numero, version, langue, logo ?? true, ct) is not { } pdf)
                        return Results.Text("Aucune offre pour cette version du devis (ou devis non accessible).",
                            "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
                    http.Response.Headers.ContentDisposition =
                        new ContentDispositionHeaderValue("inline") { FileNameStar = pdf.Nom }.ToString();
                    return Results.File(pdf.Contenu, "application/pdf");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ErreurOffre(http, ex, "Aperçu de l'offre", numero, version);
                }
            });

        // Paramétrage des offres (lot O5) : document d'un modèle (.docx ou aperçu PDF) et d'un texte type.
        // GET /api/ventes/offres/modeles/6/01/_/C/fr/fichier?format=docx|pdf  (« _ » = partie à blanc)
        api.MapGet("/offres/modeles/{type}/{categorie}/{sousCategorie}/{chapitre}/{langue}/fichier",
            async (string type, string categorie, string sousCategorie, string chapitre, string langue, string? format,
                   HttpContext http, IParametrageOffres parametrage, CancellationToken ct) =>
            {
                static string Partie(string valeur) => valeur == "_" ? "" : valeur;
                var cle = new CleModeleOffre(Partie(type), Partie(categorie), Partie(sousCategorie), chapitre, langue);
                try
                {
                    var pdf = string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase);
                    var fichier = pdf ? await parametrage.ApercuModeleAsync(cle, ct) : await parametrage.FichierModeleAsync(cle, ct);
                    return fichier is null ? Results.NotFound() : Fichier(http, fichier);
                }
                catch (RegleMetierException ex)
                {
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ErreurOffre(http, ex, "Lecture du modèle d'offre", 0, 0);
                }
            });

        // GET /api/ventes/offres/textes-types/12/fichier
        api.MapGet("/offres/textes-types/{id:int}/fichier",
            async (int id, HttpContext http, IParametrageOffres parametrage, CancellationToken ct) =>
            {
                try
                {
                    return await parametrage.FichierTexteTypeAsync(id, ct) is { } fichier ? Fichier(http, fichier) : Results.NotFound();
                }
                catch (RegleMetierException ex)
                {
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ErreurOffre(http, ex, "Lecture du texte type", 0, 0);
                }
            });

        // PDF d'une offre tel qu'il a été envoyé (journal ENV100, lot O4) :
        // GET /api/ventes/devis/95875/0/offre/envois/42/pdf
        api.MapGet("/devis/{numero:int}/{version:int}/offre/envois/{id:long}/pdf",
            async (int numero, int version, long id, HttpContext http, IEnvoiOffres envois, CancellationToken ct) =>
            {
                try
                {
                    return await envois.PdfEnvoyeAsync(numero, version, id, ct) is { } pdf
                        ? Fichier(http, new FichierDocument(pdf.Nom, pdf.Contenu))
                        : Results.NotFound();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ErreurOffre(http, ex, "Lecture du PDF envoyé", numero, version);
                }
            });

        // Document .docx de l'offre enregistrée, à ouvrir dans Word (lot O3) :
        // GET /api/ventes/devis/95875/0/offre/fichier
        api.MapGet("/devis/{numero:int}/{version:int}/offre/fichier",
            async (int numero, int version, HttpContext http, IOffresDevis offres, CancellationToken ct) =>
            {
                try
                {
                    if (await offres.FichierAsync(numero, version, ct) is not { } fichier)
                        return Results.Text("Ce devis n'a pas d'offre (ou devis non accessible).",
                            "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
                    http.Response.Headers.ContentDisposition =
                        new ContentDispositionHeaderValue("attachment") { FileNameStar = fichier.Nom }.ToString();
                    return Results.File(fichier.Contenu,
                        "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ErreurOffre(http, ex, "Ouverture de l'offre", numero, version);
                }
            });

        // Offre générée depuis les modèles, sans enregistrement (lot O2) :
        // GET /api/ventes/devis/95875/0/offre/generee?langue=fr&logo=true&format=pdf|docx (langue facultative : celle du client)
        api.MapGet("/devis/{numero:int}/{version:int}/offre/generee",
            async (int numero, int version, string? langue, bool? logo, string? format, HttpContext http, IOffresDevis offres, CancellationToken ct) =>
            {
                try
                {
                    var enDocx = string.Equals(format, "docx", StringComparison.OrdinalIgnoreCase);
                    if (await offres.GenererAsync(numero, version, langue, logo ?? true, enDocx, ct) is not { } fichier)
                        return Results.Text("Devis introuvable ou non accessible.",
                            "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
                    http.Response.Headers.ContentDisposition =
                        new ContentDispositionHeaderValue(enDocx ? "attachment" : "inline") { FileNameStar = fichier.Nom }.ToString();
                    return Results.File(fichier.Contenu, enDocx
                        ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
                        : "application/pdf");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ErreurOffre(http, ex, "Génération de l'offre", numero, version);
                }
            });

        // Récapitulatif PDF d'un devis (DEV100P2 repris, sans l'IBM i) : GET /api/ventes/devis/12647/0/2/C/recapitulatif
        api.MapGet("/devis/{numero:int}/{version:int}/{hypothese:int}/{typeCout}/recapitulatif",
            async (int numero, int version, int hypothese, string typeCout, HttpContext http,
                   IComplementsDevis complements, CancellationToken ct) =>
            {
                try
                {
                    var cle = new CleDevis(numero, version, hypothese, typeCout.ToUpperInvariant());
                    if (await complements.EditerRecapitulatifAsync(cle, ct) is not { } pdf) return Results.NotFound();
                    http.Response.Headers.ContentDisposition =
                        new ContentDispositionHeaderValue("inline") { FileNameStar = pdf.Nom }.ToString();
                    return Results.File(pdf.Contenu, "application/pdf");
                }
                catch (AccesRefuseException ex)   // droit devis.editer refusé
                {
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
                }
                catch (RegleMetierException ex)
                {
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
                }
                catch (System.Data.Odbc.OdbcException ex)
                {
                    return Results.Text($"Édition du récapitulatif impossible : {ex.Message}", "text/plain; charset=utf-8",
                        statusCode: StatusCodes.Status502BadGateway);
                }
            });

        // ARC d'une commande en PDF : GET /api/ventes/commandes/24/1/arc?soldees=O&apercu=1
        // soldees : O / N (absent = paramètre société) ; apercu = 1 : filigrane, sans le droit « Édition »
        api.MapGet("/commandes/{numero:int}/{cle}/arc",
            async (int numero, string cle, string? soldees, int? apercu, HttpContext http, IEditionArc arc, CancellationToken ct) =>
            {
                try
                {
                    var doc = await arc.EditerAsync(new CleCommande(numero, cle.Trim().ToUpperInvariant()),
                        soldees switch { "O" or "o" => true, "N" or "n" => false, _ => null }, apercu == 1, ct);
                    return DocumentsPdf.Reponse(http, doc);
                }
                catch (AccesRefuseException ex)
                {
                    // Droit « commandes.editer » manquant (IDroits)
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
                }
                catch (RegleMetierException ex)
                {
                    // Commande inexistante ou hors du périmètre du représentant : 404
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
                }
                catch (System.Data.Odbc.OdbcException ex)
                {
                    return Results.Text($"Édition de l'ARC impossible : {ex.Message}", "text/plain; charset=utf-8",
                        statusCode: StatusCodes.Status502BadGateway);
                }
            });

        // PDF d'un ARC tel qu'il a été envoyé (journal des envois) : GET /api/ventes/commandes/24/1/envois/12/pdf
        api.MapGet("/commandes/{numero:int}/{cle}/envois/{id:long}/pdf",
            async (int numero, string cle, long id, HttpContext http, IEditionArc arc, CancellationToken ct) =>
            {
                try
                {
                    return await arc.LirePdfEnvoyeAsync(new CleCommande(numero, cle.Trim().ToUpperInvariant()), id, ct) is { } pdf
                        ? DocumentsPdf.Reponse(http, pdf) : Results.NotFound();
                }
                catch (AccesRefuseException ex)
                {
                    // Droit « commandes.editer » manquant (IDroits)
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
                }
            });

        // Brouillon de message Outlook (.eml) avec les ARC en pièces jointes, sans serveur SMTP :
        // GET /api/ventes/commandes/arc/message?c=24-1&c=25-1&a=client@exemple.fr&cc=autre@exemple.fr&soldees=O
        api.MapGet("/commandes/arc/message",
            async (string[]? c, string[]? a, string[]? cc, string? soldees, HttpContext http, IEditionArc arc, CancellationToken ct) =>
            {
                var cles = new List<CleCommande>();
                foreach (var v in c ?? [])
                    if (v.Split('-') is [var n, var k] && int.TryParse(n, out var numero)) cles.Add(new CleCommande(numero, k.Trim().ToUpperInvariant()));
                    else return Results.BadRequest($"Commande invalide : {v}");
                try
                {
                    var eml = await arc.PreparerMessageAsync(cles, a ?? [], cc ?? [],
                        soldees switch { "O" or "o" => true, "N" or "n" => false, _ => null }, ct);
                    http.Response.Headers.ContentDisposition =
                        new ContentDispositionHeaderValue("attachment") { FileNameStar = eml.Nom }.ToString();
                    return Results.File(eml.Contenu, MessageBrouillon.TypeEml);
                }
                catch (AccesRefuseException ex)
                {
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
                }
                catch (RegleMetierException ex)
                {
                    return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
                }
            });

        // Ouverture d'un document d'un devis (fenêtre Documents) : GET /api/ventes/devis/documents/123
        // PDF, images et texte s'affichent dans le navigateur, les autres fichiers se téléchargent.
        api.MapGet("/devis/documents/{id:int}",
            async (int id, HttpContext http, IComplementsDevis complements, CancellationToken ct) =>
            {
                if (await complements.LireFichierAsync(id, ct) is not { } f) return Results.NotFound();
                return Fichier(http, f);
            });

        // Impression d'une proforma (ETAT_Proforma2) : GET /api/ventes/proformas/105/pdf
        api.MapGet("/proformas/{numero:int}/pdf",
            async (int numero, HttpContext http, IEditionProformas edition, CancellationToken ct) =>
            {
                try { return await edition.EditerAsync(numero, ct) is { } doc ? DocumentsPdf.Reponse(http, doc) : Results.NotFound(); }
                catch (Exception ex) when (ex is RegleMetierException or System.Data.Odbc.OdbcException)
                {
                    return Results.Text($"Édition de la proforma impossible : {ex.Message}", "text/plain; charset=utf-8",
                        statusCode: StatusCodes.Status502BadGateway);
                }
            });

        // Ouverture d'un document d'un produit (MODDOC) : GET /api/ventes/produits/documents/123
        api.MapGet("/produits/documents/{id:int}",
            async (int id, HttpContext http, IProduits produits, CancellationToken ct) =>
                await produits.LireDocumentAsync(id, ct) is { } f ? Fichier(http, f) : Results.NotFound());

        // Ouverture d'un document d'un article (SPF018) : GET /api/ventes/articles/documents/123
        api.MapGet("/articles/documents/{id:int}",
            async (int id, HttpContext http, IAnnexesArticle annexes, CancellationToken ct) =>
                await annexes.LireDocumentAsync(id, ct) is { } f ? Fichier(http, f) : Results.NotFound());

        // Ouverture d'un document d'un client ou d'un prospect (PRT059F) : GET /api/ventes/tiers/documents/123
        api.MapGet("/tiers/documents/{id:int}",
            async (int id, HttpContext http, IDocumentsTiers documents, CancellationToken ct) =>
            {
                if (await documents.LireFichierAsync(id, ct) is not { } f) return Results.NotFound();
                return Fichier(http, f);
            });

        return app;
    }

    // Affichés dans le navigateur : PDF, images matricielles, texte brut. Tout le reste (HTML, SVG, scripts…) est
    // téléchargé : un document déposé ne doit jamais s'exécuter dans la session NetPrint de celui qui l'ouvre.
    private static readonly HashSet<string> TypesEnLigne =
        ["application/pdf", "image/png", "image/jpeg", "image/gif", "image/bmp", "image/webp", "text/plain"];

    internal static IResult Fichier(HttpContext http, FichierDocument f)
    {
        if (!TypesFichiers.TryGetContentType(f.Nom, out var type)) type = "application/octet-stream";
        var enLigne = TypesEnLigne.Contains(type);
        http.Response.Headers.ContentDisposition =
            new ContentDispositionHeaderValue(enLigne ? "inline" : "attachment") { FileNameStar = f.Nom }.ToString();
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(f.Contenu, enLigne ? type : "application/octet-stream");
    }

    private static readonly FileExtensionContentTypeProvider TypesFichiers = new();

    // Toute erreur d'une édition d'offre (lecture DB2, .docx, logo, conversion PDF) est affichée en clair et journalisée :
    // le document s'ouvre dans un onglet à part, la page d'erreur générique ne dirait rien
    private static IResult ErreurOffre(HttpContext http, Exception ex, string action, int numero, int version)
    {
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("NetPrint.Offre")
            .LogError(ex, "{Action} {Numero}/{Version} impossible", action, numero, version);
        return Results.Text($"{action} impossible : {ex.GetType().Name} : {ex.Message}"
                            + (ex.InnerException is { } ie ? $" ({ie.GetType().Name} : {ie.Message})" : "")
                            + "\n\n" + string.Join("\n", (ex.StackTrace ?? "").Split('\n').Take(12)),   // où l'erreur s'est produite
            "text/plain; charset=utf-8", statusCode: StatusCodes.Status502BadGateway);
    }
}
