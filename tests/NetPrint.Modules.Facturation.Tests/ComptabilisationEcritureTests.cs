using System.Data.Odbc;
using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

public class ComptabilisationEcritureTests
{
    private static readonly ParametresComptabilisation P = new("02", "02", PrefixeAnnee: true);
    private static readonly SocieteComptabilisation Societe = new(P, ComptabilisationService.ComptaIntegree, 0, false, null);

    private static PieceAEcrire Piece(int numero, string codeLigne = "2", string journal = "02")
    {
        var f = new EnteteEcritures(numero, new DateOnly(2026, 9, 24), false, new CompteComptable(411031, 122), "CLIENT", 100m, 0, 0, 0, 20m,
            new DateOnly(2026, 10, 31), "56", "N", 13, new CompteComptable(445719, 0), "0", null);
        var lignes = new[] { new LigneEcritures(1, codeLigne, codeLigne == "Z" ? "" : "V", "0", 100m, 0, new CompteComptable(701009, 0), null, 20) };
        return new PieceAEcrire(f, 31, EcrituresFacture.Calculer(f, lignes, P with { JournalVentes = journal }));
    }

    [Fact]
    public void Numero_interne_horodatage_AAMMJJhhmmss_en_remontant_le_temps_et_en_sautant_les_numeros_pris()
    {
        var t = new DateTime(2026, 11, 4, 0, 0, 1);
        Assert.Equal(261104000001L, ComptabilisationDb2.NumeroInterne(t));
        Assert.Equal([261104000001L, 261103235959L, 261103235957L],
            ComptabilisationDb2.NumerosInternes(t, t.AddHours(-1), 3, new HashSet<long> { 261104000000L, 261103235958L }));
        Assert.Equal(2, ComptabilisationDb2.NumerosInternes(t, t.AddSeconds(-1), 5, new HashSet<long>()).Count());   // fenêtre épuisée
    }

    [Fact]
    public void Refus_avant_ecriture_tout_ou_rien()
    {
        Assert.Null(ComptabilisationService.Refus(Societe, [Piece(1), Piece(2)], 0, false));
        Assert.Contains("type 11", ComptabilisationService.Refus(Societe with { Type = 11 }, [Piece(1)], 0, false));
        Assert.Contains("affinez", ComptabilisationService.Refus(Societe, [Piece(1)], 0, true));
        Assert.Contains("Aucune", ComptabilisationService.Refus(Societe, [], 0, false));
        Assert.Contains("toutes déjà en comptabilité", ComptabilisationService.Refus(Societe, [], 2, false));
        Assert.Contains("1 facture a une anomalie", ComptabilisationService.Refus(Societe, [Piece(1), Piece(2, codeLigne: "Z")], 0, false));
        Assert.Contains("Journal « 011 »", ComptabilisationService.Refus(Societe, [Piece(1, journal: "011")], 0, false));
    }

    [Fact]
    public void Pieces_deja_en_comptabilite_ecartees_sauf_dans_le_sas_en_regeneration()
    {
        var date = new DateOnly(2026, 9, 24);
        var etats = new Dictionary<(int, DateOnly), EtatEnComptabilite>
        {
            [(2, date)] = EtatEnComptabilite.DansLeSas, [(3, date)] = EtatEnComptabilite.Integree,
        };
        PieceAEcrire[] pieces = [Piece(1), Piece(2), Piece(3)];
        Assert.Equal([1], ComptabilisationService.Lot(pieces, etats, regeneration: false).Select(p => p.Facture.Numero));
        Assert.Equal([1, 2], ComptabilisationService.Lot(pieces, etats, regeneration: true).Select(p => p.Facture.Numero));

        // Journal : les écartées sont listées mais ne comptent ni dans les comptes ni dans le lot
        var j = JournalComptable.Construire([.. pieces.Select(p => (p.Facture, p.Piece, 31))], 31, "PETREL", false, false, etats);
        Assert.Equal((3, 2, 0), (j.NombreFactures, j.NombreEcartees, j.NombreAnomalies));
        Assert.Equal(120m, j.Comptes.Sum(c => c.Debit));
        Assert.Equal([1], j.Factures.Select(f => f.Numero));
        var r = JournalComptable.Construire([.. pieces.Select(p => (p.Facture, p.Piece, 31))], 31, "PETREL", true, false, etats);
        Assert.Equal((1, 240m), (r.NombreEcartees, r.Comptes.Sum(c => c.Debit)));
    }

