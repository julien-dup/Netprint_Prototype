using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P4d : texte technique d'un dossier (DOS560, AB0011)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class TexteTechniqueDossierTests
{
    [Fact]
    public void Huit_lignes_retrait_garde_et_empreinte_sure()
    {
        var t = TexteTechniqueDossierService.Normaliser(new TexteTechnique { Texte = ["  retrait  ", "fin"] });
        Assert.Equal(8, t.Texte.Length);
        Assert.Equal("  retrait", t.Texte[0]);
        Assert.Equal(8, TexteTechniqueDossierService.Normaliser(new TexteTechnique { Texte = null! }).Texte.Length);
        Assert.NotEqual(TexteTechniqueDossierService.Empreinte(new TexteTechnique { Texte = ["a§b", "", "", "", "", "", "", ""] }),
            TexteTechniqueDossierService.Empreinte(new TexteTechnique { Texte = ["a", "b", "", "", "", "", "", ""] }));
        Assert.All(t.Texte.Skip(2), l => Assert.Equal("", l));
    }

    // Dossier récent de la société 22 avec un texte technique : ligne 1 et impression sur BL modifiées, transaction annulée
    [FactDb2Ecriture]
    public async Task Texte_technique_enregistre_et_historique_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a JOIN {b}.AB0011 t ON t.RSOC = a.RSOC AND t.RDOSS = a.RDOSS AND t.CCDCLE = a.CCDCLE
            WHERE a.RSOC = 22 AND a.CCTAGS = ' ' AND a.CCDATA >= 2025 AND t.CCTXT1 <> ' ' ORDER BY a.CCDATA, a.CCDATM FETCH FIRST 1 ROW ONLY
            """, []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var lu = await new TexteTechniqueDossierDb2(BaseDeTest.Configuration).LireAsync(22, numero, cle, null, default);
        Assert.NotNull(lu);
        var empreinte = TexteTechniqueDossierService.Empreinte(lu.Texte);
        var t = lu.Texte.Copier();
        t.Texte[0] = "ESSAI P4D";
        t.SurBl = !t.SurBl;
        t = TexteTechniqueDossierService.Normaliser(t);

        async Task<int> Compter(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await TexteTechniqueDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, "ESSAI", numero, cle, t, empreinte, TexteTechniqueDossierService.Empreinte,
                DateTime.Now, default);
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0011 WHERE RSOC = 22 AND RDOSS = ? AND CCDCLE = ? AND CCTXT1 = 'ESSAI P4D' AND CCIBL = ?",
                numero, cle, t.SurBl ? "O" : "N"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DOS040 WHERE RSOC = 22 AND RDOSS = ? AND HICLE = ? AND HITYPM = 'TT'", numero, cle));
            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => TexteTechniqueDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, "ESSAI", numero, cle,
                t, empreinte, TexteTechniqueDossierService.Empreinte, DateTime.Now, default));
            Assert.Contains("modifié par un autre utilisateur", ex.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB0011 WHERE RSOC = 22 AND RDOSS = ? AND CCTXT1 = 'ESSAI P4D'", numero));
    }
}
