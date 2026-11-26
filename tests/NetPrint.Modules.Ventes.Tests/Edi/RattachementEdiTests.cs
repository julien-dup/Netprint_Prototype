using NetPrint.Modules.Ventes.Contrats;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Edi;

// Rattachement sans Analyse (lot 6) : lignes proposées, écart, contrôles, écriture des liens et du statut sur NP11F
public class RattachementEdiTests
{
    private static CandidatRattachementEdi C(int ligne, long qte, DateOnly? date, bool soldee = false, long livree = 0, bool rattachee = false) =>
        new(90001, "9", ligne, 0, "398688", "", qte, livree, date, soldee, rattachee);

    private static readonly DateOnly J = new(2026, 4, 2);

    [Fact]
    public void Numero_d_appel_coupe_aux_15_caracteres_de_DNAPPE()
    {
        Assert.Equal("4302458036-10", CodesEdi.NumeroAppel("4302458036", "00010"));
        Assert.Equal("1234567890123-4", CodesEdi.NumeroAppel("1234567890123", "00456"));
        // Coupé, il ne distingue plus les postes : signalé comme ambigu (le rattachement est alors refusé)
        Assert.True(CodesEdi.NumeroAppelAmbigu("1234567890123", "00456"));
        Assert.False(CodesEdi.NumeroAppelAmbigu("4302458036", "00010"));
        Assert.NotNull(RegleRattachementEdi.Refus(TableauBordEdiTests.Ligne(contrat: "") with { Commande = "1234567890123", Poste = "00456" }));
    }

    [Fact]
    public void Lignes_rattachables_comme_le_double_clic_du_WinDev()
    {
        var l = TableauBordEdiTests.Ligne(contrat: "");
        Assert.Null(RegleRattachementEdi.Refus(l));
        Assert.Null(RegleRattachementEdi.Refus(l with { Statut = "CO" }));
        Assert.NotNull(RegleRattachementEdi.Refus(l with { Statut = "AN" }));
        Assert.NotNull(RegleRattachementEdi.Refus(l with { Statut = "SU" }));
        Assert.NotNull(RegleRattachementEdi.Refus(l with { TypeMessage = "3" }));
        Assert.Contains("livrée", RegleRattachementEdi.Refus(TableauBordEdiTests.Ligne(statut: "CO", contrat: "", liees: 1, qteLiee: 500, qteLivree: 500)));
    }

    [Fact]
    public void Ecart_sur_le_total_de_toutes_les_dates_et_la_premiere_date()
    {
        var l = TableauBordEdiTests.Ligne();   // 500 pour le 02/04/2026
        Assert.False(RegleRattachementEdi.Ecart(l, [C(1, 200, J), C(2, 300, J.AddDays(7))]));   // toutes les dates (B6)
        Assert.True(RegleRattachementEdi.Ecart(l, [C(1, 200, J)]));
        Assert.True(RegleRattachementEdi.Ecart(l, [C(1, 500, J.AddDays(1))]));
        // Ligne soldée : la quantité livrée
        Assert.False(RegleRattachementEdi.Ecart(l, [C(1, 600, J, soldee: true, livree: 500)]));
        Assert.False(RegleRattachementEdi.Ecart(l, []));
    }

    [Fact]
    public void Controles_avant_enregistrement()
    {
        var l = TableauBordEdiTests.Ligne();
        Assert.Contains(RegleRattachementEdi.Controler(l, [], new()), e => e.Zone == "lignes");
        Assert.Contains(RegleRattachementEdi.Controler(l, [C(1, 500, J)], new() { AvecEcart = true }), e => e.Zone == "reponse");
        // Écart réel (300 au lieu de 500) : la réponse est exigée même si « Avec écart » n'est pas coché
        Assert.Contains(RegleRattachementEdi.Controler(l, [C(1, 300, J)], new()), e => e.Zone == "reponse");
        Assert.Empty(RegleRattachementEdi.Controler(l, [C(1, 500, J)], new() { AvecEcart = true, Reponse = "Livré en une fois" }));
    }

    [Fact]
    public void Stock_negatif_comme_CumulNeg_du_WinDev()
    {
        static MouvementStockEdi M(int jour, decimal q) => new(jour == 0 ? null : J.AddDays(jour), q);
        // 100 en stock, 150 à livrer le J+2, 80 fabriqués le J+1 : jamais négatif
        Assert.Null(RegleRattachementEdi.PremierDeficit(100, [M(2, -150), M(1, 80)]));
        // Fabrication le même jour que la livraison : l'entrée passe avant la sortie
        Assert.Null(RegleRattachementEdi.PremierDeficit(100, [M(2, -150), M(2, 80)]));
        // Fabrication après la livraison : négatif au J+2
        Assert.Equal(((DateOnly?)J.AddDays(2), -50m), RegleRattachementEdi.PremierDeficit(100, [M(2, -150), M(3, 80)]));
        // Sans date : en premier
        Assert.Equal(((DateOnly?)null, -20m), RegleRattachementEdi.PremierDeficit(10, [M(0, -30), M(1, 500)]));
        // Le stock seul n'est pas contrôlé (comme le WinDev) ; il l'est dès qu'un mouvement le laisse négatif
        Assert.Null(RegleRattachementEdi.PremierDeficit(-5, []));
        Assert.Null(RegleRattachementEdi.PremierDeficit(-5, [M(1, 10)]));
        // Quantités décimales (PRQENT, CDQCD2 en NUMERIC(…, 3)) : 99,6 en stock ne couvre pas 99,7
        Assert.Equal(((DateOnly?)J.AddDays(1), -0.1m), RegleRattachementEdi.PremierDeficit(99.6m, [M(1, -99.7m)]));
        var l = TableauBordEdiTests.Ligne(contrat: "");
        Assert.Null(RegleRattachementEdi.MessageStockNegatif(l, null));
        Assert.Contains($"au {J.AddDays(2):dd/MM/yyyy}", RegleRattachementEdi.MessageStockNegatif(l, (J.AddDays(2), -50)));
    }

