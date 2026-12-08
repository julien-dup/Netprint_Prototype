using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Services;

// Connexion d'un opérateur sur la tablette (login des contrôleurs PHP) : compte des terminaux USERS_TAB (login, mot de passe
// MD5), décision de Julien du 07/12/2026, puis versions de tablette ouvertes (paramètre ATELIER / VERSIONS de la société et
// droits AUTO_*, conception § 6.4). Appelée par la page de connexion de l'atelier (EndpointsAtelier de NetPrint.Web) avant
// l'ouverture de la session ; la société est contrôlée par l'appelant (AA0007).
public interface IComptesAtelier
{
    // Erreur (message pour l'opérateur), sinon le nom de l'utilisateur et ses versions (au moins une). Le mot de passe
    // n'est jamais journalisé.
    Task<(string? Erreur, string Nom, IReadOnlyList<VersionAtelier> Versions)> ConnecterAsync(
        string login, string motDePasse, int societe, CancellationToken ct = default);

    // Versions ouvertes à un opérateur déjà connecté (choix de l'application) ; vide si le compte n'existe plus
    Task<IReadOnlyList<VersionAtelier>> VersionsAsync(string login, int societe, CancellationToken ct = default);
}

internal sealed class ComptesAtelier(AtelierDb2 db, VersionsDeclarees declarees, IServiceProvider services,
    ILogger<ComptesAtelier> log) : IComptesAtelier
{
    public async Task<(string? Erreur, string Nom, IReadOnlyList<VersionAtelier> Versions)> ConnecterAsync(
        string login, string motDePasse, int societe, CancellationToken ct = default)
    {
        try
        {
            await using var cnx = await db.OuvrirAsync(ct);
            if (await db.VerifierAsync(cnx, login, motDePasse, ct) is not { } compte)
            {
                log.LogWarning("Atelier : échec de connexion de {Login}", login);
                return ("Utilisateur ou mot de passe incorrect.", "", []);
            }
            if (compte.Droits.Count == 0)
                return ($"Aucune fonction n'est autorisée à {login} (droits AUTO_* de USERS_TAB).", "", []);
            var parametre = await db.ParametreAsync(cnx, societe, ParametresTablette.Versions, ct);
            if (string.IsNullOrWhiteSpace(parametre))
                return ($"Aucune application de tablette n'est paramétrée pour la société {societe} (paramètre {ParametresTablette.Domaine} / {ParametresTablette.Versions}).", "", []);
            var versions = Autorisees(parametre, compte, societe);
            if (versions.Count == 0)
                return ($"Aucune fonction des applications de tablette de la société {societe} n'est autorisée à {login} (droits AUTO_* de USERS_TAB).", "", []);
            // Contrôles propres aux versions (PPG : dépôt de réception, comme PPGlogin)
            foreach (var version in versions)
                if (services.GetKeyedService<IControleConnexionAtelier>(version.Code) is { } controle
                    && await controle.ControlerAsync(societe, ct) is { } refus)
                    return (refus, "", []);
            try
            {
                await db.DerniereConnexionAsync(cnx, login, ct);
            }
            catch (Exception ex)
            {
                // Comme le PHP : la connexion n'en dépend pas
                log.LogWarning(ex, "Atelier : date de dernière connexion de {Login} non écrite", login);
            }
            return (null, compte.Nom, versions);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Atelier : connexion de {Login} impossible", login);
            return ("Connexion impossible pour l'instant. Réessayez dans quelques instants.", "", []);
        }
    }

    public async Task<IReadOnlyList<VersionAtelier>> VersionsAsync(string login, int societe, CancellationToken ct = default)
    {
        await using var cnx = await db.OuvrirAsync(ct);
        if (await db.CompteAsync(cnx, login, ct) is not { } compte) return [];
        return Autorisees(await db.ParametreAsync(cnx, societe, ParametresTablette.Versions, ct), compte, societe);
    }

    private IReadOnlyList<VersionAtelier> Autorisees(string? parametre, CompteAtelier compte, int societe) =>
        VersionsAtelier.Autorisees(parametre, declarees.Toutes, compte.Droits,
            code => log.LogWarning("Atelier : version {Code} inconnue dans le paramètre ATELIER / VERSIONS de la société {Societe}",
                code, societe));
}
