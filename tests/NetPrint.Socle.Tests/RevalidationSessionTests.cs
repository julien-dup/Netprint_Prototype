using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NetPrint.Socle.Session;

namespace NetPrint.Socle.Tests;

// Revérification des sessions Entra ID toutes les 15 minutes (spec 2026-12-04, § 5.3) : échéance et branchement sur le cookie.
public class RevalidationSessionTests
{
    private const string Tenant = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Objet = "a1b2c3d4-0000-4000-8000-000000000001";
    private static readonly DateTimeOffset T = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Quinze = TimeSpan.FromMinutes(15);

    [Fact]
    public void Due_apres_15_minutes()
    {
        Assert.True(RevalidationSession.EstDue(T, T + Quinze + TimeSpan.FromSeconds(1), Quinze));
        Assert.False(RevalidationSession.EstDue(T, T + TimeSpan.FromMinutes(14), Quinze));
        Assert.True(RevalidationSession.EstDue(null, T, Quinze));
    }

    private sealed class Horloge(DateTimeOffset maintenant) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => maintenant;
    }

    private sealed class ControleFactice(Func<Task<bool>> reponse) : IControleSessionEntra
    {
        public int Appels;
        public Task<bool> ToujoursAutoriseeAsync(IdentiteEntra id, string profil, int societe, CancellationToken ct = default)
        {
            Appels++;
            return reponse();
        }
    }

    private static ClaimsPrincipal Session(bool entra, DateTimeOffset? verifieLe)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "JEAN"), new(SessionNetPrint.ClaimSociete, "8") };
        if (entra)
        {
            claims.Add(new Claim(SessionNetPrint.ClaimTenant, Tenant));
            claims.Add(new Claim(SessionNetPrint.ClaimObjet, Objet));
            if (verifieLe is { } v) claims.Add(new Claim(SessionNetPrint.ClaimVerifieLe, v.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    private static async Task<CookieValidatePrincipalContext> Valider(ClaimsPrincipal session, ControleFactice? controle,
        DateTimeOffset maintenant)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        services.AddSingleton<TimeProvider>(new Horloge(maintenant));
        if (controle is not null) services.AddSingleton<IControleSessionEntra>(controle);
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var scheme = new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(session, CookieAuthenticationDefaults.AuthenticationScheme);
        var contexte = new CookieValidatePrincipalContext(http, scheme, new CookieAuthenticationOptions(), ticket);
        await RevalidationSession.ValiderAsync(contexte);
        return contexte;
    }

    [Fact]
    public async Task Session_IBMi_ou_atelier_jamais_controlee()
    {
        var controle = new ControleFactice(() => Task.FromResult(false));
        var c = await Valider(Session(entra: false, null), controle, T);
        Assert.Equal(0, controle.Appels);
        Assert.NotNull(c.Principal);
    }

    [Fact]
    public async Task Pas_de_controle_enregistre_session_laissee()
    {
        var c = await Valider(Session(true, T.AddHours(-1)), null, T);
        Assert.NotNull(c.Principal);
    }

    [Fact]
    public async Task Pas_encore_due_pas_de_controle()
    {
        var controle = new ControleFactice(() => Task.FromResult(false));
        var c = await Valider(Session(true, T.AddMinutes(-14)), controle, T);
        Assert.Equal(0, controle.Appels);
        Assert.NotNull(c.Principal);
        Assert.False(c.ShouldRenew);
    }

    [Fact]
    public async Task Due_et_autorisee_met_verifieLe_a_jour_et_renouvelle()
    {
        var controle = new ControleFactice(() => Task.FromResult(true));
        var c = await Valider(Session(true, T.AddMinutes(-16)), controle, T);
        Assert.Equal(1, controle.Appels);
        Assert.True(c.ShouldRenew);
        Assert.NotNull(c.Principal);
        var claims = c.Principal.FindAll(SessionNetPrint.ClaimVerifieLe).ToList();
        Assert.Single(claims);
        Assert.Equal(T, DateTimeOffset.Parse(claims[0].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    [Fact]
    public async Task Due_et_refusee_coupe_la_session()
    {
        var controle = new ControleFactice(() => Task.FromResult(false));
        var c = await Valider(Session(true, T.AddMinutes(-16)), controle, T);
        Assert.Null(c.Principal);
        Assert.False(c.ShouldRenew);
    }

    [Fact]
    public async Task Panne_de_lecture_session_conservee_sans_mise_a_jour()
    {
        var ancien = T.AddMinutes(-16);
        var controle = new ControleFactice(() => throw new InvalidOperationException("DB2 injoignable"));
        var c = await Valider(Session(true, ancien), controle, T);
        Assert.Equal(1, controle.Appels);
        Assert.NotNull(c.Principal);
        Assert.False(c.ShouldRenew);
        Assert.Equal(ancien, DateTimeOffset.Parse(c.Principal.FindFirst(SessionNetPrint.ClaimVerifieLe)!.Value,
            CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }
}