    [FactDb2]
    public async Task Projection_du_stock_lue_sur_NP11F()
    {
        var appels = new TraitementAppelsEdiDb2(BaseDeTest.Configuration);
        var (depots, surplus) = await appels.DepotsAsync(BaseDeTest.Societe, default);
        var (_, mouvements) = await new RattachementEdiDb2(BaseDeTest.Configuration)
            .ProjectionStockAsync(BaseDeTest.Societe, "113188", "", [.. depots.Except(surplus)], default);
        Assert.All(mouvements, m => Assert.NotEqual(0, m.Quantite));
    }

    // ---------- NP11F (écriture) ----------

    private const long IdEssai = 999_999_905;

    [FactDb2Ecriture]
    public async Task Rattachement_d_une_ligne_saisie_avec_le_numero_d_appel()
    {
        // Ligne 2/Z/1 de la société 8 : n° d'appel 4300058392-20, article 113188, client 411100/20, 8 000 le 12/01/2005,
        // rattachée à aucune ligne EDI
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        const int s = BaseDeTest.Societe;
        var donnees = new RattachementEdiDb2(BaseDeTest.Configuration);
        try
        {
            await Nettoyer(cnx);
            await Executer(cnx, $"INSERT INTO NP11F.EDI100 (RSOC, ID, EDCOMMANDE, EDPOSTE, EDCONTRAT, EDTYPM, EDSTAT, EDART, EDIND, EDQTEC, EDDTLIV) VALUES ({s}, {IdEssai}, '4300058392', '00020', '', '1', 'AT', '113188', '', 8000, 20050112)");
            var l = TableauBordEdiTests.Ligne(IdEssai, "AT", contrat: "") with
            {
                Commande = "4300058392", Poste = "00020", CompteGeneral = 411100, CompteClient = 20, Article = "113188", Indice = "",
                Quantite = 8000, DateLivraison = new DateOnly(2005, 1, 12),
            };

            var candidats = await donnees.CandidatsAsync(s, l, default);
            var c = Assert.Single(candidats, x => x.Identifiant == "2/Z/1");
            Assert.False(c.Rattachee);
            Assert.True(c.Prix > 0 && c.Unite != "");   // prix net et unité de la ligne (« Prix incorrect »)
            Assert.False(RegleRattachementEdi.Ecart(l, [c]));

            Assert.True(await donnees.EnregistrerAsync(s, l, [], [c], "VA", c.QuantiteReponse, c.Date, "OK", false, null, true, default));
            Assert.Equal("VA", await Texte(cnx, $"SELECT EDSTAT FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            Assert.Equal("O", await Texte(cnx, $"SELECT EDERRPX FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            Assert.Equal("8000", await Texte(cnx, $"SELECT EDQTER FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {IdEssai}"));
            Assert.Equal("1", await Texte(cnx, $"SELECT COUNT(*) FROM NP11F.EDI105 WHERE RSOC = {s} AND ID = {IdEssai}"));
            // Simple rattachement (sans ligne « à la demande ») : pas un appel créé par l'EDI, il reste modifiable hors EDI
            Assert.False(await new LignesCommandeDb2(BaseDeTest.Configuration).AppelEdiAsync(s, new(2, "Z"), 1, default));
            // Statut changé entre-temps : refusé
            Assert.False(await donnees.EnregistrerAsync(s, l, [], [c], "VA", 1, null, "", false, null, false, default));

            // Relue : la ligne est rattachée ; la décocher retire le lien
            var va = l with { Statut = "VA" };
            var relue = Assert.Single(await donnees.CandidatsAsync(s, va, default), x => x.Identifiant == "2/Z/1");
            Assert.True(relue.Rattachee);
            Assert.True(await donnees.EnregistrerAsync(s, va, [relue], [], "VA", 0, null, "", false, null, false, default));
            Assert.Equal("0", await Texte(cnx, $"SELECT COUNT(*) FROM NP11F.EDI105 WHERE RSOC = {s} AND ID = {IdEssai}"));
        }
        finally
        {
            await Nettoyer(cnx);
        }
    }

    private static async Task Nettoyer(OdbcConnection cnx)
    {
        await Executer(cnx, $"DELETE FROM NP11F.EDI105 WHERE RSOC = {BaseDeTest.Societe} AND ID = {IdEssai}");
        await Executer(cnx, $"DELETE FROM NP11F.EDI100 WHERE RSOC = {BaseDeTest.Societe} AND ID = {IdEssai}");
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
