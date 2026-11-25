using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using static NetPrint.Modules.Ventes.Services.TraitementAppelsEdiService;

namespace NetPrint.Modules.Ventes.Tests.Edi;

// « Prix incorrect » (lot 7) : ComparePrix du WinDev, mention dans la réponse au client, blocs signalés, écriture sur NP11F
public class PrixEdiTests
{
    [Fact]
    public void Prix_compare_comme_ComparePrix()
    {
        // Lignes EDI 8339 et 8342 de NP11F : même unité, prix différents
        Assert.True(PrixEdi.Different(130m, "LM", 1000, 273m, "LM", 1000));
        Assert.True(PrixEdi.Different(127.67m, "LM", 1000, 116m, "LM", 1000));
        Assert.False(PrixEdi.Different(3.6m, "LM", 1000, 3.6m, "LM ", 1000));
        // Unités différentes : prix EDI ramené à l'unité NetPrint par les TNUM (130 le mille = 13 le cent)
        Assert.False(PrixEdi.Different(130m, "LM", 1000, 13m, "LC", 100));
        Assert.True(PrixEdi.Different(130m, "LM", 1000, 14m, "LC", 100));
        // Unité EDI sans TNUM (« PC » sur NP11F) : différent, sauf prix NetPrint nul ; prix EDI absent : différent (WinDev)
        Assert.True(PrixEdi.Different(10m, "PC", 0, 10m, "LM", 1000));
        Assert.False(PrixEdi.Different(10m, "PC", 0, 0m, "LM", 1000));
        Assert.True(PrixEdi.Different(0m, "LM", 1000, 3.6m, "LM", 1000));
        // Converti arrondi aux 2 décimales des prix : 12,35 le mille = 1,24 le cent (1,235 ne peut pas être saisi)
        Assert.False(PrixEdi.Different(12.35m, "LM", 1000, 1.24m, "LC", 100));
    }

    [Fact]
    public void Erreur_sur_le_prix_des_lignes_rattachees()
    {
        var l = TableauBordEdiTests.Ligne();   // 979 le mille
        LienEdiBrut Lien(decimal prix, string unite, long tnum) => new(90001, "9", 2, 1, 10, 0, null, false, 0, true, prix, unite, tnum);
        Assert.False(ErreurPrix(l, 1000, [Lien(979m, "LM", 1000), Lien(97.9m, "LC", 100)]));
        // Un appel resté à l'ancien prix (facturé, ou report refusé) garde la ligne en « Prix incorrect »
        Assert.True(ErreurPrix(l, 1000, [Lien(979m, "LM", 1000), Lien(900m, "LM", 1000)]));
        Assert.False(ErreurPrix(l, 1000, []));
    }

    [Fact]
    public void Mention_ajoutee_une_fois_et_retiree_quand_le_prix_est_bon()
    {
        Assert.Equal("Livré en deux fois\nPrix incorrect", PrixEdi.Reponse("Livré en deux fois", true));
        Assert.Equal("Livré en deux fois\nPrix incorrect", PrixEdi.Reponse("Livré en deux fois\r\nPrix incorrect", true));
        Assert.Equal("Prix incorrect", PrixEdi.Reponse("", true));
        // Réponses du WinDev : mention précédée d'un CR LF, ou au milieu d'une ligne
        Assert.Equal("", PrixEdi.SansMention("\r\nPrix incorrect"));
        Assert.Equal("Livré en deux fois", PrixEdi.Reponse("Livré en deux fois\r\nPrix incorrect", false));
        Assert.Equal("Livré en deux fois.", PrixEdi.SansMention("Livré en deux fois. Prix incorrect"));
        // La mention garde sa place dans les 200 caractères de EDREPONSE ; une saisie trop longue est refusée avant
        var longue = PrixEdi.Reponse(new string('x', 200), true);
        Assert.Equal(200, longue.Length);
        Assert.EndsWith("\nPrix incorrect", longue);
        Assert.False(PrixEdi.TropLongue(new string('x', 185), true));
        Assert.True(PrixEdi.TropLongue(new string('x', 186), true));
        Assert.False(PrixEdi.TropLongue(new string('x', 200), false));
        Assert.False(PrixEdi.TropLongue(string.Join("\r\n", Enumerable.Repeat(new string('x', 49), 4)), false));   // sauts de ligne comptés pour 1
    }