    [Fact]
    public void Factures_changees_depuis_la_preparation()
    {
        FacturePreparee Preparee(int n, decimal ttc = 120m) => new(n, new DateOnly(2026, 9, 24), ttc);
        Assert.Null(ComptabilisationService.Changees([Piece(1), Piece(2)], [Preparee(2), Preparee(1)]));
        Assert.NotNull(ComptabilisationService.Changees([Piece(1), Piece(3)], [Preparee(1), Preparee(2)]));
        Assert.NotNull(ComptabilisationService.Changees([Piece(1)], [Preparee(1), Preparee(2)]));
        Assert.NotNull(ComptabilisationService.Changees([Piece(1)], [Preparee(1, ttc: 119m)]));            // montant changé
        Assert.NotNull(ComptabilisationService.Changees([Piece(1)], [Preparee(1) with { Date = new DateOnly(2026, 9, 25) }]));
    }
}

// Écriture réelle dans le sas ANA11F.ANA230 (autorisée par David le 03/11) sur deux factures d'essai de la société 31 (300024
// facture, 300023 avoir, septembre 2026, éditées et pas comptabilisées) : comptabilisation, second passage refusé, regénération
// (pièces du sas remplacées) ; les lignes écrites sont supprimées et FAC080 remis à la fin
[Collection(FacturesEssai31.Nom)]
public class ComptabilisationEcritureBaseTests(ITestOutputHelper sortie)
{
    private const int Soc = 31;

    [FactDb2Ecriture]
    public async Task Pieces_ecrites_dans_le_sas_et_factures_marquees_en_une_transaction()
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var societe = await donnees.SocieteAsync(cnx, Soc, default);
        Assert.NotNull(societe);
        var (factures, _) = await donnees.FacturesAsync(cnx, Soc, societe, new SelectionComptabilisation(new DateOnly(2026, 9, 1),
            new DateOnly(2026, 9, 30), 300023, 300024), 10, default);
        Assert.Equal([300023, 300024], factures.Select(f => f.Entete.Numero).Order());
        var pieces = factures.Select(f => new PieceAEcrire(f.Entete, f.SocieteComptable,
            EcrituresFacture.Calculer(f.Entete, f.Lignes, societe.Parametres))).ToList();
        Assert.All(pieces, p => Assert.True(p.Piece.Comptabilisable, string.Join(" ; ", p.Piece.Anomalies)));

