using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// Limite des essais de connexion par mot de passe (audit SECURITE.md, M7) : bureau et atelier, 5 essais par minute par défaut (configurable) et par
// adresse IP. Au-delà, retour sur la page de connexion concernée avec un message clair (et non une page 429 nue).
// Sous IIS en processus (web.config, hostingModel="inprocess"), l'adresse vue est bien celle du client. Derrière un proxy
// inverse ou une traduction d'adresses (NAT) devant le serveur, c'est celle du proxy tant que les en-têtes transmis ne
// sont pas pris en compte : à traiter au déploiement.
public static class LimiteConnexion
{
    public const string Strategie = "connexion";
    public const int EssaisParMinute = 5;
    public const string Message = "Trop d'essais, réessayez dans une minute.";

    public const string CleEssais = "Authentification:EssaisParMinute";

    // Nombre d'essais par minute : 5 par défaut ; configurable (les parcours Playwright en font davantage depuis la même
    // adresse). Une valeur absente est ignorée ; une valeur invalide (≤ 0 ou non numérique) garde 5 et se signale par un avertissement.
    public static int LireEssais(IConfiguration config, ILogger? log = null)
    {
        var texte = config[CleEssais];
        if (string.IsNullOrWhiteSpace(texte)) return EssaisParMinute;
        if (int.TryParse(texte, out var n) && n > 0) return n;
        log?.LogWarning("{Cle} invalide (« {Valeur} ») : {Defaut} essais par minute conservés", CleEssais, texte, EssaisParMinute);
        return EssaisParMinute;
    }

    public static IServiceCollection AddLimiteConnexion(this IServiceCollection services, IConfiguration config, ILogger? log = null)
    {
        var essais = LireEssais(config, log);
        return services.AddRateLimiter(o =>
        {
            o.AddPolicy(Strategie, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "inconnue",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = essais,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            o.OnRejected = (contexte, _) =>
            {
                var http = contexte.HttpContext;
                var chemin = http.Request.Path.Value ?? "";
                var page = chemin.Equals(AdressesAtelier.CompteAtelier + "/connexion", StringComparison.OrdinalIgnoreCase)
                    ? AdressesAtelier.ConnexionAtelier
                    : chemin.Equals("/compte/connexion", StringComparison.OrdinalIgnoreCase)
                        ? AuthentificationNetPrint.PageConnexion
                        : null;
                if (page is null)
                {
                    http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    return ValueTask.CompletedTask;
                }
                http.Response.StatusCode = StatusCodes.Status303SeeOther;
                http.Response.Headers.Location = $"{http.Request.PathBase}{page}?erreur={Uri.EscapeDataString(Message)}";
                return ValueTask.CompletedTask;
            };
        });
    }
}
