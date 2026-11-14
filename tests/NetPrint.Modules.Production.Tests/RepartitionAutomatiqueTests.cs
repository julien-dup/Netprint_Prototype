using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P6c : répartition automatique de DOS520 (1 élément, 1 article stocké)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class RepartitionAutomatiqueTests
{
    private const string UnElementUnArticle = """
        (SELECT COUNT(*) FROM {0}.AB003 x WHERE x.RSOC = a.RSOC AND x.RDOSS = a.RDOSS AND x.F3DCLE = a.CCDCLE) {1} ?
        AND (SELECT COUNT(*) FROM {0}.AB0020 l JOIN {0}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ASTK = 'O'
             WHERE l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE) = 1
        """;

    // plusieurs : dossier de plusieurs éléments (sinon d'un seul)
    private static async Task<(int Numero, string Cle)> DossierAsync(OdbcConnection cnx, string b, bool plusieurs)
    {
        await using var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a
            WHERE a.RSOC = ? AND a.CCTYPC = '2' AND a.CCTAGS = ' ' AND {string.Format(UnElementUnArticle, b, plusieurs ? ">" : "=")}
            ORDER BY a.CCDATA DESC, a.CCDATM DESC FETCH FIRST 1 ROW ONLY
            """, [9, 1]);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
    }

    // Répartition effacée puis régénérée (poses, forme = outil de l'élément) ; puis seule la planche 1 est réécrite ; transaction annulée
    [FactDb2Ecriture]
    public async Task Repartition_creee_puis_mise_a_jour_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var (numero, cle) = await DossierAsync(cnx, b, plusieurs: false);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);

        async Task<decimal> Valeur(string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, [numero, cle]);
            return Convert.ToDecimal(await cmd.ExecuteScalarAsync() ?? -1m);
        }
        async Task Executer(string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, [numero, cle]);
            await cmd.ExecuteNonQueryAsync();
        }
        const string ou = "WHERE RSOC = 9 AND RDOSS = ? AND LADCLE = ?";
        try
        {
            var poses = await Valeur($"SELECT F3POSE FROM {b}.AB003 WHERE RSOC = 9 AND RDOSS = ? AND F3DCLE = ?");
            var outil = await Valeur($"SELECT COALESCE(MAX(F3NOUT), 0) FROM {b}.AB003C WHERE RSOC = 9 AND RDOSS = ? AND F3DCLE = ?");
            await Executer($"DELETE FROM {b}.ABREPE {ou}");
            await Executer($"DELETE FROM {b}.ABREPD {ou}");

            Assert.True(await RepartitionAutomatiqueDb2.GenererAsync(cnx, tx, b, 9, numero, cle, default));
            Assert.Equal(poses, await Valeur($"SELECT LRPOS1 FROM {b}.ABREPE {ou}"));
            Assert.Equal(outil == 0 ? RepartitionAutomatiqueDb2.SansForme : outil, await Valeur($"SELECT LRFD01 FROM {b}.ABREPE {ou}"));
            Assert.Equal(poses, await Valeur($"SELECT LDPOS1 FROM {b}.ABREPD {ou}"));
            Assert.Equal(1, await Valeur($"SELECT COUNT(*) FROM {b}.ABREPD {ou}"));
            Assert.Equal(await Valeur($"""
                SELECT s.APROC FROM {b}.AB0020 l JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ASTK = 'O'
                WHERE l.RSOC = 9 AND l.RDOSS = ? AND l.LADCLE = ?
                """), await Valeur($"SELECT LPRC01 FROM {b}.ABREPE {ou}"));
            Assert.Equal(1, await Valeur($"""
                SELECT COUNT(*) FROM {b}.ABREPE r JOIN {b}.AB003 x ON x.RSOC = r.RSOC AND x.RDOSS = r.RDOSS AND x.F3DCLE = r.LADCLE
                WHERE r.RSOC = 9 AND r.RDOSS = ? AND r.LADCLE = ? AND RTRIM(r.LRCO01) = RTRIM(x.F3SENS)
                """));

            await Executer($"UPDATE {b}.ABREPE SET LRPOS1 = 0, LRPOS2 = 7, LRRESM = 123 {ou}");
            Assert.True(await RepartitionAutomatiqueDb2.GenererAsync(cnx, tx, b, 9, numero, cle, default));
            Assert.Equal(poses, await Valeur($"SELECT LRPOS1 FROM {b}.ABREPE {ou}"));
            Assert.Equal(7, await Valeur($"SELECT LRPOS2 FROM {b}.ABREPE {ou}"));
            Assert.Equal(123, await Valeur($"SELECT LRRESM FROM {b}.ABREPE {ou}"));
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    // Plusieurs éléments : répartition non touchée
    [FactDb2Ecriture]
    public async Task Plusieurs_elements_rien_n_est_ecrit()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var (numero, cle) = await DossierAsync(cnx, b, plusieurs: true);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        async Task<string> Empreinte()
        {
            await using var cmd = Db2Production.Commande(cnx, tx, $"""
                SELECT COALESCE(MAX(e.LRPOS1), -1), COALESCE(MAX(e.LRFD01), -1), (SELECT COUNT(*) FROM {b}.ABREPD d WHERE d.RSOC = 9 AND d.RDOSS = ? AND d.LADCLE = ?)
                FROM {b}.ABREPE e WHERE e.RSOC = 9 AND e.RDOSS = ? AND e.LADCLE = ?
                """, [numero, cle, numero, cle]);
            await using var rd = await cmd.ExecuteReaderAsync();
            Assert.True(await rd.ReadAsync());
            return $"{rd.GetValue(0)}|{rd.GetValue(1)}|{rd.GetValue(2)}";
        }
        try
        {
            var avant = await Empreinte();
            Assert.False(await RepartitionAutomatiqueDb2.GenererAsync(cnx, tx, b, 9, numero, cle, default));
            Assert.Equal(avant, await Empreinte());
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
