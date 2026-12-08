using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// Connexion d'un opérateur sur la tablette (PPGlogin) : compte des terminaux USERS_TAB (login, mot de passe MD5), décision
// de Julien du 07/12/2026. Appelée par la page de connexion de l'atelier (EndpointsAtelier de NetPrint.Web) avant
// l'ouverture de la session ; la société est contrôlée par l'appelant (AA0007).
public interface IComptesAtelier
{
    // Erreur (message pour l'opérateur), sinon le nom de l'utilisateur. Le mot de passe n'est jamais journalisé.
    Task<(string? Erreur, string Nom)> ConnecterAsync(string login, string motDePasse, int societe, CancellationToken ct = default);
}

internal sealed class ComptesAtelier(AtelierDb2 db, ILogger<ComptesAtelier> log) : IComptesAtelier
{
    public async Task<(string? Erreur, string Nom)> ConnecterAsync(string login, string motDePasse, int societe, CancellationToken ct = default)
    {
        try
        {
            await using var cnx = await db.OuvrirAsync(ct);
            if (await db.VerifierAsync(cnx, login, motDePasse, ct) is not { } compte)
            {
                log.LogWarning("Atelier : échec de connexion de {Login}", login);
                return ("Utilisateur ou mot de passe incorrect.", "");
            }
            if (compte.Droits.Count == 0)
                return ($"Aucune fonction n'est autorisée à {login} (droits AUTO_* de USERS_TAB).", "");
            // Le dépôt de réception doit exister, comme dans PPGlogin (jointure B100F)
            var depot = await AtelierService.DepotReceptionAsync(db, cnx, societe, ct);
            if (depot > 0 && await db.NomDepotAsync(cnx, societe, depot, ct) == "")
                return ($"Le dépôt de réception {depot} du paramétrage de l'atelier n'existe pas dans la société {societe}.", "");
            try
            {
                await db.DerniereConnexionAsync(cnx, login, ct);
            }
            catch (Exception ex)
            {
                // Comme le PHP : la connexion n'en dépend pas
                log.LogWarning(ex, "Atelier : date de dernière connexion de {Login} non écrite", login);
            }
            return (null, compte.Nom);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Atelier : connexion de {Login} impossible", login);
            return ("Connexion impossible pour l'instant. Réessayez dans quelques instants.", "");
        }
    }
}
