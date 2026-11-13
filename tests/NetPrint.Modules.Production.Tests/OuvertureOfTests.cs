using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2b : ouverture d'un OF demandé (AB001T) avec le détail technique du devis
public sealed class OuvertureOfTests
{
    [Theory]
    [InlineData(new[] { "A10", "A10", "B20" }, "A10", "B20")]
    [InlineData(new[] { "A10" }, "A10", " ")]
    [InlineData(new string[0], " ", " ")]
    public void Machines_principale_et_secondaire(string[] sections, string principale, string secondaire) =>
        Assert.Equal((principale, secondaire), OuvertureOfDb2.Machines(sections));

    [Fact]
    public void Argument_du_compteur_client() => Assert.Equal(" 376", OuvertureOfDb2.Argument("", 376));

    [Fact]
    public void Matieres_regroupees_par_reference_non_codees_une_par_ligne()
    {
        var groupes = RecopieDevisDb2.RegrouperMatieres([("", 2, "COLLE"), ("000123", 5, ""), ("000123", 3, ""), ("000456", 1, ""), ("999999", 4, "VERNIS")]).ToList();
        Assert.Equal([(999999, 2m), (123, 8m), (456, 1m), (999999, 4m)], groupes.Select(g => (g.Matiere, g.Quantite)));
        Assert.Equal("VERNIS", groupes[3].Libelle);
    }

    [Fact]
    public void Fournisseur_et_operation_de_la_reference() =>
        Assert.Equal((12, 345), RecopieDevisDb2.FournisseurOperation("012345"));

    [Fact]
    public void Papier_en_feuilles_converti_en_unite_de_stock()
    {
        // 900 tours + 100 de gâche, 2 feuilles au format de tirage : 500 feuilles 320 × 450 en 90 g = 6,48 kg
        var p = RecopieDevisDb2.Papier(true, 900, 100, 2, 0, 1234, true, "KG", "F", 320, 450, 90);
        Assert.Equal((6.48m, "KG", 500m, 0m), (p.Quantite, p.Unite, p.QteFeuilles, p.QteMetres));
        // Papier non codé : quantité en feuilles
        Assert.Equal((500m, "UN"), (RecopieDevisDb2.Papier(true, 900, 100, 2, 0, 999999, false, "", "F", 320, 450, 90) is var q ? (q.Quantite, q.Unite) : default));
    }

    // Ouverture réelle de la demande d'essai 67227/M (société 8, devis 12865/0/1) : détail non journalisé écrit puis retiré, reste
    // dans une transaction annulée
    [FactDb2Ecriture]
    public async Task Ouverture_d_une_demande_avec_son_devis_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        Assert.Null(await RecopieDevisDb2.DetailExistantAsync(cnx, b, 8, 67227, "M", default));
        await using var detail = BaseDb2.Connexion(BaseDeTest.Configuration);
        await detail.OpenAsync();
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await RecopieDevisDb2.RecopierDetailAsync(detail, b, 8, 67227, "M", "", new RecopieDevisDb2.Devis(12865, 0, 1), default);
            var elementsDevis = await Compter(tx, $"SELECT COUNT(*) FROM {b}.D60001 WHERE RSOC = 8 AND RCOUT = 'C' AND RDEV = 12865 AND RVERS = 0 AND RHYPO = 1");
            await OuvertureOfDb2.OuvrirDansAsync(cnx, tx, b, 8, "ESSAI", "ESS", 67227, "M", new DevisSource(12865, 0, 1), DateTime.Now, default);

            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001 WHERE RSOC = 8 AND RDOSS = 67227 AND CCDCLE = 'M' AND CCTYPC = '2' AND CCDEV = 12865 AND CCPXVE = 0"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001T WHERE RSOC = 8 AND RDOSS = 67227 AND CCDCLE = 'M'"));
            Assert.Equal(elementsDevis, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE RSOC = 8 AND RDOSS = 67227 AND F3DCLE = 'M'"));
            Assert.Equal(elementsDevis, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003C WHERE RSOC = 8 AND RDOSS = 67227 AND F3DCLE = 'M'"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB007 WHERE RSOC = 8 AND RDOSS = 67227 AND F7DCLE = 'M'"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0020 l JOIN {b}.AB001 a ON a.RSOC = l.RSOC AND a.RDOSS = l.RDOSS AND a.CCDCLE = l.LADCLE "
                + "WHERE l.RSOC = 8 AND l.RDOSS = 67227 AND l.LADCLE = 'M' AND l.LADTFF <> a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ"));
            Assert.Equal(3, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DIR100 WHERE RSOC = 8 AND RDOSS = 67227 AND CCDCLE = 'M' AND MDDATE >= 20261113"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.D5000F WHERE RSOC = 8 AND RCOUT = 'C' AND RDEV = 12865 AND RVERS = 0 AND RHYPO = 1 AND DETAG = '*'"));
        }
        finally
        {
            await RecopieDevisDb2.SupprimerDetailAsync(detail, b, 8, 67227, "M");
            await tx.RollbackAsync();
        }
        Assert.Null(await RecopieDevisDb2.DetailExistantAsync(cnx, b, 8, 67227, "M", default));
        // Rien n'est resté : la demande est toujours à ouvrir
        await using var verif = Db2Production.Commande(cnx, null, $"SELECT COUNT(*) FROM {b}.AB001T WHERE RSOC = 8 AND RDOSS = 67227 AND CCDCLE = 'M'", []);
        Assert.Equal(1, Convert.ToInt32(await verif.ExecuteScalarAsync()));
    }
}
