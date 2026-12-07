using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web;

namespace NetPrint.Socle.Session;

// Utilisateur trouvé dans l'annuaire Microsoft de l'organisation de l'administrateur
public sealed record UtilisateurAnnuaire(string Objet, string Nom, string Adresse);

// Le droit délégué « User.ReadBasic.All » n'est pas encore accordé (ou le jeton de l'administrateur n'est plus en mémoire,
// après un redémarrage du serveur) : l'écran propose de relancer la connexion Microsoft avec ce droit (AnnuaireEntra.AdresseAutorisation).
public sealed class AutorisationAnnuaireRequise(Exception? cause = null)
    : Exception("La recherche dans l'annuaire Microsoft demande votre autorisation.", cause);

// =====================================================================
// Recherche dans l'annuaire Microsoft de l'organisation de l'administrateur (spec 2026-12-04, § 5.5) : Graph
// « GET /users?$search= », avec le jeton DE L'ADMINISTRATEUR (droit délégué User.ReadBasic.All, consentement incrémental),
// jamais un droit d'application sur l'annuaire. Disponible seulement en mode Mixte ou Entra ; une session ouverte par
// IBM i (support Axilog, mode démo) n'a pas d'identité Microsoft : l'écran passe alors à la saisie de l'objectId.
// Aucun jeton n'est jamais journalisé.
// =====================================================================
public interface IAnnuaireEntra
{
    // Schéma Microsoft enregistré (Authentification:Mode Mixte ou Entra) ; faux en mode IbmI (défaut, démo)
    bool Disponible { get; }

    // Identité Microsoft de la session de l'administrateur ; null pour une session IBM i (recherche impossible). La recherche
    // ne porte que sur SON organisation : Tenant est l'organisation à donner aux correspondances ajoutées par l'annuaire.
    Task<IdentiteEntra?> AdministrateurAsync();

    // 25 utilisateurs au plus ; AutorisationAnnuaireRequise si le droit délégué manque
    Task<IReadOnlyList<UtilisateurAnnuaire>> RechercherAsync(string texte, CancellationToken ct = default);
}

public static class AnnuaireEntra
{
    // Seul droit supplémentaire qu'on peut demander par /compte/entra?scope= (liste fermée)
    public const string Droit = "User.ReadBasic.All";
    public const string NomClientHttp = "Graph";
    public const int Maximum = 25;

    // Adresse Graph de la recherche : « displayName:texte » OU « mail:texte » ; les guillemets et barres obliques inverses de
    // la saisie sont échappés (sinon ils fermeraient la clause), puis toute la valeur est encodée pour l'URL
    public static string AdresseRecherche(string texte)
    {
        var t = texte.Trim().Replace("\\", "\\\\").Replace("\"", "\\\"");
        var recherche = $"\"displayName:{t}\" OR \"mail:{t}\"";
        return "https://graph.microsoft.com/v1.0/users?$search=" + Uri.EscapeDataString(recherche)
            + $"&$select=id,displayName,mail,userPrincipalName&$top={Maximum}";
    }

    // Relance de la connexion Microsoft avec le droit de l'annuaire, puis retour à l'écran
    public static string AdresseAutorisation(string retour) =>
        $"compte/entra?retour={Uri.EscapeDataString(AdresseRetour.Locale(retour))}&scope={Uri.EscapeDataString(Droit)}";

    // Droits demandés à Microsoft au départ de /compte/entra : ceux de la connexion, plus le droit de l'annuaire s'il est
    // demandé ; toute autre valeur est ignorée (null = droits habituels du schéma)
    public static IReadOnlyList<string>? DroitsDemandes(string? scope) =>
        scope == Droit ? ["openid", "profile", "offline_access", Droit] : null;

