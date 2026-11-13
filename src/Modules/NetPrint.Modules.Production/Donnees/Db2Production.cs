using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Commandes SQL du module : paramètres « ? » dans l'ordre ; chaîne vide → espace (comparaison de CHAR DB2 via ODBC).
// La commande d'un lecteur n'est pas libérée avant lui : elle l'est avec la connexion.
internal static class Db2Production
{
    public static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, IEnumerable<object?> valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v is string t && t == "" ? " " : v);
        return cmd;
    }

    // Compteur AA00082 (GETNUM sans appel RPG) : valeur suivante, ligne verrouillée jusqu'à la fin de la transaction, créée si
    // absente. NK = modèles (argument blanc) ; IC = dossiers d'un client (argument enseigne + n° de client)
    public static async Task<int> CompteurSuivantAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string table, string argument,
        CancellationToken ct)
    {
        int? actuel = null;
        await using (var rd = await Lire(cnx, tx, $"""
            SELECT TNUM FROM {b}.AA00082 WHERE RSOC = ? AND RTABLE = ? AND RARG = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, societe, table, argument))
            if (await rd.ReadAsync(ct)) actuel = Convert.ToInt32(rd.GetValue(0));
        var suivant = (actuel ?? 0) + 1;
        var sql = actuel is null
            ? $"INSERT INTO {b}.AA00082 (TNUM, RSOC, RTABLE, RARG) VALUES (?, ?, ?, ?)"
            : $"UPDATE {b}.AA00082 SET TNUM = ? WHERE RSOC = ? AND RTABLE = ? AND RARG = ?";
        await using var cmd = Commande(cnx, tx, sql, [suivant, societe, table, argument]);
        await cmd.ExecuteNonQueryAsync(ct);
        return suivant;
    }

    public static async Task<DbDataReader> Lire(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        await Commande(cnx, tx, sql, valeurs).ExecuteReaderAsync(ct);
}
