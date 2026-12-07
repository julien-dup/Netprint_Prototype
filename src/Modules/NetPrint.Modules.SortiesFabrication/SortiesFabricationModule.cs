using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.SortiesFabrication.Donnees;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.SortiesFabrication;

// Branchement du module dans NetPrint.Web : builder.Services.AddModuleSortiesFabrication();
// Module à part dans le domaine Fabrication (décision de Julien du 03/12/2026). Programme PRT000P1 : DOS600 (le programme
// 5250 des sorties de fabrication) : à « ** » en Total, le module est masqué et refusé.
// Lots : SF0 socle ; SF1 saisie (types 1 et 2) ; SF3 à SF5. 07/12/2026 : la tablette (client WebAssembly et API) est retirée,
// la tablette de l'atelier devient le module Atelier (reprise de ProduitsFinisPPG).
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
            Description: "Production sortie d'un OF : quantités, dépôts, emplacements",
            Programme: "DOS600"));

        services.AddScoped<SortiesFabricationDb2>();
        services.AddScoped<ISortiesFabrication, SortiesFabricationService>();   // DOS600, WinDev SortiesFabrication (lot SF1)
        return services;
    }
}
