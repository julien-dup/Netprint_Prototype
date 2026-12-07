using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NetPrint.Socle.Session;

// Revérification d'une session ouverte par Microsoft Entra ID (spec 2026-12-04-connexion-entra-id-design, § 5.3) :
// toutes les 15 minutes, l'organisation doit rester active et la correspondance mener au même profil, toujours déclaré
// et autorisé sur la société de la session. Le Socle ne voit pas le Noyau : le contrôle est fourni par IControleSessionEntra.
public interface IControleSessionEntra
{
    // false : la session ne doit plus durer. Une exception (DB2 injoignable) laisse la session telle quelle.
    Task<bool> ToujoursAutoriseeAsync(IdentiteEntra id, string profil, int societe, CancellationToken ct = default);
}

public static class RevalidationSession
{
    // null (claim absent ou illisible) : à vérifier tout de suite
    public static bool EstDue(DateTimeOffset? verifieLe, DateTimeOffset maintenant, TimeSpan intervalle) =>
        verifieLe is null || maintenant - verifieLe.Value > intervalle;

    // À brancher sur CookieAuthenticationEvents.OnValidatePrincipal. Les sessions IBM i et atelier (sans identité Entra)
    // ne touchent jamais DB2 ici.
    public static async Task ValiderAsync(CookieValidatePrincipalContext c)
    {
        if (c.Principal?.IdentiteEntraSession() is not { } id) return;
        var services = c.HttpContext.RequestServices;
        if (services.GetService<IControleSessionEntra>() is not { } controle) return;   // IbmI, démonstration

        var temps = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var intervalle = services.GetService<ReglagesEntra>()?.Revalidation ?? ReglagesEntra.RevalidationParDefaut;
        var maintenant = temps.GetUtcNow();
        if (!EstDue(LireVerifieLe(c.Principal), maintenant, intervalle)) return;

        var journal = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(RevalidationSession).FullName!);
        var profil = c.Principal.Profil();
        bool autorisee;
        try
        {
            autorisee = await controle.ToujoursAutoriseeAsync(id, profil, c.Principal.Societe(), c.HttpContext.RequestAborted);
        }
        catch (OperationCanceledException) when (c.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Lecture impossible : on laisse la session, verifieLe n'est pas mis à jour (nouvel essai à la requête suivante)
            journal?.LogError(ex, "Revérification de la session Entra de {Profil} impossible : session conservée", profil);
            return;
        }

        if (!autorisee)
        {
            journal?.LogInformation("Session Entra de {Profil} coupée : {Raison}", profil, "accès retiré ou modifié");
            c.RejectPrincipal();
            await c.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        var identite = (ClaimsIdentity)c.Principal.Identity!;
        foreach (var ancien in identite.FindAll(SessionNetPrint.ClaimVerifieLe).ToList()) identite.RemoveClaim(ancien);
        identite.AddClaim(new Claim(SessionNetPrint.ClaimVerifieLe, maintenant.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)));
        c.ReplacePrincipal(c.Principal);
        c.ShouldRenew = true;
    }

    private static DateTimeOffset? LireVerifieLe(ClaimsPrincipal p) =>
        DateTimeOffset.TryParse(p.FindFirst(SessionNetPrint.ClaimVerifieLe)?.Value, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var d) ? d : null;
}
