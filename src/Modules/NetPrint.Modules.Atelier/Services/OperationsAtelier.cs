using Microsoft.Extensions.DependencyInjection;

namespace NetPrint.Modules.Atelier.Services;

// Opérations remplaçables par une version (conception § 6.3) : la famille enregistre l'implémentation par défaut
// (AddOperationAtelier<TOperation, TDefaut>), une version la remplace EN ENTIER par une implémentation à clé
// (AddKeyedScoped<TOperation, TVersion>("CODE")). Jamais de « if (version == …) » dans une opération commune.
public static class OperationsAtelier
{
    public static IServiceCollection AddOperationAtelier<TOperation, TDefaut>(this IServiceCollection services)
        where TOperation : class
        where TDefaut : class, TOperation
    {
        services.AddScoped<TDefaut>();
        services.AddScoped<TOperation>(sp => Resoudre<TOperation>(sp) ?? sp.GetRequiredService<TDefaut>());
        return services;
    }

    // Sans implémentation par défaut : chaque version doit fournir la sienne
    public static IServiceCollection AddOperationAtelier<TOperation>(this IServiceCollection services)
        where TOperation : class
    {
        services.AddScoped<TOperation>(sp => Resoudre<TOperation>(sp)
            ?? throw new InvalidOperationException(
                $"Opération {typeof(TOperation).Name} non disponible pour la version {Code(sp) ?? "(aucune)"} de la tablette."));
        return services;
    }

    private static TOperation? Resoudre<TOperation>(IServiceProvider sp) where TOperation : class =>
        Code(sp) is { } code ? sp.GetKeyedService<TOperation>(code) : null;

    private static string? Code(IServiceProvider sp) => sp.GetRequiredService<IVersionCourante>().Chargee?.Code;
}

// Texte affiché après le nom de l'opérateur dans le bandeau (PPG : nom du dépôt de réception) ; facultatif, à clé de version
public interface IDetailSessionAtelier
{
    Task<string> DetailAsync(int societe, CancellationToken ct = default);
}

// Contrôle propre à une version à la connexion (PPG : le dépôt de réception doit exister) : message qui refuse la
// connexion, null sinon ; facultatif, à clé de version, appelé pour chaque version ouverte à l'opérateur
public interface IControleConnexionAtelier
{
    Task<string?> ControlerAsync(int societe, CancellationToken ct = default);
}