    [Fact]
    public void Bloc_signale_quand_le_prix_de_la_ligne_a_la_demande_differe()
    {
        // Ligne EDI : 979 le mille
        BlocEdiBrut[] blocs = [new(90001, "X", 90001, "9", 1, "DIOR", 979m, "LM", 0, 0, 1000), new(90011, "X", 90011, "9", 1, "DIOR", 97.9m, "LC", 0, 0, 100),
                               new(90021, "X", 90021, "9", 1, "DIOR", 900m, "LM", 0, 0, 1000)];
        var t = Composer(TableauBordEdiTests.Ligne(), ModeTraitementEdi.Reponse, blocs, [], [], 1000);
        Assert.Equal([false, false, true], t.Blocs.Select(b => b.PrixDifferent));
    }

    // ---------- NP11F ----------

    [FactDb2]
    public async Task Tnum_des_unites_de_prix()
    {
        var donnees = new TraitementAppelsEdiDb2(BaseDeTest.Configuration);
        Assert.Equal(1000, await donnees.TnumAsync(BaseDeTest.Societe, "LM", default));
        Assert.Equal(0, await donnees.TnumAsync(BaseDeTest.Societe, "PC", default));   // reçue par EDI, absente de AA00083
    }

    private const long IdEssai = 999_999_906;

    [FactDb2Ecriture]
    public async Task Indicateur_et_mention_ecrits_sans_toucher_au_statut()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        const int s = BaseDeTest.Societe;
        var donnees = new TraitementAppelsEdiDb2(BaseDeTest.Configuration);
        try
        {
            await Executer(cnx, $"DELETE FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}");
            await Executer(cnx, $"INSERT INTO NP11F.EDI100 (RSOC, ID, EDCOMMANDE, EDPOSTE, EDTYPM, EDSTAT, EDREPONSE, EDERRPX) VALUES ({s}, {IdEssai}, 'TST-PRIX', '00010', '1', 'CO', 'OK', 'N')");

            Assert.True(await donnees.MarquerPrixAsync(s, IdEssai, true, PrixEdi.Reponse("OK", true), "CO", false, default));
            Assert.Equal("O", await Texte(cnx, $"SELECT EDERRPX FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            Assert.Equal("CO", await Texte(cnx, $"SELECT EDSTAT FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            Assert.EndsWith(PrixEdi.Mention, await Texte(cnx, $"SELECT EDREPONSE FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            // Indicateur ou statut changés entre-temps (autre poste) : rien n'est écrit
            Assert.False(await donnees.MarquerPrixAsync(s, IdEssai, false, "OK", "CO", false, default));
            Assert.False(await donnees.MarquerPrixAsync(s, IdEssai, false, "OK", "VA", true, default));

            // Traitement : EDERRPX écrit avec le statut ; null le laisse tel quel
            await donnees.MettreAJourAsync(s, IdEssai, "VA", 10, null, "OK", false, default, erreurPrix: false);
            Assert.Equal("N", await Texte(cnx, $"SELECT EDERRPX FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            await Executer(cnx, $"UPDATE NP11F.EDI100 SET EDERRPX = 'O' WHERE RSOC = {s} AND ID = {IdEssai}");
            await donnees.MettreAJourAsync(s, IdEssai, "VA", 10, null, "OK", false, default);
            Assert.Equal("O", await Texte(cnx, $"SELECT EDERRPX FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
        }
        finally
        {
            await Executer(cnx, $"DELETE FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}");
        }
    }

    private static async Task<string> Texte(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        return Convert.ToString(await cmd.ExecuteScalarAsync())!.Trim();
    }

    private static async Task Executer(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        await cmd.ExecuteNonQueryAsync();
    }
}
