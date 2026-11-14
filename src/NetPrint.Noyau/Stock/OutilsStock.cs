using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Stock;

// Commandes paramétrées des calculs de stock du Noyau (réservé, attendu), dans la transaction de l'appelant
internal static class OutilsStock
{
    public static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, IEnumerable<object?> valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }

    // Le lecteur garde la commande ouverte jusqu'à sa fermeture (même usage que Db2Production.Lire)
    public static async Task<DbDataReader> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        await Commande(cnx, tx, sql, valeurs).ExecuteReaderAsync(ct);
}
