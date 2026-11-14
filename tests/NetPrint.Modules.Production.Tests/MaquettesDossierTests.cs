using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P7c : maquettes d'un dossier (DOSMAQ ; ABMAQ, AB0019, DIR100)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class MaquettesDossierTests
{
    private static readonly DateOnly J = new(2026, 11, 10);

    private static List<string> Zones(IReadOnlyList<Maquette> m, IReadOnlyList<Maquette>? enBase = null) =>
        [.. MaquettesDossierService.Controler(MaquettesDossierService.Normaliser(m), enBase ?? []).Select(e => $"{e.Ligne}:{e.Zone}")];

    [Fact]
    public void Controles_des_maquettes()
    {
        List<Maquette> m =
        [
            new() { Envoi = J, Retour = J.AddDays(-1) },               // retour avant l'envoi
            new() { Observation = "sans envoi" },                      // envoi exigé
            new() { Envoi = J },                                       // précédente non envoyée
            new() { Envoi = J, Relance = J.AddDays(-2) },              // relance avant l'envoi
            new() { Envoi = J, Relance = J, JoursRelance = 2 },        // date et jours
            new(),                                                     // vide : ignorée
            new() { Envoi = J, JoursRelance = -2 },                   // jours négatifs : refusés, pas effacés
        ];
        Assert.Equal(["0:Retour", "1:Envoi", "2:Envoi", "3:Relance", "4:Relance", "6:Relance"], Zones(m));
    }

    // Une maquette retournée ne se modifie ni ne se retire ; plus de 5 maquettes possibles
    [Fact]
    public void Maquette_retournee_figee()
    {
        var retournee = new Maquette { Ligne = 1, Envoi = J, Retour = J };
        var modifiee = retournee.Copier();
        modifiee.Observation = "changée";
        Assert.Equal(["0:Ligne"], Zones([modifiee], [retournee]));
        Assert.Equal(["-1:Ligne"], Zones([], [retournee]));
        Assert.Empty(Zones([.. Enumerable.Range(0, 7).Select(_ => new Maquette { Envoi = J })]));
    }

    [Fact]
    public void Texte_de_l_evenement()
    {
        Assert.Equal("Tracé  envoyé le 3/11/2026", MaquettesDossierService.TexteEvenement("EEPR", new DateOnly(2026, 11, 3)));
        Assert.Equal("Tracé  retourné le 3/11/2026", MaquettesDossierService.TexteEvenement("RMAQ", new DateOnly(2026, 11, 3)));
    }

    // Dossier de la société 8 (maquette prévue posée dans la transaction) : maquette envoyée puis retournée, nouvelle maquette envoyée ; ABMAQ, AB0019, DIR100 ; transaction annulée
    [FactDb2Ecriture]
    public async Task Enregistrement_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT RDOSS, CCDCLE FROM {b}.AB001 WHERE RSOC = 8 AND CCTYPC IN ('1', '2') AND CCTAGS = ' '
            ORDER BY RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (rd.Entier(0), rd.Texte(1));
        }
        var lu = await MaquettesDossierDb2.LireDansAsync(cnx, null, b, 8, numero, cle, null, default);
        Assert.NotNull(lu);
        var empreinte = MaquettesDossierService.Empreinte(lu.Maquettes);
        List<Maquette> m = [.. lu.Maquettes.Select(x => x.Copier()), new() { Envoi = J, Retour = J.AddDays(3), Observation = "essai" }, new() { Envoi = J.AddDays(4) }];

        async Task<int> Nombre(OdbcTransaction? tx, string table, string zone)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, $"SELECT COUNT(*) FROM {b}.{table} WHERE RSOC = 8 AND RDOSS = ? AND {zone} = ?", default, numero, cle);
            return await rd.ReadAsync() ? rd.Entier(0) : -1;
        }
        var avant = (await Nombre(null, "ABMAQ", "F9DCLE"), await Nombre(null, "AB0019", "FADCLE"), await Nombre(null, "DIR100", "CCDCLE"));
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            // Maquette prévue dans l'en-tête (annulé avec le reste)
            await using (var cmd = Db2Production.Commande(cnx, tx, $"UPDATE {b}.AB001 SET CCMAQ = 'O' WHERE RSOC = 8 AND RDOSS = ? AND CCDCLE = ?", [numero, cle]))
                await cmd.ExecuteNonQueryAsync();
            await MaquettesDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, "NP11", numero, cle, m, empreinte, MaquettesDossierService.Empreinte,
                new DateTime(2026, 11, 14, 10, 0, 0), null, default);
            Assert.Equal(avant.Item1 + 2, await Nombre(tx, "ABMAQ", "F9DCLE"));
            Assert.Equal(avant.Item2 + 2, await Nombre(tx, "AB0019", "FADCLE"));         // RMAQ de la 1re (retour direct), EEPR de la 2e
            Assert.Equal(avant.Item3 + 2, await Nombre(tx, "DIR100", "CCDCLE"));         // MAQ 4 et MAQ 3
            var relu = await MaquettesDossierDb2.LireDansAsync(cnx, tx, b, 8, numero, cle, null, default);
            Assert.Contains(relu!.Maquettes, x => x.Observation == "essai" && x.Retournee);
            await Assert.ThrowsAsync<RegleMetierException>(() => MaquettesDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, "NP11", numero, cle, m, empreinte,
                MaquettesDossierService.Empreinte, new DateTime(2026, 11, 14, 10, 0, 1), null, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(avant, (await Nombre(null, "ABMAQ", "F9DCLE"), await Nombre(null, "AB0019", "FADCLE"), await Nombre(null, "DIR100", "CCDCLE")));
    }
}
