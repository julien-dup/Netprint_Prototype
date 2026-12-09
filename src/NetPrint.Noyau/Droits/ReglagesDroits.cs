using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NetPrint.Noyau.Droits;

public enum ModeleDroits { Ancien, Nouveau }

// Droits:Modele (insensible à la casse, Ancien si absent ou vide). Nouveau n'existe pas encore : démarrage refusé, comme
// pour toute valeur inconnue. Seuls les noms sont acceptés (pas de nombre ni de liste qu'Enum.TryParse laisserait passer).
public static class ReglagesDroits
{
    public static ModeleDroits Lire(IConfiguration config)
    {
        var texte = config["Droits:Modele"]?.Trim();
        if (string.IsNullOrEmpty(texte)) return ModeleDroits.Ancien;
        if (string.Equals(texte, nameof(ModeleDroits.Ancien), StringComparison.OrdinalIgnoreCase)) return ModeleDroits.Ancien;
        if (string.Equals(texte, nameof(ModeleDroits.Nouveau), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Droits:Modele = Nouveau : le nouveau modèle n'est pas encore disponible.");
        throw new InvalidOperationException($"Droits:Modele inconnu : « {texte} » (Ancien ou Nouveau).");
    }

    // Le réglage demande-t-il le nouveau modèle ? Sans exception : pour ce qui ne doit prendre effet qu'après la bascule
    // (publication des droits du serveur MCP), y compris tant que le démarrage en position Nouveau est encore refusé.
    public static bool NouveauDemande(IConfiguration config) =>
        string.Equals(config["Droits:Modele"]?.Trim(), nameof(ModeleDroits.Nouveau), StringComparison.OrdinalIgnoreCase);
}

// Program.cs lit déjà le réglage avant Build() (échec avant les services de fond) ; il est relu ici pour tout autre hôte qui
// appelle AddNoyau (AddNoyau n'a pas accès à la configuration). Résout aussi le catalogue : un doublon, un droit d'accès non
// déclaré ou de forme Atelier empêche de démarrer, au lieu d'apparaître au premier usage
internal sealed class ValidationReglagesDroits(IConfiguration config, IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        ReglagesDroits.Lire(config);
        _ = services.GetRequiredService<CatalogueDroits>();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
