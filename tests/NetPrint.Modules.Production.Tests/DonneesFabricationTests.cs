using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P4b : données de fabrication (DOS570 : AB007, AB0071, AB001.CCFOLI / CCEMBP)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class DonneesFabricationTests
{
    private static readonly VariableFabrication[] Variables = [new(1, "Luminescent", true), new(4, "Papier2", false)];

    private static List<string> Zones(Action<DonneesFabricationSaisie> modifier)
    {
        var s = new DonneesFabricationSaisie();
        s.Variables[0] = "OUI";
        modifier(s);
        return [.. DonneesFabricationService.Controler(DonneesFabricationService.Normaliser(s), Variables).Keys];
    }

    [Fact]
    public void Saisie_correcte() => Assert.Empty(Zones(_ => { }));

    [Fact]
    public void Kraft_et_thermo_exclusifs_sans_autre_emballage()
    {
        Assert.Equal(["Thermo"], Zones(s => (s.SousKraft, s.Thermo) = (true, true)));
        Assert.Equal(["Autres"], Zones(s => (s.SousKraft, s.Autres) = (true, "CAISSE BOIS")));
    }

    [Fact]
    public void Variable_obligatoire_et_nombres_positifs() =>
        Assert.Equal(["PaquetagePar", "Variable1"], Zones(s => (s.PaquetagePar, s.Variables[0]) = (-1, "  ")));

    // Dossier récent de la société 9 avec des variables (nature « etiquettes ») : variable et cartons modifiés, transaction annulée
    [FactDb2Ecriture]
    public async Task Donnees_reecrites_et_historique_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a JOIN {b}.AB0071 v ON v.RSOC = a.RSOC AND v.RDOSS = a.RDOSS AND v.F7DCLE = a.CCDCLE
            JOIN {b}.AB007 f ON f.RSOC = a.RSOC AND f.RDOSS = a.RDOSS AND f.F7DCLE = a.CCDCLE
            WHERE a.RSOC = 9 AND a.CCTAGS = ' ' AND a.CCDATA >= 2025 AND v.F7LB01 <> ' ' ORDER BY a.CCDATA, a.CCDATM FETCH FIRST 1 ROW ONLY
            """, []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var lu = await new DonneesFabricationDb2(BaseDeTest.Configuration).LireAsync(9, numero, cle, null, default);
        Assert.NotNull(lu);
        Assert.Contains(lu.Variables, v => v is { Rang: 1, Obligatoire: true });
        var empreinte = DonneesFabricationService.Empreinte(lu.Saisie);
        var s = lu.Saisie.Copier();
        s.Variables[0] = "ESSAI P4B";
        s.CartonsPar = 1234;
        s = DonneesFabricationService.Normaliser(s);

        async Task<int> Compter(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string dossier = "RSOC = 9 AND RDOSS = ?";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DonneesFabricationDb2.EnregistrerDansAsync(cnx, tx, b, 9, "ESSAI", numero, cle, s, empreinte, DonneesFabricationService.Empreinte,
                DateTime.Now, default);
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0071 WHERE {dossier} AND F7DCLE = ? AND F7LB01 = 'ESSAI P4B'", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB007 WHERE {dossier} AND F7DCLE = ? AND F7CART = 1234", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001 WHERE {dossier} AND CCDCLE = ? AND CCEMBP = 1234", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DOS040 WHERE {dossier} AND HICLE = ? AND HITYPM = 'FA' AND HIINAM = 'ESS'", numero, cle));

            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => DonneesFabricationDb2.EnregistrerDansAsync(cnx, tx, b, 9, "ESSAI", numero, cle,
                s, empreinte, DonneesFabricationService.Empreinte, DateTime.Now, default));
            Assert.Contains("modifiées par un autre utilisateur", ex.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB0071 WHERE {dossier} AND F7LB01 = 'ESSAI P4B'", numero));
    }
}
