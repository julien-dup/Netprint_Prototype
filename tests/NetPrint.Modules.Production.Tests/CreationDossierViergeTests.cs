using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2f : création d'un dossier sans source (DOS500 origine à blanc, R13)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class CreationDossierViergeTests
{
    private static CreationVierge Saisie(TypeDossier type = TypeDossier.Of) =>
        new(type, 411029, 1, " ab ", " Étiquettes essai ", "", 5_000, new DateOnly(2027, 2, 15));

    [Fact]
    public void Controles_de_la_saisie()
    {
        var s = CreationDossierViergeService.Normaliser(Saisie());
        Assert.Equal(("AB", "Étiquettes essai"), (s.Categorie, s.Designation1));
        CreationDossierViergeService.Controler(s);
        Assert.Throws<RegleMetierException>(() => CreationDossierViergeService.Controler(s with { Categorie = "" }));
        Assert.Throws<RegleMetierException>(() => CreationDossierViergeService.Controler(s with { Quantite = 0 }));
        Assert.Throws<RegleMetierException>(() => CreationDossierViergeService.Controler(s with { Categorie = "ABC" }));
        Assert.Contains("livraison", Assert.Throws<RegleMetierException>(() =>
            CreationDossierViergeService.Controler(s with { Type = TypeDossier.CommandeSimple, Date = default })).Message);
    }

    // Société 29, client d'essai 411029 1 : OF créé sans détail, BAT / maquette à N, avec devis à O, date ; transaction annulée
    [FactDb2Ecriture]
    public async Task Creation_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        string categorie;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT TRIM(CCAT) FROM {b}.AB001 WHERE RSOC = 29 AND CCAT <> ' ' ORDER BY RDOSS DESC FETCH FIRST 1 ROW ONLY", default))
        {
            Assert.True(await rd.ReadAsync());
            categorie = rd.Texte(0);
        }
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var cree = await CreationDossierViergeDb2.CreerDansAsync(cnx, tx, b, ModeCleOf.Calculee, 29, "ESSAI",
                CreationDossierViergeService.Normaliser(Saisie() with { Categorie = categorie }), DateTime.Now, default);
            await using var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT a.CCTYPC, a.CCBAT, a.CCMAQ, a.CCADEV, a.CCQTEC, a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ, a.CCMODL,
                       (SELECT COUNT(*) FROM {b}.AB003 e WHERE e.RSOC = a.RSOC AND e.RDOSS = a.RDOSS AND e.F3DCLE = a.CCDCLE)
                FROM {b}.AB001 a WHERE a.RSOC = 29 AND a.RDOSS = ? AND a.CCDCLE = ?
                """, default, cree.Numero, cree.Cle);
            Assert.True(await rd.ReadAsync());
            Assert.Equal(("2", "N", "N", "O", 5_000m, 20270215, 0), (rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Nombre(4), rd.Entier(5), rd.Entier(7)));
            Assert.True(rd.Entier(6) > 0);
            await Assert.ThrowsAsync<RegleMetierException>(() => CreationDossierViergeDb2.CreerDansAsync(cnx, tx, b, ModeCleOf.Calculee, 29, "ESSAI",
                CreationDossierViergeService.Normaliser(Saisie() with { Categorie = "§§" }), DateTime.Now, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
