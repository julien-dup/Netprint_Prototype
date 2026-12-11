using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;
using NetPrint.Modules.Atelier.ProduitsFinis.Versions.GraphiDecor;
using NetPrint.Modules.Atelier.ProduitsFinis.Versions.Ppg;
using NetPrint.Modules.Atelier.Services;
using static NetPrint.Modules.Atelier.AtelierModule;

namespace NetPrint.Modules.Atelier.ProduitsFinis;

// Famille « Produits finis » de la tablette (reprise de ProduitsFinisPPG, décisions de Julien du 07/12/2026 ; conception
// docs/atelier/conception-tablettes-sscc.md). Branchement dans NetPrint.Web, après le socle (AtelierModule) :
// builder.Services.AddFamilleProduitsFinis(); app.MapFamilleProduitsFinis();
// Versions de la famille : PPG (société 8), GRAPHIDECOR (société 29, lot GD1) et CFP (société 20, lot CF1).
public static class ProduitsFinisModule
{
    public static IServiceCollection AddFamilleProduitsFinis(this IServiceCollection services)
    {
        services.AddScoped<ProduitsFinisDb2>();
        services.AddScoped<IProduitsFinis, ProduitsFinisService>();
        // Version PPG : menu, droits AUTO_* de USERS_TAB, et ce qui lui est propre (dépôt de réception de PPGlogin)
        services.AddVersionAtelier(VersionsProduitsFinis.Ppg, ProduitsFinisDb2.ColonnesDroits);
        services.AddKeyedScoped<IDetailSessionAtelier, DetailSessionPpg>(VersionsProduitsFinis.Ppg.Code);
        services.AddKeyedScoped<IControleConnexionAtelier, ControleConnexionPpg>(VersionsProduitsFinis.Ppg.Code);
        services.AddOperationAtelier<IParticularitesProduitsFinis, ParticularitesPpg>();

        // Version GRAPHIDECOR : mêmes droits ; dépôt de réception de la tablette comme PPG (login de rest_netprintGRA identique à
        // PPGlogin) ; ses particularités remplacent celles de la famille
        services.AddVersionAtelier(VersionsProduitsFinis.GraphiDecor, ProduitsFinisDb2.ColonnesDroits);
        services.AddKeyedScoped<IDetailSessionAtelier, DetailSessionPpg>(VersionsProduitsFinis.GraphiDecor.Code);
        services.AddKeyedScoped<IControleConnexionAtelier, ControleConnexionPpg>(VersionsProduitsFinis.GraphiDecor.Code);
        services.AddKeyedScoped<IParticularitesProduitsFinis, ParticularitesGraphiDecor>(VersionsProduitsFinis.GraphiDecor.Code);

        // Version CFP : mêmes droits, dépôt de réception de la tablette comme PPG et GraphiDecor (même login), particularités
        // de GraphiDecor hors expédition
        services.AddVersionAtelier(VersionsProduitsFinis.Cfp, ProduitsFinisDb2.ColonnesDroits);
        services.AddKeyedScoped<IDetailSessionAtelier, DetailSessionPpg>(VersionsProduitsFinis.Cfp.Code);
        services.AddKeyedScoped<IControleConnexionAtelier, ControleConnexionPpg>(VersionsProduitsFinis.Cfp.Code);
        services.AddKeyedScoped<IParticularitesProduitsFinis, ParticularitesCfp>(VersionsProduitsFinis.Cfp.Code);
        services.AddScoped<IExpeditionCfp, ExpeditionCfpService>();
        return services;
    }

    // API de la famille, appelée par la tablette (client WebAssembly) : groupe de l'API du socle (session d'atelier exigée),
    // réservé aux sessions dont la version appartient à la famille. Adresses inchangées depuis le lot T0 (/api/atelier/…).
    public static IEndpointRouteBuilder MapFamilleProduitsFinis(this IEndpointRouteBuilder app)
    {
        var api = app.MapApiAtelier().ExigerFamille(VersionsProduitsFinis.Famille);

        // SSCC en paramètre de requête (l'adresse n'est jamais ouverte dans le navigateur)
        api.MapGet("/unite", (string? sscc, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.FicheUniteAsync(sscc ?? "", ct))));

