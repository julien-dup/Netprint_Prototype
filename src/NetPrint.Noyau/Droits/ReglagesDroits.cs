using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NetPrint.Noyau.Droits;

public enum ModeleDroits { Ancien, Nouveau }

// Droits:Modele (insensible à la casse, Ancien si absent ou vide) : Ancien = droits traduits de l'ancien système (PRT000P1,
// B000F, lignes de société) ; Nouveau = droits des tables DRT* (utilisateurs, services à niveaux, exceptions). Toute autre
// valeur refuse le démarrage. Seuls les noms sont acceptés (pas de nombre ni de liste qu'Enum.TryParse laisserait passer).
public static class ReglagesDroits
{
    public static ModeleDroits Lire(IConfiguration config)
    {
        var texte = config["Droits:Modele"]?.Trim();
        if (string.IsNullOrEmpty(texte)) return ModeleDroits.Ancien;
        if (string.Equals(texte, nameof(ModeleDroits.Ancien), StringComparison.OrdinalIgnoreCase)) return ModeleDroits.Ancien;
        if (string.Equals(texte, nameof(ModeleDroits.Nouveau), StringComparison.OrdinalIgnoreCase)) return ModeleDroits.Nouveau;
        throw new InvalidOperationException($"Droits:Modele inconnu : « {texte} » (Ancien ou Nouveau).");
    }

    // Sans exception, pour le code qui ne décide pas du démarrage (publication des droits du serveur MCP)
    public static bool NouveauDemande(IConfiguration config) =>
        string.Equals(config["Droits:Modele"]?.Trim(), nameof(ModeleDroits.Nouveau), StringComparison.OrdinalIgnoreCase);
}

// Position de l'interrupteur, lue une fois au démarrage et figée pour la vie de l'application : un fichier de réglages
// modifié pendant qu'elle tourne ne change pas de source de droits en cours de route (il faut redémarrer).
public sealed record PositionDroits(ModeleDroits Modele)
{
    public bool Nouveau => Modele == ModeleDroits.Nouveau;
}

// Program.cs lit déjà le réglage avant Build() (échec avant les services de fond) ; il est relu ici pour tout autre hôte qui
// appelle AddNoyau (AddNoyau n'a pas accès à la configuration). Résout aussi le catalogue : un doublon, un droit d'accès non
// déclaré ou de forme Atelier empêche de démarrer, au lieu d'apparaître au premier usage.
// Puis la table des droits du serveur MCP est mise d'accord avec la position : publiée en « Nouveau », vidée en « Ancien »
// (retour arrière : les droits MCP publiés pendant la période « Nouveau » ne doivent plus être accordés). Une panne de la
// base, des tables absentes ou un verrou tenu n'empêchent pas de démarrer : durée bornée, erreur écrite au journal.
internal sealed class ValidationReglagesDroits(IConfiguration config, IServiceProvider services,
    Microsoft.Extensions.Logging.ILogger<ValidationReglagesDroits> journal) : IHostedService
{
    internal static readonly TimeSpan DureeMaxPublication = TimeSpan.FromSeconds(20);

    public async Task StartAsync(CancellationToken ct)
    {
        var position = services.GetRequiredService<PositionDroits>();
        _ = services.GetRequiredService<CatalogueDroits>();
        if (position.Nouveau) Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(journal, "Droits : position Nouveau (tables DRT*)");
        else
            // Garde-fou contre la cohabitation (conception § 5.10) : rappelé à chaque démarrage
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(journal,
                "Droits : position Ancien (droits de l'ancien système). Le nouveau modèle ne décide de rien tant que Droits:Modele ne vaut pas Nouveau.");

        if (string.IsNullOrWhiteSpace(config.GetConnectionString(NetPrint.Socle.Donnees.BaseDb2.NomChaine))) return;
        using var borne = CancellationTokenSource.CreateLinkedTokenSource(ct);
        borne.CancelAfter(DureeMaxPublication);
        try
        {
            var tables = new Nouveau.ModeleNouveauDb2(config, null, position.Nouveau);
            var changees = await tables.PublierAsync(borne.Token);
            Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(journal,
                "Droits : table des droits du serveur MCP mise d'accord avec la position ({Lignes} ligne(s) changée(s))", changees);
            // Position Nouveau sans aucun utilisateur : personne ne peut se connecter, et la reprise ne s'écrit qu'en Ancien
            if (position.Nouveau && (await tables.LireAsync(borne.Token)).Presences.Count == 0)
                Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(journal,
                    "Droits : position Nouveau et aucun utilisateur dans le nouveau modèle. Seul le super-administrateur NP11 peut se connecter : "
                    + "nouvelle installation (il crée les utilisateurs et les services), ou reprise oubliée (remettre Droits:Modele sur Ancien, "
                    + "redémarrer, jouer la reprise, puis rebasculer ; à faire AVANT toute écriture dans l'administration, qui fermerait la reprise).");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (position.Nouveau)
                Microsoft.Extensions.Logging.LoggerExtensions.LogError(journal, ex,
                    "Droits : publication des droits du serveur MCP impossible au démarrage ; elle sera refaite à la prochaine écriture d'administration");
            else
                // En position Ancien, les tables DRT* peuvent ne pas exister sur cette base : ce n'est pas une anomalie
                Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(journal,
                    "Droits : table des droits du serveur MCP non vidée au démarrage ({Raison})", ex.Message);
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
