using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetPrint.Socle.Session;

namespace NetPrint.Socle.Tests;

// Connexion Microsoft Entra ID (Socle) : lecture des réglages, de l'identité externe et des claims de session.
public class ConnexionEntraTests
{
    private const string Tenant = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Objet = "a1b2c3d4-0000-4000-8000-000000000001";

    private static ClaimsPrincipal Externe(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, "Entra.Externe"));

    [Fact]
    public void Lire_identite_claims_courts()
    {
        var id = IdentiteEntra.Lire(Externe(
            new Claim("tid", " " + Tenant.ToUpperInvariant() + " "), new Claim("oid", Objet.ToUpperInvariant()), new Claim("name", "Jeanne Martin")));
        Assert.Equal(new IdentiteEntra(Tenant, Objet, "Jeanne Martin"), id);
    }

    [Fact]
    public void Lire_identite_claims_longs()
    {
        var id = IdentiteEntra.Lire(Externe(
            new Claim("http://schemas.microsoft.com/identity/claims/tenantid", Tenant),
            new Claim("http://schemas.microsoft.com/identity/claims/objectidentifier", Objet),
            new Claim("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name", "Jeanne Martin")));
        Assert.Equal(new IdentiteEntra(Tenant, Objet, "Jeanne Martin"), id);
    }

    [Fact]
    public void Lire_identite_nom_de_repli_preferred_username()
    {
        var id = IdentiteEntra.Lire(Externe(
            new Claim("tid", Tenant), new Claim("oid", Objet), new Claim("preferred_username", "jm@client.fr")));
        Assert.Equal("jm@client.fr", id?.Nom);
    }

    [Fact]
    public void Lire_identite_sans_oid_donne_null()
    {
        Assert.Null(IdentiteEntra.Lire(Externe(new Claim("tid", Tenant), new Claim("name", "X"))));
    }

    [Fact]
    public void Lire_identite_avec_guid_invalide_donne_null()
    {
        Assert.Null(IdentiteEntra.Lire(Externe(new Claim("tid", "pas-un-guid"), new Claim("oid", Objet))));
    }

    [Fact]
    public void Reglages_par_defaut_mode_IbmI()
    {
        var r = ReglagesEntra.Lire(new ConfigurationBuilder().Build());
        Assert.Equal(ModeConnexion.IbmI, r.Mode);
        Assert.False(r.EntraActif);
        Assert.Equal(TimeSpan.FromMinutes(15), r.Revalidation);
    }

    [Theory]
    [InlineData("mixte", ModeConnexion.Mixte)]
    [InlineData("ENTRA", ModeConnexion.Entra)]
    [InlineData(" ibmi ", ModeConnexion.IbmI)]
    [InlineData("", ModeConnexion.IbmI)]
    [InlineData("   ", ModeConnexion.IbmI)]
    public void Reglages_mode_insensible_a_la_casse(string valeur, ModeConnexion attendu)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Authentification:Mode"] = valeur, ["Entra:ClientId"] = "abc" }).Build();
        var r = ReglagesEntra.Lire(config);
        Assert.Equal(attendu, r.Mode);
        Assert.Equal("abc", r.ClientId);
        Assert.Equal(attendu != ModeConnexion.IbmI, r.EntraActif);
    }

    // Une faute de frappe ne ramène plus silencieusement au mode IbmI : le démarrage échoue
    [Theory]
    [InlineData("n'importe quoi")]
    [InlineData("Entr")]
    [InlineData("7")]
    [InlineData("1")]
    [InlineData("IbmI,Entra")]
    public void Reglages_mode_inconnu_echoue_au_demarrage(string valeur)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Authentification:Mode"] = valeur }).Build();
        var e = Assert.Throws<InvalidOperationException>(() => ReglagesEntra.Lire(config));
        Assert.Contains("Authentification:Mode inconnu", e.Message);
        Assert.Contains("IbmI, Mixte ou Entra", e.Message);
    }

    [Fact]
    public async Task Session_porte_tid_et_oid()
    {
        ClaimsPrincipal? ouvert = null;
        AuthenticationProperties? proprietes = null;
        var auth = new FauxService((p, pr) => { ouvert = p; proprietes = pr; });
        var services = new ServiceCollection().AddSingleton<IAuthenticationService>(auth).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var identite = new IdentiteEntra(Tenant, Objet, "Jeanne Martin");

        await SessionNetPrint.OuvrirAsync(http, new UtilisateurConnecte("JMARTIN", 8, "Soc", 411000), false, entra: identite);

        Assert.NotNull(ouvert);
        var lue = ouvert.IdentiteEntraSession();
        Assert.Equal(Tenant, lue?.Tenant);
        Assert.Equal(Objet, lue?.Objet);
        Assert.Equal(Tenant, ouvert.FindFirstValue(SessionNetPrint.ClaimTenant));
        // Date de vérification dans les propriétés du cookie, jamais dans les claims (jeton anti-falsification)
        Assert.DoesNotContain(ouvert.Claims, c => c.Type.Contains("verifie", StringComparison.OrdinalIgnoreCase));
        var le = SessionNetPrint.LireVerifieLe(proprietes);
        Assert.NotNull(le);
        Assert.True(DateTimeOffset.UtcNow - le.Value < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Session_ibmi_sans_identite_entra()
    {
        ClaimsPrincipal? ouvert = null;
        AuthenticationProperties? proprietes = null;
        var services = new ServiceCollection()
            .AddSingleton<IAuthenticationService>(new FauxService((p, pr) => { ouvert = p; proprietes = pr; })).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };

        await SessionNetPrint.OuvrirAsync(http, new UtilisateurConnecte("JMARTIN", 8, "Soc", 411000), false);

        Assert.Null(ouvert!.IdentiteEntraSession());
        Assert.Null(SessionNetPrint.LireVerifieLe(proprietes));
    }

    [Fact]
    public async Task Mode_IbmI_n_enregistre_aucun_schema_Entra()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AjouterSocle();
        using var app = builder.Build();

        var schemas = app.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Null(await schemas.GetSchemeAsync(ConnexionEntra.Schema));
        Assert.Null(await schemas.GetSchemeAsync(ConnexionEntra.SchemaExterne));
        Assert.False(app.Services.GetRequiredService<ReglagesEntra>().EntraActif);
    }

    [Fact]
    public async Task Mode_Entra_ajoute_les_schemas_sans_remplacer_le_defaut()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["Authentification:Mode"] = "Entra", ["Entra:ClientId"] = Objet, ["Entra:SecretClient"] = "secret-d-essai" });
        builder.AjouterSocle();
        using var app = builder.Build();

        var schemas = app.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, (await schemas.GetDefaultChallengeSchemeAsync())!.Name);
        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, (await schemas.GetDefaultAuthenticateSchemeAsync())!.Name);
        Assert.NotNull(await schemas.GetSchemeAsync(ConnexionEntra.Schema));
        Assert.NotNull(await schemas.GetSchemeAsync(ConnexionEntra.SchemaExterne));

        var cookie = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(ConnexionEntra.SchemaExterne);
        Assert.Equal(SameSiteMode.Lax, cookie.Cookie.SameSite);
        Assert.True(cookie.Cookie.HttpOnly);
        Assert.Equal(TimeSpan.FromMinutes(10), cookie.ExpireTimeSpan);
        Assert.False(cookie.SlidingExpiration);
        Assert.NotNull(app.Services.GetService<ReglagesEntra>());
    }

    [Fact]
    public async Task Echec_chez_Microsoft_renvoie_a_la_connexion_avec_un_message()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["Authentification:Mode"] = "Mixte", ["Entra:ClientId"] = Objet, ["Entra:SecretClient"] = "secret-d-essai" });
        builder.AjouterSocle();
        using var app = builder.Build();

        var oidc = app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(ConnexionEntra.Schema);
        var schema = (await app.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync(ConnexionEntra.Schema))!;
        var http = new DefaultHttpContext { RequestServices = app.Services };
        var contexte = new RemoteFailureContext(http, schema, oidc, new Exception("access_denied: l'utilisateur a annulé"));

        await oidc.Events.OnRemoteFailure(contexte);

        Assert.True(contexte.Result?.Handled);
        Assert.Equal(StatusCodes.Status302Found, http.Response.StatusCode);
        var adresse = http.Response.Headers.Location.ToString();
        Assert.StartsWith(AuthentificationNetPrint.PageConnexion + "?erreur=", adresse);
        Assert.Contains(Uri.EscapeDataString("La connexion Microsoft n'a pas abouti"), adresse);
    }

    [Theory]
    [InlineData("", "secret")]
    [InlineData("   ", "secret")]
    public void Mode_Entra_sans_ClientId_echoue_au_demarrage(string clientId, string secret)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["Authentification:Mode"] = "Mixte", ["Entra:ClientId"] = clientId, ["Entra:SecretClient"] = secret });
        var e = Assert.Throws<InvalidOperationException>(() => builder.AjouterSocle());
        Assert.Contains("Entra:ClientId", e.Message);
    }

    [Fact]
    public void Mode_Entra_sans_certificat_ni_secret_echoue_au_demarrage()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["Authentification:Mode"] = "Entra", ["Entra:ClientId"] = Objet });
        var e = Assert.Throws<InvalidOperationException>(() => builder.AjouterSocle());
        Assert.Contains("Entra:Certificat", e.Message);
    }
    private sealed class FauxService(Action<ClaimsPrincipal, AuthenticationProperties?> surOuverture) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        { surOuverture(principal, properties); return Task.CompletedTask; }
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
}
