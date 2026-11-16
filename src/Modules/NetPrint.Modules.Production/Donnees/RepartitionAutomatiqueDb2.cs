using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Répartition automatique des articles par planche (DOS520, fin de SPVAL ; lot P6c) : un dossier d'un seul élément et d'un seul
// article géré en stock reçoit sa répartition sur la planche 1, sans passer par l'écran DOSREP :
// - en-tête ABREPE : poses de l'élément (F3POSE), code planche (F3SENS), forme de découpe = outil de l'élément (AB003C.F3NOUT, 999999
//   sans outil), process de l'article (SPF010.APROC) ;
// - ligne ABREPD de l'article : ses poses sur la planche 1.
// Seules ces zones changent : le reste de la répartition (autres planches, matière UC, n° de réservation) est gardé. Plusieurs
// éléments ou plusieurs articles stockés : rien n'est touché (la répartition se saisit dans DOSREP). Comme DOS520, la planche 1
// est réécrite à chaque enregistrement des éléments, même saisie à la main dans DOSREP.
// Écart voulu : DOS520 mettait à jour la première ligne ABREPD du dossier, quelle que soit sa ligne d'article, et en créait une
// au n° de la dernière ligne AB0020 lue ; ici, c'est toujours la ligne de l'article stocké, et les lignes ABREPD d'autres
// lignes (articles non stockés, que DOSREP n'affiche pas) sont retirées.
internal static class RepartitionAutomatiqueDb2
{
    public const int SansForme = 999_999;

    // true si la répartition a été écrite
    public static async Task<bool> GenererAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        int poses, outil;
        string planche;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT COUNT(DISTINCT e.F3LIG), COALESCE(MAX(e.F3POSE), 0), COALESCE(MAX(RTRIM(e.F3SENS)), ''), COALESCE(MAX(c.F3NOUT), 0)
            FROM {b}.AB003 e LEFT OUTER JOIN {b}.AB003C c ON c.RSOC = e.RSOC AND c.RDOSS = e.RDOSS AND c.F3DCLE = e.F3DCLE AND c.F3LIG = e.F3LIG
            WHERE e.RSOC = ? AND e.RDOSS = ? AND e.F3DCLE = ?
            """, ct, societe, numero, cle))
        {
            if (!await rd.ReadAsync(ct) || rd.Entier(0) != 1) return false;
            (poses, planche, outil) = (rd.Entier(1), rd.Texte(2), rd.Entier(3));
        }

        var articles = new List<(int Ligne, int Process)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT l.LALIG, s.APROC FROM {b}.AB0020 l
            JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ASTK = 'O'
            WHERE l.RSOC = ? AND l.RDOSS = ? AND l.LADCLE = ? ORDER BY l.LALIG FETCH FIRST 2 ROWS ONLY
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct)) articles.Add((rd.Entier(0), rd.Entier(1)));
        if (articles.Count != 1) return false;
        var (ligne, process) = articles[0];

        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        var forme = outil == 0 ? SansForme : outil;
        var code = planche == "" ? " " : planche;
        if (await Executer($"""
                UPDATE {b}.ABREPE SET LRPOS1 = ?, LRCO01 = ?, LRFD01 = ?, LPRC01 = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?
                """, poses, code, forme, process, societe, numero, cle) == 0)
            await TablesDb2.InsererAsync(cnx, tx, b, "ABREPE", new Dictionary<string, object?>
            {
                ["RSOC"] = societe, ["RDOSS"] = numero, ["LADCLE"] = cle, ["LRPOS1"] = poses, ["LRCO01"] = code, ["LRFD01"] = forme, ["LPRC01"] = process,
            }, ct);
        await Executer($"DELETE FROM {b}.ABREPD WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG <> ?", societe, numero, cle, ligne);
        if (await Executer($"UPDATE {b}.ABREPD SET LDPOS1 = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?",
                poses, societe, numero, cle, ligne) == 0)
            await TablesDb2.InsererAsync(cnx, tx, b, "ABREPD", new Dictionary<string, object?>
            {
                ["RSOC"] = societe, ["RDOSS"] = numero, ["LADCLE"] = cle, ["LALIG"] = ligne, ["LDPOS1"] = poses,
            }, ct);
        return true;
    }
}
