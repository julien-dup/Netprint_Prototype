using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.Services;

// Version de tablette de la requête en cours (conception § 6.3 et 6.4) : celle de la session, si elle est encore ouverte à
// l'opérateur (paramètre ATELIER / VERSIONS de la société et droits AUTO_*) ; sans version dans la session (tablette
// connectée avant le lot S0, ou choix pas encore fait), la seule version ouverte s'il n'y en a qu'une ; sinon aucune.
public interface IVersionCourante
{
    // Version de la requête (lue une fois par requête) ; null : aucune (choix à faire, ou version retirée de la société)
    Task<VersionAtelier?> LireAsync(CancellationToken ct = default);

    // Versions ouvertes à l'opérateur de la session, dans l'ordre du paramètre de la société
    Task<IReadOnlyList<VersionAtelier>> AutoriseesAsync(CancellationToken ct = default);

    // Version déjà lue par LireAsync dans cette requête (UseVersionAtelier la lit en tête des appels à l'API) : sert à
    // choisir l'implémentation d'une opération (AddOperationAtelier), qui ne peut pas attendre une lecture en base
    VersionAtelier? Chargee { get; }
}

internal sealed class VersionCourante(IHttpContextAccessor http, AtelierDb2 db, VersionsDeclarees declarees,
    ILogger<VersionCourante> log) : IVersionCourante
{
    private Task<IReadOnlyList<VersionAtelier>>? autorisees;
    private Task<VersionAtelier?>? version;

    public VersionAtelier? Chargee =>
        version is { IsCompletedSuccessfully: true } v ? v.Result : null;

    public Task<IReadOnlyList<VersionAtelier>> AutoriseesAsync(CancellationToken ct = default) =>
        autorisees ??= LireAutoriseesAsync(ct);

    public Task<VersionAtelier?> LireAsync(CancellationToken ct = default) =>
        version ??= LireVersionAsync(ct);

    private async Task<VersionAtelier?> LireVersionAsync(CancellationToken ct) =>
        Choisir(Utilisateur.VersionAtelier(), await AutoriseesAsync(ct));

    private ClaimsPrincipal Utilisateur => http.HttpContext?.User ?? new ClaimsPrincipal();

    private async Task<IReadOnlyList<VersionAtelier>> LireAutoriseesAsync(CancellationToken ct)
    {
        var u = Utilisateur;
        if (!u.EstPosteAtelier()) return [];
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await db.CompteAsync(cnx, u.Profil(), ct);
        if (compte is null) return [];
        var parametre = await db.ParametreAsync(cnx, u.Societe(), ParametresTablette.Versions, ct);
        return VersionsAtelier.Autorisees(parametre, declarees.Toutes, compte.Droits,
            code => log.LogWarning("Atelier : version {Code} inconnue dans le paramètre ATELIER / VERSIONS de la société {Societe}",
                code, u.Societe()));
    }

    // Version de la session parmi les versions ouvertes ; sans version dans la session : la seule ouverte, s'il n'y en a
    // qu'une (tablettes connectées avant le lot S0) ; version de la session retirée de la société : aucune
    public static VersionAtelier? Choisir(string codeSession, IReadOnlyList<VersionAtelier> autorisees) =>
        codeSession != ""
            ? autorisees.FirstOrDefault(v => v.Code.Equals(codeSession, StringComparison.OrdinalIgnoreCase))
            : autorisees.Count == 1 ? autorisees[0] : null;
}