        api.MapPost("/controle", (ControleUnites controle, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerAsync(controle, ct))));

        api.MapPost("/declaration", (DeclarationFabrication declaration, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.DeclarerFabricationAsync(declaration, ct))));


        api.MapGet("/emplacement", (string? code, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ContenuEmplacementAsync(code ?? "", ct))));

        api.MapPost("/etiquette", (ReeditionEtiquette demande, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ReediterEtiquetteAsync(demande.Sscc, ct))));

        // Lot T3 : rangement et transferts
        api.MapPost("/stock/stockage", (MouvementEmplacement m, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.StockerAsync(m, ct))));
        api.MapPost("/stock/rangement", (MouvementEmplacement m, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.TransfererEmplacementAsync(m, ct))));
        api.MapPost("/stock/transfert-detail", (TransfertDepotDetail t, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.TransfererDepotDetailAsync(t, ct))));
        api.MapPost("/stock/transfert-global", (TransfertDepotGlobal t, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.TransfererDepotGlobalAsync(t, ct))));
        api.MapPost("/stock/entree-simple", (EntreeSimple e, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.EntreeSimpleAsync(e, ct))));

        // Lot T6 : expédition
        api.MapGet("/prebl/{numero:int}", (int numero, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PreBlAsync(numero, ct))));
        api.MapPost("/prebl/pointage", (PointagePreBl p, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PointerPreBlAsync(p, ct))));
        api.MapPost("/prebl/depointage", (PointagePreBl p, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.DepointerPreBlAsync(p, ct))));
        api.MapPost("/prebl/picking", (PickingPreBl p, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PickingPreBlAsync(p, ct))));
        api.MapPost("/prebl/chargement", (ChargementPreBl c, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ChargerPreBlAsync(c, ct))));
        api.MapPost("/prebl/fiche", (FicheExpedition f, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.EditerFicheExpeditionAsync(f, ct))));

        // Lot T5 : palettes
        api.MapPost("/palettes/fusion", (FusionPalettes f, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.FusionnerPalettesAsync(f, ct))));
        api.MapPost("/palettes/groupee", (IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.CreerPaletteGroupeeAsync(ct))));
        api.MapPost("/palettes/grouper", (Groupage g, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.GrouperAsync(g, ct))));
        api.MapPost("/palettes/degrouper", (Groupage g, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.DegrouperAsync(g, ct))));
        api.MapPost("/palettes/prelevement", (Prelevement p, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PreleverAsync(p, ct))));

        // Lot T4 : Kimmel
        api.MapGet("/kimmel/transit", (IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.EmplacementsTransitAsync(ct))));
        api.MapPost("/kimmel/envoi", (MouvementEmplacement m, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.EnvoyerKimmelAsync(m, ct))));
        api.MapPost("/kimmel/reception", (ReceptionKimmel r, IProduitsFinis s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.RecevoirKimmelAsync(r, ct))));

        // Version CFP : écrans propres (conception § 6.4), réservés aux sessions de cette version
        var cfp = app.MapApiAtelier().MapGroup("/produits-finis/cfp")
            .ExigerFamille(VersionsProduitsFinis.Famille).ExigerVersion(VersionsProduitsFinis.Cfp.Code);
        cfp.MapGet("/prebl/{numero:int}", (int numero, IExpeditionCfp s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PreBlAsync(numero, ct))));
        cfp.MapGet("/palette-expedition", (int prebl, string? code, IExpeditionCfp s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PaletteExpeditionAsync(prebl, code ?? "", ct))));
        cfp.MapPost("/picking/controle", (ControlePickingCfp c, IExpeditionCfp s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.ControlerPickingAsync(c, ct))));
        cfp.MapPost("/picking", (PickingCfp p, IExpeditionCfp s, CancellationToken ct) =>
            RepondreAtelier(async () => Results.Ok(await s.PickerAsync(p, ct))));

        return app;
    }
}
