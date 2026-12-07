using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// Limite des essais de connexion par mot de passe (audit SECURITE.md, M7) : bureau et atelier, 5 essais par minute et par
// adresse IP. Au-delà, retour sur la page de connexion concernée avec un message clair (et non une page 429 nue).
// Derrière un proxy (IIS, répartiteur), l'adresse vue est celle du proxy tant que les en-têtes transmis ne sont pas
// pris en compte : à traiter au déploiement.
public static class LimiteConnexion
{
    public const string Strategie = "connexion";
    public const int EssaisParMinute = 5;
    public const string Message = "Trop d'essais, réessayez dans une minute.";

    public static IServiceCollection AddLimiteConnexion(this IServiceCollection services)
        => services.AddRateLimiter(o =>
        {
            o.AddPolicy(Strategie, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "inconnue",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = EssaisParMinute,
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