        var origine = new List<object[]>();
        foreach (var f in factures)
            origine.Add(await LigneAsync(cnx, $"SELECT FDCOMP, FDCODA, FDCODM, FDCODJ FROM NP11F.FAC080 WHERE {CleFacture}", Cle(f.Entete)));
        var sasAvant = Convert.ToInt32((await LigneAsync(cnx, "SELECT COUNT(*) FROM ANA11F.ANA230", []))[0]);
        List<PieceEcrite> ecrites = [], regenerees = [];
        try
        {
            Assert.Empty(await donnees.EtatsAsync(pieces, default));
            ecrites = await donnees.EcrireAsync(Soc, pieces, false, DateTime.Now, default);
            Assert.All(ecrites, e => Assert.False(e.Remplacee));
            Assert.Equal(2, ecrites.Select(e => e.NumeroInterne).Distinct().Count());
            foreach (var (p, e) in pieces.Zip(ecrites))
            {
                var lignes = await LignesAsync(cnx, """
                    SELECT RJAL, RPIECE, RFOLIO, RMORI, RGEN, RAUX, RSENS, RMEUR, RLIGNE, RDATO, RDECH, RLIB, RREP
                    FROM ANA11F.ANA230 WHERE RSOC = ? AND RWS = 'EB' AND RINT = ? ORDER BY RLIGNE
                    """, Soc, e.NumeroInterne);
                sortie.WriteLine($"{p.Facture.Numero} → RINT {e.NumeroInterne} : " + string.Join(" | ", lignes.Select(l => string.Join(" ", l.Select(x => $"{x}".Trim())))));
                Assert.Equal(p.Piece.Ecritures.Count, lignes.Count);
                Assert.All(lignes, l => Assert.Equal(("02", p.Piece.Piece, "PRT", "E"), ($"{l[0]}".Trim(), $"{l[1]}".Trim(), $"{l[2]}".Trim(), $"{l[3]}".Trim())));
                Assert.Equal(p.Piece.Ecritures.Select(x => $"{x.Compte} {x.Sens} {x.Montant:0.00}"),
                    lignes.Select(l => $"{new CompteComptable(Convert.ToInt32(l[4]), Convert.ToInt32(l[5]))} {$"{l[6]}".Trim()} {Convert.ToDecimal(l[7]):0.00}"));
                Assert.Equal(Enumerable.Range(1, lignes.Count), lignes.Select(l => Convert.ToInt32(l[8])));
                var d = p.Facture.Date;
                Assert.Equal(d.Day * 1000000 + d.Month * 10000 + d.Year, Convert.ToInt32(lignes[0][9]));
                var marque = await LigneAsync(cnx, $"SELECT FDCOMP, FDCODA FROM NP11F.FAC080 WHERE {CleFacture}", Cle(p.Facture));
                Assert.Equal(("O", DateTime.Today.Year), ($"{marque[0]}".Trim(), Convert.ToInt32(marque[1])));
            }

            // Second passage : refusé (pièces dans le sas), rien de plus dans le sas (transaction annulée)
            Assert.All((await donnees.EtatsAsync(pieces, default)).Values, e => Assert.Equal(EtatEnComptabilite.DansLeSas, e));
            var refus = await Assert.ThrowsAsync<RegleMetierException>(() => donnees.EcrireAsync(Soc, pieces, false, DateTime.Now, default));
            sortie.WriteLine(refus.Message);
            var sasEcrit = sasAvant + ecrites.Sum(e => e.Lignes);
            Assert.Equal(sasEcrit, Convert.ToInt32((await LigneAsync(cnx, "SELECT COUNT(*) FROM ANA11F.ANA230", []))[0]));

            // Regénération : les pièces du sas sont remplacées (autant de lignes, n° internes nouveaux)
            regenerees = await donnees.EcrireAsync(Soc, pieces, true, DateTime.Now.AddSeconds(-5), default);
            Assert.All(regenerees, e => Assert.True(e.Remplacee));
            Assert.Empty(regenerees.Select(e => e.NumeroInterne).Intersect(ecrites.Select(e => e.NumeroInterne)));
            Assert.Equal(sasEcrit, Convert.ToInt32((await LigneAsync(cnx, "SELECT COUNT(*) FROM ANA11F.ANA230", []))[0]));
            foreach (var e in regenerees)
                Assert.Equal(e.Lignes, Convert.ToInt32((await LigneAsync(cnx, "SELECT COUNT(*) FROM ANA11F.ANA230 WHERE RSOC = ? AND RWS = 'EB' AND RINT = ?",
                    [Soc, e.NumeroInterne]))[0]));
            foreach (var p in pieces)   // date de comptabilisation d'origine gardée
                Assert.Equal(DateTime.Today.Day, Convert.ToInt32((await LigneAsync(cnx, $"SELECT FDCODJ FROM NP11F.FAC080 WHERE {CleFacture}", Cle(p.Facture)))[0]));
        }
        finally
        {
            // Lignes écrites par ce test seulement (n° internes de la comptabilisation et de la regénération)
            foreach (var e in ecrites.Concat(regenerees))
                await ExecuterAsync(cnx, "DELETE FROM ANA11F.ANA230 WHERE RSOC = ? AND RWS = 'EB' AND RFOLIO = 'PRT' AND RINT = ?", Soc, e.NumeroInterne);
            foreach (var (f, o) in factures.Zip(origine))
                await ExecuterAsync(cnx, $"UPDATE NP11F.FAC080 SET FDCOMP = ?, FDCODA = ?, FDCODM = ?, FDCODJ = ? WHERE {CleFacture}", [.. o, .. Cle(f.Entete)]);
        }
        Assert.Equal(sasAvant, Convert.ToInt32((await LigneAsync(cnx, "SELECT COUNT(*) FROM ANA11F.ANA230", []))[0]));
    }

    // Lecture seule : factures 2025 de la société 31 déjà intégrées en comptabilité (ANA11F.ANA200) alors que FAC080 les dit non
    // comptabilisées (données de test) : reconnues comme intégrées, donc écartées au lieu d'être écrites une seconde fois
    [FactDb2]
    public async Task Pieces_deja_integrees_reconnues()
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        var lu = await donnees.LireAsync(Soc, new SelectionComptabilisation(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), 500, default);
        Assert.NotNull(lu);
        var pieces = lu.Value.Factures.Select(f => new PieceAEcrire(f.Entete, f.SocieteComptable,
            EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres))).ToList();
        var etats = await donnees.EtatsAsync(pieces, default);
        sortie.WriteLine($"{pieces.Count} factures 2025 non comptabilisées dans FAC080 : {etats.Count(e => e.Value == EtatEnComptabilite.Integree)} intégrées, "
            + $"{etats.Count(e => e.Value == EtatEnComptabilite.DansLeSas)} dans le sas");
        var integrees = etats.Count(e => e.Value == EtatEnComptabilite.Integree);
        Assert.True(integrees >= 17, $"{integrees} intégrées");
        Assert.Equal(pieces.Count - integrees, ComptabilisationService.Lot(pieces, etats, regeneration: false).Count);
        Assert.Equal(pieces.Count - integrees, ComptabilisationService.Lot(pieces, etats, regeneration: true).Count);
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
