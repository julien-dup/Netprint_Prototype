using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2d : copie et renouvellement d'un dossier de fabrication
// Tests d'écriture : jamais en parallèle (BaseDeTest.EcrituresNp11f)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class CopieDossierTests
{
    private static readonly NumeroOf Source = new(57132, "1");
    private static readonly (int, int, string, decimal) Of = (411100, 20, "2", 5000m);
    private static readonly DateOnly Le15 = new(2027, 1, 15);

    [Fact]
    public void Date_de_mise_a_disposition_exigee() =>
        Assert.Contains("date de mise à disposition", Assert.Throws<RegleMetierException>(() =>
            CopieDossierService.Controler(Source, Of, new ParametresCopie(false))).Message);

    [Fact]
    public void Copie_par_defaut_meme_client_et_meme_quantite() =>
        Assert.Equal((411100, 20, 5000L, false, Le15), CopieDossierService.Controler(Source, Of, new ParametresCopie(false, Date: Le15)));

    [Fact]
    public void Copie_pour_un_autre_client_a_verifier() =>
        Assert.Equal((411100, 376, 800L, true, Le15), CopieDossierService.Controler(Source, Of, new ParametresCopie(false, 411100, 376, 800, Le15)));

    [Fact]
    public void Renouvellement_pour_un_autre_client_refuse() =>
        Assert.Contains("faites une copie", Assert.Throws<RegleMetierException>(() =>
            CopieDossierService.Controler(Source, Of, new ParametresCopie(true, 411100, 21))).Message);

    [Fact]
    public void Commande_refusee() =>
        Assert.Contains("est une commande", Assert.Throws<RegleMetierException>(() =>
            CopieDossierService.Controler(Source, (411100, 20, "4", 10m), new ParametresCopie(false))).Message);

    [Theory]
    [InlineData(0L)]
    [InlineData(100_000_000L)]
    public void Quantite_incorrecte_refusee(long quantite) =>
        Assert.Throws<RegleMetierException>(() => CopieDossierService.Controler(Source, Of, new ParametresCopie(false, Quantite: quantite)));

    // Copie et renouvellement réels du dossier d'essai 57132/1 (société 8, client 411100/20), dans une transaction annulée ;
    // seul le compteur GETDOSSIER avance (hors transaction, comme le RPG)
    [FactDb2Ecriture]
    public Task Copie_transaction_annulee() => CopierAsync(renouvellement: false);

    [FactDb2Ecriture]
    public Task Renouvellement_transaction_annulee() => CopierAsync(renouvellement: true);

    private static async Task CopierAsync(bool renouvellement)
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string source = "RSOC = 8 AND RDOSS = 57132";
        var elements = await Compter(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {source} AND F3DCLE = '1'");
        var constantes = await Compter(null, $"SELECT COUNT(*) FROM {b}.AB007 WHERE {source} AND F7DCLE = '1'");

        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var cree = await CopieDossierDb2.CopierDansAsync(cnx, tx, b, ModeCleOf.Calculee, 8, "ESSAI", Source, renouvellement, 411100, 20, 12345, new DateOnly(2027, 1, 15), DateTime.Now,
                default);
            var nouveau = $"RSOC = 8 AND RDOSS = {cree.Numero}";
            var cle = cree.Cle;

            Assert.Equal(1, await Compter(tx, $"""
                SELECT COUNT(*) FROM {b}.AB001 a JOIN {b}.AB001 p ON p.RSOC = a.RSOC AND p.RDOSS = 57132 AND p.CCDCLE = '1'
                WHERE a.RSOC = 8 AND a.RDOSS = {cree.Numero} AND a.CCDCLE = '{cle}' AND a.CCQTEC = 12345 AND a.CCTYPC = p.CCTYPC
                  AND a.CCDES1 = p.CCDES1 AND a.CCLRFF = p.CCLRFF AND a.CCPROF = 'ESSAI' AND a.CCTAGS = ' '
                  AND a.CCDOSP = {(renouvellement ? 57132 : 0)} AND a.CCMODL {(renouvellement ? "=" : "<>")} p.CCMODL
                """));
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {nouveau} AND F3DCLE = '{cle}'"));
            Assert.Equal(constantes, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB007 WHERE {nouveau} AND F7DCLE = '{cle}'"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001 WHERE {nouveau} AND CCDCLE = '{cle}' AND CCDTLA = 2027 AND CCDTLM = 1 AND CCDTLJ = 15 AND CCDCONF = 20270115"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.NEG100E WHERE {nouveau} AND DNDCLE = '{cle}' AND DETYMO = 'C' AND DNQTEC = 12345"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.EVE200 WHERE AMDOSS = {cree.Numero} AND AMDCLE = '{cle}' AND AMTYPE = 'CR'"));
            Assert.Equal(renouvellement ? 1 : 0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001 WHERE {source} AND CCDCLE = '1' AND CCTAGR = '*'"));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB001 WHERE {source} AND CCDCLE = '1' AND CCTAGR = '*'"));
    }
}
