using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;

namespace NetPrint.Socle.Session;

// Connexion par Microsoft Entra ID (spec 2026-12-04-connexion-entra-id-design, § 5.3 et § 9.2).
// Le Socle ne fait que PROUVER l'identité (organisation « tid » + utilisateur « oid ») ; la correspondance avec un profil
// NetPrint et l'ouverture de la session NetPrint.Session sont faites plus haut. Aucun contrôle d'AMR : l'authentification
// multifacteur relève de l'accès conditionnel du client, pas de NetPrint.

// IbmI : connexion actuelle seule (rien ne change) ; Mixte : IBM i et Microsoft ; Entra : Microsoft seul
public enum ModeConnexion { IbmI, Mixte, Entra }

// Authentification:Mode (insensible à la casse, IbmI si absent ou vide, démarrage refusé si inconnu), Entra:ClientId. Le secret
// (Entra:SecretClient, développement) et l'empreinte du certificat (Entra:Certificat, production) ne sont lus qu'à
// l'enregistrement du schéma.
public sealed record ReglagesEntra(ModeConnexion Mode, string ClientId, TimeSpan Revalidation)
{
    public static readonly TimeSpan RevalidationParDefaut = TimeSpan.FromMinutes(15);

    public static ReglagesEntra Lire(IConfiguration config) =>
        new(LireMode(config["Authentification:Mode"]), config["Entra:ClientId"]?.Trim() ?? "", RevalidationParDefaut);

