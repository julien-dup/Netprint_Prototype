using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P7b : BAG d'un article sur un dossier (DOS595 ; AB009, ABCONTB, EVE100, AB0019, DIR100)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class BagDossierTests
{
    private static readonly DateOnly J = new(2026, 11, 10);

    private static List<string> Zones(SaisieBag s, string interlocuteur = "") =>
        [.. BagDossierService.Controler(BagDossierService.Normaliser(s), interlocuteur).Select(e => $"{e.Ligne}:{e.Zone}:{e.Position}")];

    [Fact]
    public void Controles_des_cycles()
    {
        var s = new SaisieBag
        {
            Cycles =
            [
                new() { EnvoiReel = J, Retour = J.AddDays(-1), Action = "M" },                  // retour avant l'envoi
                new() { EnvoiReel = J, Retour = J },                                            // retour sans action
                new() { Relance = J, JoursRelance = 3, EnvoiPrevu = J },                       // relance date et jours
                new() { Observation = "seulement une observation" },                           // aucune date
                new() { EnvoiPrevu = J, Action = "O" },                                         // O sans retour
            ],
        };
        Assert.Equal(["0:Retour:0", "1:Action:0", "2:Relance:0", "3:Ligne:0", "4:Retour:0"], Zones(s));
    }

    // Après une ligne validée (O), plus de ligne ; une ligne entièrement vide est simplement ignorée
    [Fact]
    public void Cycle_clos_par_un_bag_valide()
    {
        var s = new SaisieBag { Cycles = [new() { EnvoiReel = J, Retour = J, Action = "o" }, new(), new() { EnvoiPrevu = J }] };
        Assert.Equal(["2:Ligne:0"], Zones(s));                                   // index de l'écran : la ligne vide compte
        Assert.Equal(3, BagDossierService.Normaliser(s).Cycles.Count);
    }

    [Fact]
    public void Observations_sans_cycle_refusees()
    {
        Assert.Equal(["-1:Observations:0"], Zones(new SaisieBag { Observation1 = "Pantone", Cycles = [new()] }));
    }

    [Fact]
    public void Interlocuteurs_et_emails()
    {
        var s = new SaisieBag { ModeEnvoi = "4", Emails = ["a@b.fr", "contact@client.fr", "A@B.fr", "x"] };
        Assert.Equal(["-1:ModeEnvoi:0", "-1:Email:1", "-1:Email:2", "-1:Email:3"], Zones(s, "contact@client.fr"));
    }

    // TRTMSG (travail DOS595) : « RETOUR BAG NON OK » pour une modification demandée (le RPG écrivait toujours OK)
    [Fact]
    public void Textes_des_evenements_du_dossier()
    {
        Assert.Equal(("RETOUR BAG NON OK le 3/11/26", "Article : 031936  , couleur"),
            BagDossierService.TexteEvenement("RBAT", new DateOnly(2026, 11, 3), "M", false, "031936", "", "couleur"));
        Assert.Equal(("RETOUR BAG OK le 3/11/26", "Article : 031936A1,"),
            BagDossierService.TexteEvenement("RBAT", new DateOnly(2026, 11, 3), "O", false, "031936", "A1", ""));
        Assert.Equal(("Epreuve envoyee le 3/11/26", "relu"), BagDossierService.TexteEvenement("EEPR", new DateOnly(2026, 11, 3), "", true, "", "", "relu"));
    }

    [Fact]
    public void Article_blanc_dans_l_adresse()
    {
        Assert.Equal("", BagDossierService.Code("_"));
        Assert.Equal("ab12", BagDossierService.Code(" ab12 "));                // tel qu'en base, sans majuscules
    }

    // OF de la société 8 avec un BAG : retour « à modifier » sur le dernier cycle, nouveau cycle envoyé ; AB009, AB001, AB0019 (RBAT NON OK,
    // EEPR), DIR100, refus sur empreinte périmée ; transaction annulée
    [FactDb2Ecriture]
    public async Task Enregistrement_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle, article, indice;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT g.RDOSS, g.F9DCLE, TRIM(g.F9ART), TRIM(g.F9IND) FROM {b}.AB009 g
            JOIN {b}.AB001 a ON a.RSOC = g.RSOC AND a.RDOSS = g.RDOSS AND a.CCDCLE = g.F9DCLE AND a.CCTYPC = '2' AND a.CCTAGS = ' '
            WHERE g.RSOC = 8 AND g.F9ART <> ' ' AND g.F9DTER <> 0 AND g.F9DTR = 0
            ORDER BY g.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle, article, indice) = (rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3));
        }
        var lu = await BagDossierDb2.LireDansAsync(cnx, null, b, 8, numero, cle, article, indice, null, default);
        Assert.NotNull(lu);
        var empreinte = BagDossierService.Empreinte(lu.Saisie);
        var s = BagDossierService.Normaliser(lu.Saisie);
        var dernier = s.Cycles.Last(c => c.EnvoiReel is not null && c.Retour is null);
        (dernier.Retour, dernier.Action) = (dernier.EnvoiReel!.Value.AddDays(2), "M");
        s.Cycles.Add(new CycleBag { EnvoiPrevu = new DateOnly(2026, 11, 20), EnvoiReel = new DateOnly(2026, 11, 21) });
        Assert.Empty(BagDossierService.Controler(s, lu.EmailInterlocuteur));

        async Task<int> Nombre(OdbcTransaction? tx, string sql)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, default, numero, cle);
            return await rd.ReadAsync() ? rd.Entier(0) : -1;
        }
        var cycles = $"SELECT COUNT(*) FROM {b}.AB009 WHERE RSOC = 8 AND RDOSS = ? AND F9DCLE = ?";
        var evenements = $"SELECT COUNT(*) FROM {b}.AB0019 WHERE RSOC = 8 AND RDOSS = ? AND FADCLE = ?";
        var (cyclesAvant, evenementsAvant) = (await Nombre(null, cycles), await Nombre(null, evenements));
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await BagDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, "NP11", numero, cle, article, indice, s, empreinte, BagDossierService.Empreinte,
                new DateTime(2026, 11, 14, 10, 0, 0), null, default);
            Assert.Equal(cyclesAvant + 1, await Nombre(tx, cycles));
            Assert.Equal(evenementsAvant + 2, await Nombre(tx, evenements));                     // RBAT + EEPR
            Assert.Equal(1, await Nombre(tx, $"SELECT COUNT(*) FROM {b}.AB0019 WHERE RSOC = 8 AND RDOSS = ? AND FADCLE = ? AND FATE = 'RBAT' AND FATXT1 LIKE 'RETOUR BAG NON OK%' AND FADATE = 20261114"));
            Assert.Equal(1, await Nombre(tx, $"SELECT COUNT(*) FROM {b}.AB001 WHERE RSOC = 8 AND RDOSS = ? AND CCDCLE = ? AND CCBAT = 'O'"));
            var relu = await BagDossierDb2.LireDansAsync(cnx, tx, b, 8, numero, cle, article, indice, null, default);
            Assert.Equal(s.Cycles.Count, relu!.Saisie.Cycles.Count);
            Assert.Equal("M", relu.Saisie.Cycles.Single(c => c.Ligne == dernier.Ligne).Action);
            await Assert.ThrowsAsync<RegleMetierException>(() => BagDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, "NP11", numero, cle, article, indice, s,
                empreinte, BagDossierService.Empreinte, new DateTime(2026, 11, 14, 10, 0, 1), null, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(cyclesAvant, await Nombre(null, cycles));
        Assert.Equal(evenementsAvant, await Nombre(null, evenements));
    }
}
