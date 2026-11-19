using System.Data.Odbc;
using NetPrint.Modules.Ventes.Contrats;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Trace d'un forçage de l'encours du client (décision de David du 19/11) : ligne EVE200 de type « FE », profil, date,
// dossier, client (AMGEN / AMCLI) et, pour une ligne de commande, article (AMART / AMIND). EVE200 n'a pas de zone pour le
// montant du dépassement. Écrite après la validation de la commande ou de la ligne, comme les autres audits EVE200.
// =====================================================================
internal static class AuditForcageEncoursDb2
{
    public const string Type = "FE";

    public static async Task EcrireAsync(OdbcConnection cnx, string b, int societe, string profil, CleCommande cle, int compteGeneral,
        int compteClient, string article, string indice, CancellationToken ct)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO {b}.EVE200 (AMLIG, RSOC, AMTYPE, AMDATE, AMPROF, AMDOSS, AMDCLE, AMGEN, AMCLI, AMART, AMIND)
            SELECT COALESCE(MAX(AMLIG), 0) + 1, CAST(? AS NUMERIC(4, 0)), CAST(? AS CHAR(2)), CURRENT TIMESTAMP,
                   CAST(? AS CHAR(10)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), CAST(? AS NUMERIC(6, 0)), CAST(? AS NUMERIC(7, 0)),
                   CAST(? AS CHAR(15)), CAST(? AS CHAR(2)) FROM {b}.EVE200
            """;
        foreach (var v in new object[] { societe, Type, profil.ToUpperInvariant(), cle.Numero, cle.Cle, compteGeneral, compteClient,
                     article == "" ? " " : article, indice == "" ? " " : indice })
            cmd.Parameters.AddWithValue("p", v);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
