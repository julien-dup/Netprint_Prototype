using System.Data;
using System.Data.Odbc;
using NetPrint.Noyau.Stock;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Lot P6a : réservé natif (STOCK03) comparé aux positions AK00F calculées par le programme IBM i
public sealed class ReserveStockTests(ITestOutputHelper sortie)
{
    private sealed record Position(int Societe, PositionStock Cle, decimal Reserve, string Nature);

    // Positions ayant des réservations récentes (papier, matière) ou un réservé (négoce, produit fini) : 50 par société et par famille
    private static async Task<List<Position>> PositionsAsync(OdbcConnection cnx, string b)
    {
        var positions = new List<Position>();
        foreach (var societe in new[] { 9, 11, 22 })
            foreach (var negoce in new[] { false, true })
            {
                await using var cmd = cnx.CreateCommand();
                cmd.CommandText = $"""
                    SELECT k.RSOC, k.PRTSTO, k.PRDEP, k.PRREF, k.PRIND, k.PRQRES, t.TSPOUM FROM {b}.AK00F k
                    JOIN {b}.AG00F t ON t.RSOC = k.RSOC AND t.TSTSTO = k.PRTSTO
                    WHERE k.RSOC = ? AND {(negoce
                        ? $"t.TSPOUM IN ('C', 'N') AND k.PRQRES <> 0 AND k.PRDEP = (SELECT s.PSDEPP FROM {b}.STO005 s WHERE s.RSOC = k.RSOC)"
                        : $"""
                          t.TSPOUM IN ('P', 'M') AND EXISTS (SELECT 1 FROM {b}.AJ002 r WHERE r.RSOC = k.RSOC AND r.RDTSTO = k.PRTSTO AND r.RDDEP = k.PRDEP
                              AND r.RDREF = k.PRREF AND r.RDIND = k.PRIND
                              AND EXISTS (SELECT 1 FROM {b}.AJ001 e WHERE e.RSOC = r.RSOC AND e.RERES = r.RDRES AND e.REAA >= 2025))
                          """)}
                    ORDER BY k.PRREF DESC FETCH FIRST 50 ROWS ONLY
                    """;
                cmd.Parameters.Valeur(societe);
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                    positions.Add(new Position(rd.Entier(0), new PositionStock(rd.Texte(1), rd.Entier(2), Convert.ToString(rd.GetValue(3))!.TrimEnd(),
                        Convert.ToString(rd.GetValue(4))!.TrimEnd()), rd.Nombre(5), rd.Texte(6)));
            }
        return positions;
    }

    [FactDb2]
    public async Task Reserve_identique_a_STOCK03()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var positions = await PositionsAsync(cnx, b);
        Assert.NotEmpty(positions);
        var ecarts = new List<string>();
        foreach (var p in positions)
        {
            var calcule = await ReserveStock.CalculerAsync(cnx, null, b, p.Societe, p.Cle, default);
            if (calcule != p.Reserve) ecarts.Add($"{p.Societe} {p.Nature} {p.Cle} : AK00F {p.Reserve}, calculé {calcule?.ToString() ?? "position absente"}");
        }
        sortie.WriteLine($"{positions.Count} positions ({string.Join(", ", positions.GroupBy(p => $"{p.Societe} {p.Nature}").Select(g => $"{g.Key} : {g.Count()}"))}), {ecarts.Count} écarts");
        foreach (var e in ecarts.Take(20)) sortie.WriteLine(e);
        Assert.Empty(ecarts);
    }

    // Position faussée puis recalculée dans une transaction annulée
    [FactDb2Ecriture]
    public async Task Recalcul_ecrit_le_reserve_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var p = (await PositionsAsync(cnx, b)).First(x => x.Nature is "P" or "M" && x.Reserve > 0);
        const string cle = "RSOC = ? AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ?";
        object[] valeurs = [p.Societe, p.Cle.TypeStock, p.Cle.Depot, p.Cle.Reference, p.Cle.Indice];
        async Task<decimal> Reserve(OdbcTransaction? tx)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT PRQRES FROM {b}.AK00F WHERE {cle}";
            foreach (var v in valeurs) cmd.Parameters.Valeur(v);
            return Convert.ToDecimal(await cmd.ExecuteScalarAsync());
        }
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await using (var cmd = cnx.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"UPDATE {b}.AK00F SET PRQRES = 0 WHERE {cle}";
                foreach (var v in valeurs) cmd.Parameters.Valeur(v);
                await cmd.ExecuteNonQueryAsync();
            }
            Assert.Equal(0m, await Reserve(tx));
            await ReserveStock.RecalculerAsync(cnx, tx, b, p.Societe, p.Cle, default);
            Assert.Equal(p.Reserve, await Reserve(tx));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(p.Reserve, await Reserve(null));
    }
}