    // Seuls les noms du mode sont acceptés : pas de nombre (« 7 »), ni de liste (« IbmI,Entra ») qu'Enum.TryParse laisserait
    // passer. Une faute de frappe ne doit pas ramener silencieusement au mode IbmI.
    public static ModeConnexion LireMode(string? valeur)
    {
        var texte = valeur?.Trim();
        if (string.IsNullOrEmpty(texte)) return ModeConnexion.IbmI;
        foreach (var nom in Enum.GetNames<ModeConnexion>())
            if (string.Equals(nom, texte, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<ModeConnexion>(nom);
        throw new InvalidOperationException($"Authentification:Mode inconnu : « {texte} » (IbmI, Mixte ou Entra).");
    }

    public bool EntraActif => Mode != ModeConnexion.IbmI;
}

// Un GUID est toujours comparé sous une seule forme : format « D », minuscules, sans espaces
public static class GuidsEntra
{
    public static string? Normaliser(string? saisie) =>
        Guid.TryParseExact(saisie?.Trim(), "D", out var guid) ? guid.ToString("D") : null;
}

// Identité prouvée par Microsoft : organisation (tid), utilisateur (oid) et nom d'affichage (name, sinon preferred_username)
public sealed record IdentiteEntra(string Tenant, string Objet, string Nom)
{
    private const string TenantLong = "http://schemas.microsoft.com/identity/claims/tenantid";
    private const string ObjetLong = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    private const string NomLong = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name";

    // null si l'organisation ou l'utilisateur est absent ou n'est pas un GUID
    public static IdentiteEntra? Lire(ClaimsPrincipal externe)
    {
        var tenant = GuidsEntra.Normaliser(Premier(externe, "tid", TenantLong));
        var objet = GuidsEntra.Normaliser(Premier(externe, "oid", ObjetLong));
        if (tenant is null || objet is null) return null;
        var nom = Premier(externe, "name", NomLong, "preferred_username") ?? "";
        return new IdentiteEntra(tenant, objet, nom);
    }

    private static string? Premier(ClaimsPrincipal p, params string[] types)
    {
        foreach (var type in types)
        {
            var valeur = p.FindFirst(type)?.Value;
            if (!string.IsNullOrWhiteSpace(valeur)) return valeur;
        }
        return null;
    }
}

public static class ConnexionEntra
{
    public const string Schema = "Entra";                  // OpenID Connect
    public const string SchemaExterne = "Entra.Externe";   // cookie temporaire du retour de Microsoft
    public const string Autorite = "https://login.microsoftonline.com/";

    // Enregistre ReglagesEntra (toujours) et, si le mode n'est pas IbmI, le schéma OpenID Connect. Le schéma par défaut reste
    // le cookie NetPrint : les écrans continuent de rediriger vers /connexion.
    public static WebApplicationBuilder AjouterConnexionEntra(this WebApplicationBuilder builder, ReglagesEntra reglages)
    {
        builder.Services.AddSingleton(reglages);
        // Annuaire Microsoft (écran d'administration) : déclaré dans tous les modes, Disponible faux en mode IbmI
        builder.Services.AddHttpClient(AnnuaireEntra.NomClientHttp, c => c.Timeout = TimeSpan.FromSeconds(20));
        builder.Services.AddScoped<IAnnuaireEntra, AnnuaireEntraGraph>();
        if (!reglages.EntraActif) return builder;

        var config = builder.Configuration;
        var empreinte = config["Entra:Certificat"]?.Trim();
        var secret = config["Entra:SecretClient"];
        if (string.IsNullOrWhiteSpace(reglages.ClientId))
            throw new InvalidOperationException("Connexion Microsoft Entra ID activée (Authentification:Mode) mais Entra:ClientId n'est pas renseigné.");
        if (string.IsNullOrWhiteSpace(empreinte) && string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException("Connexion Microsoft Entra ID activée (Authentification:Mode) mais ni Entra:Certificat (production) ni Entra:SecretClient (développement) n'est renseigné.");
        var secure = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        builder.Services.AddAuthentication()
            .AddMicrosoftIdentityWebApp(
                o =>
                {
                    o.Instance = Autorite;
                    o.TenantId = "organizations";   // multi-organisations : la liste autorisée (PRTENTT) est contrôlée au retour
                    o.ClientId = reglages.ClientId;
                    o.ClientCredentials = !string.IsNullOrWhiteSpace(empreinte)
                        ? [new CredentialDescription
                        {
                            SourceType = CredentialSource.StoreWithThumbprint,
                            CertificateStorePath = "LocalMachine/My",
                            CertificateThumbprint = empreinte,
                        }]
                        : [new CredentialDescription { SourceType = CredentialSource.ClientSecret, ClientSecret = secret }];
                    o.Events.OnRemoteFailure = EchecMicrosoftAsync;
                },
                c =>
                {
                    c.Cookie.Name = SchemaExterne;
                    c.Cookie.HttpOnly = true;
                    c.Cookie.SameSite = SameSiteMode.Lax;   // posé sur /signin-oidc, renvoyé après la navigation venue de Microsoft
                    c.Cookie.SecurePolicy = secure;
                    c.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                    c.SlidingExpiration = false;
                },
                openIdConnectScheme: Schema,
                cookieScheme: SchemaExterne)
            .EnableTokenAcquisitionToCallDownstreamApi([])   // Graph (annuaire, AnnuaireEntra) : consentement incrémental
            .AddInMemoryTokenCaches();
        return builder;
    }

    public const string MessageEchecMicrosoft = "La connexion Microsoft n'a pas abouti : réessayez.";

    // Échec au retour de Microsoft (annulation « access_denied », cookie de corrélation expiré…) : retour à la page de
    // connexion avec un message, au lieu de la page d'erreur générique. Seul le message de l'échec est journalisé (pas de jeton).
    public static Task EchecMicrosoftAsync(RemoteFailureContext c)
    {
        c.HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(typeof(ConnexionEntra).FullName!)
            .LogWarning("Connexion Microsoft en échec au retour : {Message}", c.Failure?.Message);
        c.Response.Redirect($"{c.Request.PathBase}{AuthentificationNetPrint.PageConnexion}?erreur={Uri.EscapeDataString(MessageEchecMicrosoft)}");
        c.HandleResponse();
        return Task.CompletedTask;
    }
}
