using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2e : création d'un OF d'après un devis (DOS500 origine D)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class CreationDepuisDevisTests
{
    private static readonly CreationDevis Valide = new(new DevisSource(4194, 0, 1), new DateOnly(2027, 2, 15));
    private static readonly IReadOnlyList<(string, string)> Enseignes = [("1", "PRINTOR"), ("3", "ADEM")];

    [Fact]
    public void Societe_sans_enseigne() => Assert.Equal("", CreationDepuisDevisService.Controler(Valide, null));

    [Fact]
    public void Enseigne_exigee_et_connue()
    {
        Assert.Contains("enseigne", Assert.Throws<RegleMetierException>(() => CreationDepuisDevisService.Controler(Valide, Enseignes)).Message);
        Assert.Throws<RegleMetierException>(() => CreationDepuisDevisService.Controler(Valide with { Enseigne = "9" }, Enseignes));
        Assert.Equal("3", CreationDepuisDevisService.Controler(Valide with { Enseigne = " 3" }, Enseignes));
    }

    [Fact]
    public void Aucune_enseigne_active() =>
        Assert.Contains("aucune enseigne n'est active", Assert.Throws<RegleMetierException>(() =>
            CreationDepuisDevisService.Controler(Valide with { Enseigne = "1" }, [])).Message);

    [Fact]
    public void Date_exigee() =>
        Assert.Contains("date de mise à disposition", Assert.Throws<RegleMetierException>(() =>
            CreationDepuisDevisService.Controler(Valide with { Date = default }, null)).Message);

    [Theory]
    [InlineData(0L)]
    [InlineData(100_000_000L)]
    public void Quantite_incorrecte(long quantite) =>
        Assert.Throws<RegleMetierException>(() => CreationDepuisDevisService.Controler(Valide with { Quantite = quantite }, null));

    // Création réelle d'après le devis complexe 4194/0/1 (société 29, client 411029/1 : 25 éléments, 89 lignes), dans une
    // transaction annulée ; seul le compteur GETDOSSIER avance (hors transaction, comme le RPG)
    [FactDb2Ecriture]
    public async Task Creation_d_apres_un_devis_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string devis = "RSOC = 29 AND RCOUT = 'C' AND RDEV = 4194 AND RVERS = 0 AND RHYPO = 1";
        var elements = await Compter(null, $"SELECT COUNT(*) FROM {b}.D60001 WHERE {devis}");
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.D5000F WHERE {devis} AND DETAG = '*'"));

        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var cree = await CreationDepuisDevisDb2.CreerDansAsync(cnx, tx, b, ModeCleOf.Calculee, 29, "ESSAI", new DevisSource(4194, 0, 1), "", null,
                new DateOnly(2027, 2, 15), DateTime.Now, default);
            var nouveau = $"RSOC = 29 AND RDOSS = {cree.Numero}";
            var cle = cree.Cle;

            Assert.Equal(1, await Compter(tx, $"""
                SELECT COUNT(*) FROM {b}.AB001 a JOIN {b}.D5000F d ON d.RSOC = a.RSOC AND d.RCOUT = 'C' AND d.RDEV = 4194 AND d.RVERS = 0 AND d.RHYPO = 1
                WHERE a.RSOC = 29 AND a.RDOSS = {cree.Numero} AND a.CCDCLE = '{cle}' AND a.CCTYPC = '2' AND a.RGEN = 411029 AND a.RCLI = 1
                  AND a.CCDEV = 4194 AND a.CCQTEC = d.DEQTED AND a.CCDES1 = d.DEDES1 AND a.CCPXVE = 0 AND a.CCMODL > 0
                  AND a.CCDTLA = 2027 AND a.CCDTLM = 2 AND a.CCDTLJ = 15 AND a.CCDCONF = 20270215 AND a.CCPROF = 'ESSAI'
                """));
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {nouveau} AND F3DCLE = '{cle}'"));
            // Un OF n'est pas livré : pas de plan de livraison (David, 14/11)
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.EXP020 WHERE {nouveau} AND F4DCLE = '{cle}'"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.D5000F WHERE {devis} AND DETAG = '*'"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.NEG100E WHERE {nouveau} AND DNDCLE = '{cle}' AND DETYMO = 'C'"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0020 WHERE {nouveau} AND LADCLE = '{cle}'"));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.D5000F WHERE {devis} AND DETAG = '*'"));
    }
}
