using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P6d : réservations de stock d'un dossier (AJ001 / AJ002)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class ReservationsDossierTests
{
    private static readonly ReferenceReservation Connue = new(true, true, "Papier", "UN");

    private static List<string> Zones(ReservationSaisie s, params ReferenceReservation[] refs) =>
        [.. ReservationsDossierService.Controler(ReservationsDossierService.Normaliser(s), refs, new DateOnly(2026, 11, 14)).Select(e => $"{e.Index}:{e.Zone}")];

    [Fact]
    public void Controles_de_la_saisie()
    {
        var s = new ReservationSaisie { TypeStock = "BC", Nature = "P", Depot = 1, DateUtilisation = new DateOnly(2026, 11, 1) };
        s.Lignes.Add(new LigneReservation { Reference = "123", Quantite = 0 });
        s.Lignes.Add(new LigneReservation { Ligne = 2, Reference = "456", Quantite = 5, Sortie = 8 });
        Assert.Equal(["-1:DateUtilisation", "0:Quantite", "1:Reference", "1:Quantite"],
            Zones(s, Connue, new ReferenceReservation(true, false, "", "")));
    }

    [Fact]
    public void Nouvelle_ligne_soldee_vide_refusee()
    {
        var s = new ReservationSaisie { TypeStock = "BC", Nature = "P", Depot = 1, DateUtilisation = new DateOnly(2026, 11, 20) };
        s.Lignes.Add(new LigneReservation { Soldee = true });
        s.Lignes.Add(new LigneReservation { Ligne = 3, Soldee = true });   // ligne enregistrée soldée : pas recontrôlée
        Assert.Equal(["0:Reference", "0:Quantite"], Zones(s, new ReferenceReservation(false, false, "", ""), Connue));
    }

    [Fact]
    public void Reference_sur_six_chiffres() =>
        Assert.Equal("000123", ReservationsDossierService.Normaliser(new ReservationSaisie { Lignes = [new() { Reference = " 123 " }] }).Lignes[0].Reference);

    // Dossier de la société 22 avec du papier à réserver : préparation, création (lien sur l'élément, réservé recalculé), puis
    // modification de la quantité, dans une transaction annulée
    [FactDb2Ecriture]
    public async Task Creation_modification_solde_reactivation_suppression_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle, type;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE, t.TSTSTO FROM {b}.AB001 a
            JOIN {b}.AB003 e ON e.RSOC = a.RSOC AND e.RDOSS = a.RDOSS AND e.F3DCLE = a.CCDCLE
            JOIN {b}.B7000F f ON f.RSOC = e.RSOC AND f.RPAPIE = e.F3PAP
            JOIN {b}.AG00F t ON t.RSOC = a.RSOC AND t.TSPOUM = 'P' AND t.TSFOUB = e.F3FOUB AND t.TSTAG <> '*' AND f.FTSTO IN (' ', t.TSTSTO)
            WHERE a.RSOC = 22 AND a.CCTAGS = ' ' AND a.CCTYPC IN ('1', '2') AND e.F3WRES = 'O' AND e.F3PAP NOT IN (0, 999999) AND e.F3TSTO IN (' ', t.TSTSTO)
            ORDER BY a.CCDATA DESC, a.CCDATM DESC FETCH FIRST 1 ROW ONLY
            """, []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle, type) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim(), Convert.ToString(rd.GetValue(2))!.Trim());
        }
        var donnees = new ReservationsDossierDb2(BaseDeTest.Configuration);
        var saisie = await donnees.PreparerAsync(22, numero, cle, type, null, default);
        Assert.NotNull(saisie);
        Assert.NotEmpty(saisie.Lignes);
        saisie.DateUtilisation ??= DateOnly.FromDateTime(DateTime.Today);
        saisie = ReservationsDossierService.Normaliser(saisie);
        Assert.Empty(ReservationsDossierService.Controler(saisie, await donnees.VerifierAsync(22, saisie, default), DateOnly.FromDateTime(DateTime.Today).AddYears(-5)));
        var ligneDossier = saisie.Lignes[0].LigneDossier;
        var reference = saisie.Lignes[0].Reference;

        async Task<decimal> Valeur(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToDecimal(await cmd.ExecuteScalarAsync() ?? 0m);
        }
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var avant = await Valeur(tx, $"SELECT COALESCE(SUM(PRQRES), 0) FROM {b}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRREF = ?", type, reference);
            var cree = await ReservationsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, numero, cle, saisie, ReservationsDossierService.Empreinte,
                DateTime.Now, default);
            Assert.True(cree.Numero > 0);
            Assert.Equal(saisie.Lignes.Count, await Valeur(tx, $"SELECT COUNT(*) FROM {b}.AJ002 WHERE RSOC = 22 AND RDRES = ?", cree.Numero));
            Assert.Equal(cree.Numero, await Valeur(tx, $"SELECT F3RES FROM {b}.AB003 WHERE RSOC = 22 AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ? AND F3WRES = 'N'",
                numero, cle, ligneDossier));
            var apres = await Valeur(tx, $"SELECT COALESCE(SUM(PRQRES), 0) FROM {b}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRREF = ?", type, reference);
            Assert.Equal(avant + saisie.Lignes.Where(l => l.Reference == reference).Sum(l => l.Quantite ?? 0), apres);

            // Modification : quantité de la première ligne + 10
            var lue = await ReservationsDossierDb2.ReservationAsync(cnx, tx, b, 22, numero, cle, cree.Numero, default);
            var modif = new ReservationSaisie
            {
                Numero = cree.Numero, TypeStock = type, Nature = "P", Depot = lue.Depot, DateUtilisation = lue.DateUtilisation, Empreinte = lue.Empreinte,
                Lignes = [.. lue.Lignes.Select(l => l.Copier())],
            };
            modif.Lignes[0].Quantite += 10;
            await ReservationsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, numero, cle, modif, ReservationsDossierService.Empreinte, DateTime.Now, default);
            Assert.Equal(apres + 10, await Valeur(tx, $"SELECT COALESCE(SUM(PRQRES), 0) FROM {b}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRREF = ?", type, reference));

            // Même saisie une seconde fois : refusée (modification concurrente)
            await Assert.ThrowsAsync<RegleMetierException>(() =>
                ReservationsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, numero, cle, modif, ReservationsDossierService.Empreinte, DateTime.Now, default));

            // Solde : plus rien de réservé ; réactivation : de nouveau réservé ; suppression : l'élément redevient à réserver
            async Task<string> Empreinte() => (await ReservationsDossierDb2.ReservationAsync(cnx, tx, b, 22, numero, cle, cree.Numero, default)).Empreinte;
            await ReservationsDossierDb2.SolderDansAsync(cnx, tx, b, 22, numero, cle, cree.Numero, await Empreinte(), ReservationsDossierService.Empreinte, true, default);
            Assert.Equal(avant, await Valeur(tx, $"SELECT COALESCE(SUM(PRQRES), 0) FROM {b}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRREF = ?", type, reference));
            await ReservationsDossierDb2.SolderDansAsync(cnx, tx, b, 22, numero, cle, cree.Numero, await Empreinte(), ReservationsDossierService.Empreinte, false, default);
            Assert.Equal(apres + 10, await Valeur(tx, $"SELECT COALESCE(SUM(PRQRES), 0) FROM {b}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRREF = ?", type, reference));
            await ReservationsDossierDb2.SupprimerDansAsync(cnx, tx, b, 22, numero, cle, cree.Numero, await Empreinte(), ReservationsDossierService.Empreinte, default);
            Assert.Equal(0, await Valeur(tx, $"SELECT COUNT(*) FROM {b}.AJ001 WHERE RSOC = 22 AND RERES = ?", cree.Numero));
            Assert.Equal(1, await Valeur(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE RSOC = 22 AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ? AND F3WRES = 'O' AND F3RES = 0",
                numero, cle, ligneDossier));
            Assert.Equal(avant, await Valeur(tx, $"SELECT COALESCE(SUM(PRQRES), 0) FROM {b}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRREF = ?", type, reference));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Valeur(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE RSOC = 22 AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ? AND F3WRES = 'N' AND F3RES = 0",
            numero, cle, ligneDossier));
    }
}
