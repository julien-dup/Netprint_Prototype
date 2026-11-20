using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Parametres;

// =====================================================================
// Paramètres de l'application (tables SAASPARDEF / SAASPARVAL de NP11F, créées par Julien le 20/10) : remplacent les fichiers
// .ini des postes WinDev (répertoires des PDF…). Définition (domaine, clé, libellé, valeur par défaut PADEF, niveau PANIV :
// S société) ; valeur par société (et profil PAUSER éventuel) dans SAASPARVAL.
// Lecture : valeur du profil de la session, sinon de la société (PAUSER à blanc), sinon valeur par défaut ; null si rien ou
// si le paramètre n'est pas défini.
// =====================================================================
public interface IParametresSaas
{
    Task<string?> LireAsync(string domaine, string cle, CancellationToken ct = default);

    // Valeur de la société de la session (PAUSER à blanc) : remplacée si elle existe, créée sinon (PADMOD / PAUMOD tenus).
    // Recette du 20/11 : marges des offres, saisies dans l'application au lieu d'Offre.ini.
    Task EcrireAsync(string domaine, string cle, string valeur, CancellationToken ct = default);
}

internal sealed class ParametresSaasDb2(IConfiguration config, IUtilisateurCourant utilisateur) : IParametresSaas
{
    public async Task<string?> LireAsync(string domaine, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var b = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT COALESCE(
                     (SELECT v.PAVAL FROM {b}.SAASPARVAL v WHERE v.RSOC = ? AND v.PADOM = d.PADOM AND v.PACLE = d.PACLE AND v.PAUSER IN (?, ' ')
                      ORDER BY CASE WHEN v.PAUSER = ' ' THEN 1 ELSE 0 END FETCH FIRST 1 ROW ONLY),
                     d.PADEF)
            FROM {b}.SAASPARDEF d WHERE d.PADOM = ? AND d.PACLE = ?
            """;
        cmd.Parameters.Valeur(u.Societe);
        cmd.Parameters.Valeur(u.Profil);
        cmd.Parameters.Valeur(domaine);
        cmd.Parameters.Valeur(cle);
        var res = await cmd.ExecuteScalarAsync(ct);
        return res is null or DBNull ? null : Convert.ToString(res)!.Trim() is { Length: > 0 } v ? v : null;
    }

    public async Task EcrireAsync(string domaine, string cle, string valeur, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var b = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using (var maj = cnx.CreateCommand())
        {
            maj.CommandText = $"""
                UPDATE {b}.SAASPARVAL SET PAVAL = ?, PADMOD = CURRENT TIMESTAMP, PAUMOD = ?
                WHERE RSOC = ? AND PADOM = ? AND PACLE = ? AND PAUSER = ' '
                """;
            maj.Parameters.Valeur(valeur);
            maj.Parameters.Valeur(u.Profil);
            maj.Parameters.Valeur(u.Societe);
            maj.Parameters.Valeur(domaine);
            maj.Parameters.Valeur(cle);
            if (await maj.ExecuteNonQueryAsync(ct) > 0) return;
        }
        await using var ajout = cnx.CreateCommand();
        ajout.CommandText = $"""
            INSERT INTO {b}.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD)
            VALUES (?, ?, ?, ' ', ?, CURRENT TIMESTAMP, ?)
            """;
        ajout.Parameters.Valeur(u.Societe);
        ajout.Parameters.Valeur(domaine);
        ajout.Parameters.Valeur(cle);
        ajout.Parameters.Valeur(valeur);
        ajout.Parameters.Valeur(u.Profil);
        await ajout.ExecuteNonQueryAsync(ct);
    }
}
