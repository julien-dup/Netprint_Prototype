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

    public static async Task<DbDataReader> Lire(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        await Commande(cnx, tx, sql, valeurs).ExecuteReaderAsync(ct);
}
