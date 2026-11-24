using System.Data.Odbc;
using System.Text;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

// Fichier d'import Sage Ligne 100 (FAC216, PTYPEC 10)
public class ComptabilisationSageTests
{
    private static readonly ParametresComptabilisation P = new("VT", "AV", PrefixeAnnee: false);

    private static readonly ReferencesSage References = new(
        new Dictionary<CompteComptable, string> { [new CompteComptable(411000, 1)] = "CGUERL" },
        new Dictionary<int, string> { [213] = "MAUD FLEURET DIEULOT" },
        new Dictionary<string, string> { ["2"] = "CD55" },
        new Dictionary<string, int>());

    private static PieceAEcrire Piece(int numero, bool avoir = false, int representant = 213, ParametresComptabilisation? p = null)
    {
        var f = new EnteteEcritures(numero, new DateOnly(2023, 7, 21), avoir, new CompteComptable(411000, 1), "GUERLAIN", 100m, 0, 0, 0, 20m,
            new DateOnly(2023, 8, 31), "VR", "N", representant, new CompteComptable(445710, 0), "2", null);
        var lignes = new[] { new LigneEcritures(1, "2", "V", "2", 100m, 0, new CompteComptable(706000, 0), null, 20) };
        return new PieceAEcrire(f, 1, EcrituresFacture.Calculer(f, lignes, p ?? P));
    }

    [Fact]
    public void Fichier_au_format_de_FAC216()
    {
        var contenu = FichierSage.Contenu([Piece(70003)], References);
        var l = contenu.Split("\r\n");
        Assert.Equal(["#FLG 000", "#VER 14", "#DEV EUR", "#MECG"], l[..4]);
        Assert.Equal("#FIN", l[^2]);
        Assert.Equal("", l[^1]);
        Assert.Equal(3, l.Count(x => x == "#MECG"));    // client, ventes, TVA

        // Écriture client : journal, dates JJMMAA, pièce, compte, tiers Sage, sens débit, montant TTC, représentant
        var client = l[4..44];
        Assert.Equal(["VT", "210723", "210723", "070003", "070003", "", "411000", "", "CGUERL", ""], client[..10]);
        Assert.Equal("310823", client[12]);
        Assert.Equal(("0", "000000000120,00", "000000000120,00"), (client[16], client[17], client[24]));
        Assert.Equal("", client[25]);                     // pas de code taxe sur le client
        Assert.Equal(("#MIVA", "MAUD FLEURET DIEULOT"), (client[37], client[38]));

        // Ventes : crédit, sans tiers, code taxe Sage du code TVA de la ligne
        var debut = Array.IndexOf(l, "706000") - 6;
        var ventes = l[debut..(debut + 40)];
        Assert.Equal(("706000", "", "1", "000000000100,00", "CD55"), (ventes[6], ventes[8], ventes[16], ventes[17], ventes[25]));
    }

    [Fact]
    public void Avoir_au_journal_des_avoirs_et_representant_inconnu_vide()
    {
        var l = FichierSage.Contenu([Piece(70005, avoir: true, representant: 99)], References).Split("\r\n");
        Assert.Equal(("AV", "1", ""), (l[4], l[20], l[42]));   // journal des avoirs PJALA (David, 24/11), client au crédit, pas de « #MIVA » répété
    }

    [Fact]
    public void Tiers_montants_et_nom()
    {
        Assert.Equal("CGUERL", FichierSage.Tiers(new CompteComptable(411000, 1), References));
        Assert.Equal("0000059", FichierSage.Tiers(new CompteComptable(411000, 59), References));   // client inconnu
        Assert.Equal("59", FichierSage.Tiers(new CompteComptable(431000, 59), References));
        Assert.Equal("", FichierSage.Tiers(new CompteComptable(445710, 0), References));
        Assert.Equal("", FichierSage.Tiers(new CompteComptable(706000, 12), References));
        Assert.Equal("000012345678,90", FichierSage.Montant(12345678.9m));
        var avecSaut = References with { Representants = new Dictionary<int, string> { [213] = "MAUD\r\nFLEURET" } };
        Assert.Equal("MAUD FLEURET", FichierSage.Contenu([Piece(1)], avecSaut).Split("\r\n")[42]);
        // Journaux de FAC010 jamais inventés : PJALV pour une facture, PJALA pour un avoir
        var sansVentes = P with { JournalVentes = "" };
        var sage = new SocieteComptabilisation(sansVentes, FichierSage.Type, 0, false, null);
        Assert.Contains("(PJALV)", ComptabilisationService.Refus(sage, [Piece(1, p: sansVentes)], 0, false));
        Assert.Null(ComptabilisationService.Refus(sage, [Piece(1, avoir: true, p: sansVentes)], 0, false));
        Assert.Contains("(PJALA)", ComptabilisationService.Refus(sage, [Piece(1, avoir: true, p: P with { JournalAvoirs = "" })], 0, false));
        Assert.Equal("NORTIERVentes-031126-091502.TXT", FichierSage.Nom("NORTIER ", new DateTime(2026, 11, 3, 9, 15, 2)));
        Assert.Equal([0xE9], FichierSage.Encodage.GetBytes("é"));
    }
}

// Lecture réelle sur NP11F : les 4 factures éditées et pas comptabilisées de la société 55 (Sage, NORTIER)
public class ComptabilisationSageBaseTests(ITestOutputHelper sortie)
{
    private const int Soc = 55;

