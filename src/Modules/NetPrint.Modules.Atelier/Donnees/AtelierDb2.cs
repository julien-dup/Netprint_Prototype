using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Atelier.Donnees;

// =====================================================================
// Socle de la tablette : lectures DB2 communes à toutes les versions (connexion, comptes des terminaux USERS_TAB,
// paramètres de la société). Requêtes reprises du service PHP rest_netprint (login des contrôleurs), mais paramétrées et
// limitées à la société de la session. Chaque famille en hérite pour ses propres lectures (ProduitsFinisDb2…).
// =====================================================================

// Compte d'un utilisateur des terminaux (USERS_TAB) : nom et droits AUTO_* à « O » (noms des droits des versions déclarées)
internal sealed record CompteAtelier(string Login, string Nom, IReadOnlyList<string> Droits);

internal partial class AtelierDb2(IConfiguration config, ILogger journal, VersionsDeclarees versions)
{
    protected string Bib => BaseDb2.Bibliotheque(config);

    // Bibliothèque des programmes de l'IBM i (STOREVNAV…), comme les sorties de fabrication
    protected string BibliothequePgm => BaseDb2.Bibliotheque(config["Db2:BibliothequePgm"] ?? "NP11P");

    protected ILogger Journal => journal;

    // Bibliothèque de la fonction MD5HASH_HEX (mot de passe de USERS_TAB, comme le PHP) : celle des données si elle y est,
    // sinon la première trouvée au catalogue (lue une fois)
    private static string? schemaMd5;

    public async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    protected Task<Lecteur> Lire(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs) =>
        Lecteur.ExecuterAsync(cnx, null, sql.Replace("{b}", Bib), ct, valeurs);

    protected static string Marques(int nombre) => string.Join(", ", Enumerable.Repeat("?", nombre));

    // ---------- Comptes (USERS_TAB) ----------

    // Connexion (login des contrôleurs PHP) : login et mot de passe (MD5HASH_HEX du mot de passe débarrassé de ses blancs) ;
    // null si refusé
    public async Task<CompteAtelier?> VerifierAsync(OdbcConnection cnx, string login, string motDePasse, CancellationToken ct)
    {
        var md5 = await SchemaMd5Async(cnx, ct);
        return await CompteAsync(cnx, login, $"AND MDP = {md5}.MD5HASH_HEX(CAST(? AS VARCHAR(128)))", ct, motDePasse.Trim());
    }

    // Compte d'une session ouverte (droits relus à chaque appel : un droit retiré s'applique aussitôt) ; null s'il n'existe plus
    public Task<CompteAtelier?> CompteAsync(OdbcConnection cnx, string login, CancellationToken ct) =>
        CompteAsync(cnx, login, "", ct);

    // Droits lus : les colonnes AUTO_* de toutes les versions déclarées (une colonne partagée par deux versions est lue une fois)
    private async Task<CompteAtelier?> CompteAsync(OdbcConnection cnx, string login, string filtre, CancellationToken ct,
        params object?[] autres)
    {
        var droits = versions.ColonnesDroits.Keys.ToList();
        if (droits.Count == 0)
            throw new InvalidOperationException("Aucune version de tablette déclarée (AddVersionAtelier) : droits AUTO_* inconnus.");
        var colonnes = string.Join(", ", droits.Select(d => versions.ColonnesDroits[d]));
        await using var rd = await Lire(cnx, $"SELECT NOM, {colonnes} FROM {{b}}.USERS_TAB WHERE LOGIN = ? {filtre}", ct,
            [login, .. autres]);
        if (!await rd.ReadAsync(ct)) return null;
        var ouverts = droits.Where((_, i) => rd.Texte(i + 1).Equals("O", StringComparison.OrdinalIgnoreCase)).ToList();
        return new CompteAtelier(login, rd.Texte(0), ouverts);
    }

    // Date de dernière connexion (comme PPGlogin)
    public async Task DerniereConnexionAsync(OdbcConnection cnx, string login, CancellationToken ct)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"UPDATE {Bib}.USERS_TAB SET LASTCONNECTION = CURRENT DATE WHERE LOGIN = ?";
        cmd.Parameters.Valeur(login);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<string> SchemaMd5Async(OdbcConnection cnx, CancellationToken ct)
    {
        if (schemaMd5 is not null) return schemaMd5;
        await using var rd = await Lire(cnx, """
            SELECT TRIM(ROUTINE_SCHEMA) FROM QSYS2.SYSROUTINES WHERE ROUTINE_NAME = 'MD5HASH_HEX'
            ORDER BY CASE WHEN ROUTINE_SCHEMA = CAST(? AS VARCHAR(128)) THEN 0 ELSE 1 END FETCH FIRST 1 ROW ONLY
            """, ct, Bib);
        if (!await rd.ReadAsync(ct))
            throw new InvalidOperationException("Fonction MD5HASH_HEX introuvable sur l'IBM i (mots de passe de USERS_TAB).");
        var schema = BaseDb2.Bibliotheque(rd.Texte(0));   // contrôle du nom avant de l'insérer dans le SQL
        schemaMd5 = schema;
        return schema;
    }

    // ---------- Société : dépôt (B100F), paramètres (SAASPARDEF / SAASPARVAL, domaine ATELIER) ----------

    public async Task<string> NomDepotAsync(OdbcConnection cnx, int societe, int depot, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT DDIR FROM {b}.B100F WHERE RSOC = ? AND RDEP = ?", ct, societe, depot);
        return await rd.ReadAsync(ct) ? rd.Texte(0) : "";
    }

    // Valeur de la société (PAUSER à blanc), sinon la valeur par défaut de la définition ; null si vide ou non définie.
    // Lue ici et non par IParametresSaas : la connexion de l'atelier la demande avant que la session existe.
    // Profil : login de l'opérateur, dont la valeur (PAUSER = login) passe avant celle de la société (comme IParametresSaas).
    public async Task<string?> ParametreAsync(OdbcConnection cnx, int societe, string cle, CancellationToken ct, string profil = "")
    {
        await using var rd = await Lire(cnx, """
            SELECT COALESCE(
                     (SELECT v.PAVAL FROM {b}.SAASPARVAL v WHERE v.RSOC = ? AND v.PADOM = d.PADOM AND v.PACLE = d.PACLE
                      AND v.PAUSER IN (CAST(? AS VARCHAR(30)), ' ')
                      ORDER BY CASE WHEN v.PAUSER = ' ' THEN 1 ELSE 0 END FETCH FIRST 1 ROW ONLY),
                     d.PADEF)
            FROM {b}.SAASPARDEF d WHERE d.PADOM = ? AND d.PACLE = ?
            """, ct, societe, profil, ParametresTablette.Domaine, cle);
        return await rd.ReadAsync(ct) && rd.Texte(0) is { Length: > 0 } v ? v : null;
    }
}
