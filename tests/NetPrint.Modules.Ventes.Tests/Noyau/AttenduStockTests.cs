using System.Data.Odbc;
using NetPrint.Noyau.Stock;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Lot P6b : attendu natif (STOCK04) des articles fabriqués comparé aux positions AK00F calculées par le programme IBM i
public sealed class AttenduStockTests(ITestOutputHelper sortie)
{
    [FactDb2]
    public async Task Attendu_identique_a_STOCK04()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        // Articles d'OF récents des sociétés 9, 11 et 22 (60 par société)
        var articles = new List<(int Societe, string Article, string Indice)>();
        foreach (var societe in new[] { 9, 11, 22 })
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"""
                SELECT DISTINCT l.LAART, l.LAIND FROM {b}.AB0020 l JOIN {b}.AB001 d ON d.RSOC = l.RSOC AND d.RDOSS = l.RDOSS AND d.CCDCLE = l.LADCLE
                WHERE l.RSOC = ? AND d.CCDATA >= 2026 FETCH FIRST 60 ROWS ONLY
                """;
            cmd.Parameters.Valeur(societe);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync()) articles.Add((societe, Convert.ToString(rd.GetValue(0))!.TrimEnd(), Convert.ToString(rd.GetValue(1))!.TrimEnd()));
        }
        var ecarts = new List<string>();
        int comparees = 0, perimees = 0;
        foreach (var (societe, article, indice) in articles)
        {
            if (await AttenduStock.PositionAsync(cnx, null, b, societe, article, indice, default) is not { } p) continue;
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"SELECT PRQCDE, PRVCDE FROM {b}.AK00F WHERE RSOC = ? AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ?";
            foreach (var v in new object[] { societe, p.TypeStock, p.Depot, p.Reference, p.Indice }) cmd.Parameters.Valeur(v);
            await using var rd = await cmd.ExecuteReaderAsync();
            if (!await rd.ReadAsync()) continue;
            comparees++;
            var (quantite, valeur) = await AttenduStock.CalculerAsync(cnx, null, b, societe, p, default);
            var (stockee, valeurStockee) = (rd.Nombre(0), rd.Nombre(1));
            if (quantite == stockee && (valeur is null || valeur == valeurStockee)) continue;
            // Position périmée : toutes les lignes d'OF de l'article sont soldées (le solde du dossier, DOS700, ne relance pas STOCK04)
            await using var ouvertes = cnx.CreateCommand();
            ouvertes.CommandText = $"SELECT COUNT(*) FROM {b}.AB0020 WHERE RSOC = ? AND LAART = ? AND LAIND = ? AND LASOLD <> 'O'";
            foreach (var v in new object[] { societe, p.Reference, p.Indice }) ouvertes.Parameters.Valeur(v);
            if (quantite == 0 && Convert.ToInt32(await ouvertes.ExecuteScalarAsync()) == 0) { perimees++; continue; }
            ecarts.Add($"{societe} {p} : AK00F {stockee} / {valeurStockee}, calculé {quantite} / {valeur}");
        }
        sortie.WriteLine($"{articles.Count} articles, {comparees} positions comparées, {perimees} périmées (lignes toutes soldées), {ecarts.Count} écarts");
        foreach (var e in ecarts.Take(20)) sortie.WriteLine(e);
        Assert.True(comparees > 50);
        Assert.Empty(ecarts);
    }
}