    private static async Task<(SocieteComptabilisation Societe, List<PieceAEcrire> Pieces)> LireAsync(ComptabilisationDb2 donnees)
    {
        var lu = await donnees.LireAsync(Soc, new SelectionComptabilisation(NumeroDu: 60001, NumeroAu: 100003), 500, default);
        Assert.NotNull(lu);
        return (lu.Value.Societe, [.. lu.Value.Factures.Select(f => new PieceAEcrire(f.Entete, f.SocieteComptable,
            EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres)))]);
    }

    [FactDb2(Skip = "Société 55 (Sage, NORTIER) supprimée de NP11F par David le 13/11 : plus de société en Sage pour ce test")]
    public async Task Fichier_des_factures_de_la_societe_55()
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        var (societe, pieces) = await LireAsync(donnees);
        Assert.Equal(FichierSage.Type, societe.Type);
        Assert.Equal([60001, 70003, 70004, 100003], pieces.Select(p => p.Facture.Numero).Order());
        var (references, nomCourt) = await donnees.ReferencesSageAsync(Soc, pieces, default);
        Assert.Equal("NORTIER", nomCourt);
        var contenu = FichierSage.Contenu(pieces, references);
        sortie.WriteLine(contenu[..Math.Min(contenu.Length, 1500)]);
        Assert.Equal(pieces.Sum(p => p.Piece.Ecritures.Count), contenu.Split("\r\n").Count(x => x == "#MECG"));
        Assert.Contains("\r\nCGUERL\r\n", contenu);
        Assert.Contains("\r\nCMULTALER\r\n", contenu);
        Assert.Contains("\r\nMAUD FLEURET DIEULOT\r\n", contenu);
        Assert.Contains("\r\nBAPTISTE GAZEAU\r\n", contenu);
        foreach (var p in pieces) sortie.WriteLine($"{p.Facture.Numero} : {p.Piece.Ecritures.Count} écritures, {string.Join(" ; ", p.Piece.Anomalies)}");
    }

    // Marque réelle des 4 factures d'essai (FAC080 journalisé), puis regénération (rien ne change) ; FAC080 remis à la fin
    [FactDb2Ecriture(Skip = "Société 55 (Sage, NORTIER) supprimée de NP11F par David le 13/11 : plus de société en Sage pour ce test")]
    public async Task Factures_marquees_comptabilisees_puis_regenerees_sans_changement()
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        var (_, pieces) = await LireAsync(donnees);
        Assert.Equal(4, pieces.Count);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var avant = new List<object[]>();
        foreach (var p in pieces) avant.Add(await LigneAsync(cnx, $"SELECT FDCOMP, FDCODA, FDCODM, FDCODJ FROM NP11F.FAC080 WHERE {CleFacture}", Cle(p.Facture)));
        try
        {
            await donnees.MarquerComptabiliseesAsync(Soc, pieces, false, DateTime.Now, default);
            foreach (var p in pieces)
            {
                var l = await LigneAsync(cnx, $"SELECT FDCOMP, FDCODA, FDCODM, FDCODJ FROM NP11F.FAC080 WHERE {CleFacture}", Cle(p.Facture));
                Assert.Equal(("O", DateTime.Today.Year, DateTime.Today.Day), (l[0].ToString(), Convert.ToInt32(l[1]), Convert.ToInt32(l[3])));
            }
            // Second passage : refusé, rien n'est changé
            await Assert.ThrowsAsync<RegleMetierException>(() => donnees.MarquerComptabiliseesAsync(Soc, pieces, false, DateTime.Now, default));

            // Regénération : les mêmes factures, déjà comptabilisées, gardent leur date
            await donnees.MarquerComptabiliseesAsync(Soc, pieces, true, DateTime.Now.AddDays(3), default);
            foreach (var p in pieces)
                Assert.Equal(DateTime.Today.Day, Convert.ToInt32((await LigneAsync(cnx, $"SELECT FDCODJ FROM NP11F.FAC080 WHERE {CleFacture}", Cle(p.Facture)))[0]));
            // Verrou de la société comptable libéré (un autre test peut tenir le sien en même temps)
            foreach (var s in pieces.Select(p => p.SocieteComptable).Distinct())
                Assert.Empty(await LignesAsync(cnx, "SELECT * FROM NP11F.PRTLCK WHERE PLFIC = 'COMPTA' AND PLCLE = ?", $"{s:0000}"));
        }
        finally
        {
            foreach (var (p, a) in pieces.Zip(avant))
                await ExecuterAsync(cnx, $"UPDATE NP11F.FAC080 SET FDCOMP = ?, FDCODA = ?, FDCODM = ?, FDCODJ = ? WHERE {CleFacture}",
                    [a[0], a[1], a[2], a[3], .. Cle(p.Facture)]);
        }
        foreach (var (p, a) in pieces.Zip(avant))
            Assert.Equal(a, await LigneAsync(cnx, $"SELECT FDCOMP, FDCODA, FDCODM, FDCODJ FROM NP11F.FAC080 WHERE {CleFacture}", Cle(p.Facture)));
    }

    private const string CleFacture = "RSOC = ? AND RNFAC = ? AND FDANNE = ? AND FDMOIS = ? AND FDJOUR = ?";
    private static object[] Cle(EnteteEcritures f) => [Soc, f.Numero, f.Date.Year, f.Date.Month, f.Date.Day];

    private static async Task<List<object[]>> LignesAsync(OdbcConnection cnx, string sql, params object[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        await using var rd = await cmd.ExecuteReaderAsync();
        var lignes = new List<object[]>();
        while (await rd.ReadAsync())
        {
            var l = new object[rd.FieldCount];
            rd.GetValues(l);
            lignes.Add(l);
        }
        return lignes;
    }

    private static async Task<object[]> LigneAsync(OdbcConnection cnx, string sql, object[] valeurs) => (await LignesAsync(cnx, sql, valeurs)).Single();

    private static async Task ExecuterAsync(OdbcConnection cnx, string sql, params object[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        await cmd.ExecuteNonQueryAsync();
    }
}