    // Réponse Graph { "value": [ { id, displayName, mail, userPrincipalName } ] } ; adresse = mail, sinon userPrincipalName
    public static IReadOnlyList<UtilisateurAnnuaire> Lire(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var liste = new List<UtilisateurAnnuaire>();
        if (!doc.RootElement.TryGetProperty("value", out var valeurs) || valeurs.ValueKind != JsonValueKind.Array) return liste;
        foreach (var v in valeurs.EnumerateArray())
        {
            var id = GuidsEntra.Normaliser(Texte(v, "id"));
            if (id is null) continue;
            var adresse = Texte(v, "mail") is { Length: > 0 } mail ? mail : Texte(v, "userPrincipalName") ?? "";
            liste.Add(new UtilisateurAnnuaire(id, Texte(v, "displayName") ?? "", adresse));
        }
        return liste;
    }

    private static string? Texte(JsonElement e, string nom) =>
        e.TryGetProperty(nom, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()?.Trim() : null;
}

internal sealed class AnnuaireEntraGraph(ReglagesEntra reglages, IServiceProvider services, IHttpContextAccessor http,
    IHttpClientFactory clients, ILogger<AnnuaireEntraGraph> log) : IAnnuaireEntra
{
    public bool Disponible => reglages.EntraActif;

    public async Task<IdentiteEntra?> AdministrateurAsync() => (await PrincipalAsync())?.IdentiteEntraSession();

    public async Task<IReadOnlyList<UtilisateurAnnuaire>> RechercherAsync(string texte, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(texte)) return [];
        var acquisition = Disponible ? services.GetService<ITokenAcquisition>() : null;
        if (acquisition is null)
            throw new InvalidOperationException("La recherche dans l'annuaire Microsoft n'est pas activée sur ce serveur NetPrint.");
        var id = await AdministrateurAsync()
            ?? throw new InvalidOperationException("La recherche dans l'annuaire demande une session ouverte par Microsoft.");

        string jeton;
        try
        {
            // Le cache de jetons de Microsoft.Identity.Web est rangé par compte Microsoft (« uid.utid ») : la session NetPrint
            // ne garde que l'organisation et l'utilisateur (tid, oid), qui sont ce compte pour un membre de l'organisation
            jeton = await acquisition.GetAccessTokenForUserAsync([AnnuaireEntra.Droit],
                authenticationScheme: ConnexionEntra.Schema, tenantId: id.Tenant, user: CompteMicrosoft(id));
        }
        catch (MicrosoftIdentityWebChallengeUserException ex) { throw new AutorisationAnnuaireRequise(ex); }
        catch (MsalUiRequiredException ex) { throw new AutorisationAnnuaireRequise(ex); }

        using var requete = new HttpRequestMessage(HttpMethod.Get, AnnuaireEntra.AdresseRecherche(texte));
        requete.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jeton);
        requete.Headers.Add("ConsistencyLevel", "eventual");
        using var reponse = await clients.CreateClient(AnnuaireEntra.NomClientHttp).SendAsync(requete, ct);
        if (!reponse.IsSuccessStatusCode)
        {
            log.LogWarning("Recherche dans l'annuaire Microsoft refusée par Graph : code {Code}", (int)reponse.StatusCode);
            throw new InvalidOperationException($"La recherche dans l'annuaire Microsoft a échoué (code {(int)reponse.StatusCode}).");
        }
        return AnnuaireEntra.Lire(await reponse.Content.ReadAsStringAsync(ct));
    }

    internal static ClaimsPrincipal CompteMicrosoft(IdentiteEntra id) => new(new ClaimsIdentity(
    [
        new Claim("uid", id.Objet), new Claim("utid", id.Tenant),
        new Claim("oid", id.Objet), new Claim("tid", id.Tenant),
    ], ConnexionEntra.Schema));

    // Écran Blazor : l'état d'authentification du circuit (le HttpContext n'y est pas fiable) ; sinon la requête HTTP
    private async Task<ClaimsPrincipal?> PrincipalAsync()
    {
        if (services.GetService<AuthenticationStateProvider>() is { } etat)
        {
            try { return (await etat.GetAuthenticationStateAsync()).User; }
            catch (InvalidOperationException) { }
        }
        return http.HttpContext?.User;
    }
}
