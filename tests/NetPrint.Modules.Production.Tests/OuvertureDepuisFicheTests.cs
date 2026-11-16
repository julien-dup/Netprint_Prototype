using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2c : ouverture d'un OF demandé depuis la fiche produit (DOS500 SPValMod)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class OuvertureDepuisFicheTests
{
    [Fact]
    public void Texte_du_produit_decoupe_en_lignes_de_74_caracteres()
    {
        var longue = new string('x', 80);
        var lignes = RecopieFicheProduitDb2.DecouperTexte($"Vernis sélectif\r\n\r\n{longue}\r\nFin  ").ToList();
        Assert.Equal(["Vernis sélectif", new string('x', 74), "xxxxxx", "Fin"], lignes);
        Assert.Empty(RecopieFicheProduitDb2.DecouperTexte(""));
    }

    [Fact]
    public void Formats_de_tirage_de_l_outil()
    {
        // 3 poses en laize × 4 au développé ; laize utile 210 + 2 bords de 5 ; 4 × pas de 76,2 = 304,8 → 304
        Assert.Equal((12m, 220m, 304m), RecopieFicheProduitDb2.Outil(3, 4, 210, 76.2m, 5));
    }

    [Fact]
    public void Libelle_de_la_source()
    {
        Assert.Equal("fiche produit 812", new FicheProduitSource(812).Libelle);
        Assert.Equal("fiche produit 812 (gâches du devis 5 / 0 / 1)", new FicheProduitSource(812, new DevisSource(5, 0, 1)).Libelle);
    }

    // Ouverture réelle de la demande d'essai 67227/M (société 8) depuis la fiche produit 23294, avec le devis 12865/0/1 pour les
    // gâches, dans une transaction annulée
    [FactDb2Ecriture]
    public async Task Ouverture_depuis_la_fiche_produit_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string nouveau = "RSOC = 8 AND RDOSS = 67227";
        Assert.Null(await RecopieDevisDb2.DetailExistantAsync(cnx, null, b, 8, 67227, "M", default));
        var elements = await Compter(null, $"SELECT COUNT(*) FROM {b}.MOD020 WHERE RSOC = 8 AND RMODEL = 23294");

        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await OuvertureOfDb2.OuvrirDansAsync(cnx, tx, b, 8, "ESSAI", "ESS", 67227, "M", new FicheProduitSource(23294, new DevisSource(12865, 0, 1)), new DateOnly(2027, 1, 15),
                DateTime.Now, default);

            Assert.Equal(1, await Compter(tx, $"""
                SELECT COUNT(*) FROM {b}.AB001 a JOIN {b}.MOD010 m ON m.RSOC = a.RSOC AND m.RMODEL = 23294
                WHERE a.RSOC = 8 AND a.RDOSS = 67227 AND a.CCDCLE = 'M' AND a.CCTYPC = '2' AND a.CCMODL = 23294 AND a.CCDEV = 12865
                  AND a.CCAT = m.MCAT AND a.CCDES1 = m.MDES1 AND a.CCLRFF = m.MLRFF AND a.CCDOSP = 0 AND a.CCPXVE = 0
                """));
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {nouveau} AND F3DCLE = 'M' AND F3PAGE >= 1"));
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003C WHERE {nouveau} AND F3DCLE = 'M'"));
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0031 WHERE {nouveau} AND F3DCLE = 'M'"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB007 WHERE {nouveau} AND F7DCLE = 'M'"));
            // Texte du produit vide pour cette fiche : pas de texte libre
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0014 WHERE {nouveau} AND F14CLE = 'M'"));
            // Outil de l'élément : poses et formats de tirage ; éléments recalculés pour 65 000 exemplaires
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {nouveau} AND F3DCLE = 'M' AND F3POSE > 0 AND F3NTR > 0"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.D5000F WHERE RSOC = 8 AND RCOUT = 'C' AND RDEV = 12865 AND RVERS = 0 AND RHYPO = 1 AND DETAG = '*'"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001T WHERE {nouveau} AND CCDCLE = 'M'"));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Null(await RecopieDevisDb2.DetailExistantAsync(cnx, null, b, 8, 67227, "M", default));
        Assert.Equal(1, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB001T WHERE {nouveau} AND CCDCLE = 'M'"));
    }
}
