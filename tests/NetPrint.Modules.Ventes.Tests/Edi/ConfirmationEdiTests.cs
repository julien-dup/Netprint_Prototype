using System.Data.Odbc;
using System.Text;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Tests.Edi;

// Confirmation des lignes EDI (lot 4) : message ORDRSP identique à celui du WinDev, lignes proposées, dépôt et transaction
public class ConfirmationEdiTests
{
    private static DonneesOrdrsp Dior(string reponse = "", string contrat = "", bool ecart = false, params (DateOnly?, long)[] livraisons) => new(
        "4505551193", "00010", "7424266243", contrat, reponse, ecart, "3013489010009", "100932", "0002480379", "1831",
        "3013489099998", "3700852100015", "Parfums Christian Dior U0", "Cosmetic Park - Lieu dit les 3 Arches", "45760",
        "BOIGNY SUR BIONNE", livraisons.Length > 0 ? livraisons : [(new DateOnly(2025, 7, 7), 3000)]);

    [Fact]
    public void Message_identique_au_fichier_envoye_par_le_WinDev()
    {
        // ordrsp-DIOR-20251118-13481676.edi, déposé par FEN_Confirmation sur l'AS400 de test
        const string attendu = """
            UNA:+.? '
            UNB+UNOC:3+3700852100015:14+3013489099998:14+251118:1348+1857++ORDRSP++++1'
            UNH+1831+ORDRSP:D:96A:UN'
            BGM+231+4505551193'
            DTM+137:20251118:102'
            RFF+ON:4505551193'
            NAD+BY+3013489010009::9'
            NAD+ST+0002480379::9++Parfums Christian Dior U0+Cosmetic Park - Lieu dit les 3 Arch:es+BOIGNY SUR BIONNE++45760+FR'
            NAD+SU+100932::9'
            LIN+00010+5+7424266243:IN'
            QTY+21:3000:EA'
            DTM+55:20250707:102'
            FTX+PUR+++'
            RFF+BC:'
            UNS+S'
            UNT+14+1831'
            UNZ+1+1857'

            """;
        Assert.Equal(attendu.ReplaceLineEndings("\r\n"), Ordrsp.Composer(Dior(), 1857, new DateTime(2025, 11, 18, 13, 48, 16)));
    }

    [Fact]
    public void Un_groupe_LIN_par_date_avec_ecart_reponse_et_contrat()
    {
        var m = Ordrsp.Composer(Dior("Livré en 2 fois : 1+1 ? oui l'an prochain", "C'1", true,
            (new DateOnly(2026, 12, 1), 500), (new DateOnly(2026, 12, 8), 700)), 7, new DateTime(2026, 11, 25, 9, 5, 0));
        var segments = m.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, segments.Count(s => s == "LIN+00010+6+7424266243:IN'"));
        Assert.Contains("QTY+21:500:EA'", segments);
        Assert.Contains("DTM+55:20261208:102'", segments);
        Assert.Contains("FTX+PUR+++Livré en 2 fois ?: 1?+1 ?? oui l?'an prochain'", segments);
        Assert.Contains("RFF+BC:C?'1'", segments);
        // UNH à UNT : 7 segments d'en-tête, 5 par date, UNS et UNT
        Assert.Equal("UNT+19+1831'", segments[^2]);
        Assert.Equal("UNZ+1+7'", segments[^1]);
    }

    [Fact]
    public void Echappement_et_decoupage_en_elements()
    {
        Assert.Equal("a?:b?+c?'d??", Ordrsp.Echapper(" a:b+c'd? "));
        Assert.Equal("", Ordrsp.Elements("   ", 35));
        Assert.Equal("abc:de", Ordrsp.Elements("abcde", 3));
        // Un découpage ne sépare jamais « ? » du caractère qu'il échappe
        Assert.Equal("ab?':cd", Ordrsp.Elements("ab'cd", 3));
        Assert.Equal(70 + 1 + 5, Ordrsp.Elements(new string('x', 75), 70).Length);
        // Les morceaux ne sont pas rognés : l'espace en 3e position reste
        Assert.Equal("ab :cd", Ordrsp.Elements("ab cd", 3));
        // Hors jeu UNOC : jamais un « ? » qui échapperait la lettre suivante
        Assert.Equal("l?'article coeur ?? 5 EUR - ok", Ordrsp.Echapper("l’article cœur ? 5 € – ok"));
        Assert.Equal("a b", Ordrsp.Echapper("a\tb"));
    }

    [Fact]
    public void Nom_du_fichier_unique_et_sans_caractere_interdit()
    {
        var t = new DateTime(2025, 11, 18, 13, 48, 16, 760);
        Assert.Equal("ordrsp-DIOR-20251118-13481676.edi", Ordrsp.NomFichier("DIOR", t, _ => false));
        Assert.Equal("ordrsp-GUERL PPG-20251118-13481676.edi", Ordrsp.NomFichier("GUERL PPG", t, _ => false));   // comme le WinDev
        Assert.Equal("ordrsp-A_B_C-20251118-13481676.edi", Ordrsp.NomFichier("A/B:C", t, _ => false));
        // Nom déjà pris : centième suivante
        Assert.Equal("ordrsp-DIOR-20251118-13481677.edi", Ordrsp.NomFichier("DIOR", t, n => n.EndsWith("76.edi")));
        Assert.Equal("DIOR", Ordrsp.ClientFichier(TableauBordEdiTests.Ligne()));
        Assert.Equal("3013489010009", Ordrsp.ClientFichier(TableauBordEdiTests.Ligne() with { CompteClient = 0 }));
    }

    [Fact]
    public void Lignes_proposees_a_la_confirmation_et_a_la_reemission()
    {
        var l = TableauBordEdiTests.Ligne(statut: "VA", liees: 1, qteLiee: 500);
        Assert.True(RegleConfirmationEdi.Eligible(l, false));
        Assert.True(RegleConfirmationEdi.Eligible(l with { Statut = "VM" }, false));
        Assert.False(RegleConfirmationEdi.Eligible(l with { Statut = "AT" }, false));
        Assert.False(RegleConfirmationEdi.Eligible(l with { Statut = "CO" }, false));
        Assert.Contains("aucune ligne NetPrint", RegleConfirmationEdi.Refus(l with { LignesLiees = 0 }, false));

        var co = TableauBordEdiTests.Ligne(statut: "CO", liees: 1, qteLiee: 500, qteLivree: 100);
        Assert.True(RegleConfirmationEdi.Eligible(co, true));
        Assert.True(RegleConfirmationEdi.Eligible(co with { Statut = "CM" }, true));
        Assert.False(RegleConfirmationEdi.Eligible(co with { TypeMessage = "3" }, true));
        Assert.False(RegleConfirmationEdi.Eligible(co with { QuantiteLivree = 500 }, true));   // livrée
        Assert.False(RegleConfirmationEdi.Eligible(l, true));
        Assert.Contains("livrée", RegleConfirmationEdi.Refus(co with { QuantiteLivree = 500 }, true));
        Assert.Null(RegleConfirmationEdi.Refus(co, true));
    }

    [Fact]
    public async Task Depot_sous_nom_provisoire_puis_publication()
    {
        var dossier = Directory.CreateTempSubdirectory("ordrsp").FullName;
        try
        {
            var depot = new DepotOrdrsp(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Edi:DossierOrdrsp"] = dossier }).Build());
                        var provisoire = await depot.EcrireAsync(depot.Verifier("/home/EDI-PPG"), "ordrsp-X-1.edi", "UNA:+.? 'é", default);
            Assert.True(depot.Pris(dossier, "ordrsp-X-1.edi"));
            await Assert.ThrowsAsync<IOException>(() => depot.EcrireAsync(dossier, "ordrsp-X-1.edi", "x", default));   // jamais écrasé
            Assert.EndsWith(".edi.part", provisoire);
            Assert.Empty(Directory.GetFiles(dossier, "*.edi"));   // le script PHP ne prend que les .edi / .txt
            depot.Publier(provisoire);
            var fichier = Assert.Single(Directory.GetFiles(dossier));
            Assert.EndsWith("ordrsp-X-1.edi", fichier);
            byte[] attendu = [.. "UNA:+.? '"u8.ToArray(), 0xE9];   // UNOC : ISO 8859-1
            Assert.Equal(attendu, File.ReadAllBytes(fichier));
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public void Dossier_de_depot_sur_le_partage_de_l_AS400()
    {
        DepotOrdrsp Depot(params (string, string)[] v) =>
            new(new ConfigurationBuilder().AddInMemoryCollection(v.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build());

        Assert.Equal(@"\\192.168.99.1\home\EDI-PPG\ordrsp", Depot(("ConnectionStrings:Db2", "Driver={IBM i Access ODBC Driver};System=192.168.99.1;DBQ=NP11F")).Dossier("/home/EDI-PPG"));
        Assert.Equal(@"\\AS400\home\EDI-PPG\ordrsp", Depot(("Edi:HoteIfs", "AS400"), ("ConnectionStrings:Db2", "System=X")).Dossier("/home/EDI-PPG/"));
        Assert.Throws<RegleMetierException>(() => Depot(("Edi:HoteIfs", "AS400")).Dossier(" "));
    }

    // ---------- NP11F (écriture) ----------

    private const long IdEssai = 999_999_902;

    [FactDb2Ecriture]
    public async Task Confirmation_compteur_statut_et_fichier_dans_la_meme_transaction()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        const int s = BaseDeTest.Societe;
        var dossier = Directory.CreateTempSubdirectory("ordrsp").FullName;
        var config = new ConfigurationBuilder().AddConfiguration(BaseDeTest.Configuration)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Edi:DossierOrdrsp"] = dossier }).Build();
        var donnees = new ConfirmationEdiDb2(config);
        var depot = new DepotOrdrsp(config);
        try
        {
            await Nettoyer(cnx);
            // Ligne EDI d'essai validée avec écart, rattachée à une ligne NEG100 existante (lecture seule)
            var (dossierCde, cle, ligne, date) = await Scalaire4(cnx, $"SELECT RDOSS, DNDCLE, DNNLIG, DNDLIV FROM NP11F.NEG100 WHERE RSOC = {s} AND DNDLIV > 20250000 AND DNQTEC > 0 FETCH FIRST 1 ROW ONLY");
            await Executer(cnx, $"INSERT INTO NP11F.EDI100 (RSOC, ID, EDCOMMANDE, EDPOSTE, EDRFIMP, EDSTAT, EDECART, EDIDENTC, EDIDMSG, EDGLNC, EDGLNF, EDRS, EDVILLE, EDPOST) VALUES ({s}, {IdEssai}, 'TSTCONF', '00010', 'REFTST', 'VA', 'O', '999', 'M1', '111', '222', 'Essai', 'VILLE', '45000')");
            await Executer(cnx, $"INSERT INTO NP11F.EDI105 (RSOC, ID, LEDOSS, LEDCLE, LELIGC, LELIGAD) VALUES ({s}, {IdEssai}, {dossierCde}, '{cle}', {ligne}, 0)");
            var compteur = await Compteur(cnx);

            // Un échec du dépôt annule tout : statut et compteur inchangés
            await Assert.ThrowsAsync<IOException>(() => donnees.ConfirmerAsync(s, IdEssai, false, (_, _, _) => throw new IOException("partage absent"), default));
            Assert.Equal("VA", await Statut(cnx));
            Assert.Equal(compteur, await Compteur(cnx));

            // Confirmation : CM (avec écart), compteur + 1, fichier du n° d'échange
            string? provisoire = null;
            await donnees.ConfirmerAsync(s, IdEssai, false, async (d, n, chemin) =>
            {
                Assert.Equal(compteur + 1, n);
                Assert.Equal(BaseDb2Date(date), Assert.Single(d.Livraisons).Date);
                provisoire = await depot.EcrireAsync(depot.Verifier(chemin), Ordrsp.NomFichier("TST", DateTime.Now, x => depot.Pris(dossier, x)), Ordrsp.Composer(d, n, DateTime.Now), default);
            }, default);
            depot.Publier(provisoire!);
            Assert.Equal("CM", await Statut(cnx));
            Assert.Equal(compteur + 1, await Compteur(cnx));
            var contenu = File.ReadAllText(Assert.Single(Directory.GetFiles(dossier, "*.edi")), Encoding.Latin1);
            Assert.Contains("LIN+00010+6+REFTST:IN'", contenu);
            Assert.Contains($"UNZ+1+{compteur + 1}'", contenu);

            // Déjà confirmée : refusée sans consommer de n° ; réémission : nouveau n°, statut inchangé
            await Assert.ThrowsAsync<RegleMetierException>(() => donnees.ConfirmerAsync(s, IdEssai, false, (_, _, _) => Task.CompletedTask, default));
            Assert.Equal(compteur + 1, await Compteur(cnx));
            await donnees.ConfirmerAsync(s, IdEssai, true, (_, n, _) => { Assert.Equal(compteur + 2, n); return Task.CompletedTask; }, default);
            Assert.Equal("CM", await Statut(cnx));
        }
        finally
        {
            await Nettoyer(cnx);
            Directory.Delete(dossier, true);
        }
    }

    private static DateOnly? BaseDb2Date(int aaaammjj) => NetPrint.Socle.Donnees.BaseDb2.DateAAAAMMJJ(aaaammjj);

    private static async Task Nettoyer(OdbcConnection cnx)
    {
        await Executer(cnx, $"DELETE FROM NP11F.EDI105 WHERE RSOC = {BaseDeTest.Societe} AND ID = {IdEssai}");
        await Executer(cnx, $"DELETE FROM NP11F.EDI100 WHERE RSOC = {BaseDeTest.Societe} AND ID = {IdEssai}");
    }

    private static async Task<string> Statut(OdbcConnection cnx)
    {
        await using var cmd = new OdbcCommand($"SELECT EDSTAT FROM NP11F.EDI100 WHERE RSOC = {BaseDeTest.Societe} AND ID = {IdEssai}", cnx);
        return Convert.ToString(await cmd.ExecuteScalarAsync())!.Trim();
    }

    private static async Task<int> Compteur(OdbcConnection cnx)
    {
        await using var cmd = new OdbcCommand($"SELECT TNUM FROM NP11F.AA00082 WHERE RSOC = {BaseDeTest.Societe} AND RTABLE = 'ED' AND RARG = ' '", cnx);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<(int, string, int, int)> Scalaire4(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim(), Convert.ToInt32(rd.GetValue(2)), Convert.ToInt32(rd.GetValue(3)));
    }

    private static async Task Executer(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        await cmd.ExecuteNonQueryAsync();
    }
}
