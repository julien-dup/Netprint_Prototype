using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P6f : répartition complète (DOSREP) — matière d'emballage et sa réservation, contrôle forme / BOX, répartition préparée
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class RepartitionCompleteTests
{
    private static SaisieRepartition Saisie(params LigneRepartition[] lignes)
    {
        var s = new SaisieRepartition();
        s.Planches[0] = new PlancheRepartition { Poses = 2, Code = "1", Forme = 10987 };
        s.Lignes.AddRange(lignes);
        return s;
    }

    private static LigneRepartition Ligne(int ligne, int matiere, int emballage, bool figee = false)
    {
        var l = new LigneRepartition { Ligne = ligne, Article = $"A{ligne}", Quantite = 1_000, MatiereUc = matiere, EmballagePar = emballage, ReservationFigee = figee };
        l.Poses[0] = 1;
        return l;
    }

    [Fact]
    public void Matiere_et_emballage_controles_si_la_societe_ne_les_ignore_pas()
    {
        var s = Saisie(Ligne(1, 0, 0), Ligne(2, 4711, 1), Ligne(3, 9999, 50), Ligne(4, 0, 0, figee: true));
        var p = new ParametresRepartition(false, false, false, MatiereEditable: true);
        var formes = new Dictionary<int, FormeDecoupe> { [10987] = new(false, 10) };
        var zones = RepartitionDossierService.Controler(s, p, formes, new HashSet<int>(), new HashSet<int> { 4711 })
            .Where(e => e.Planche == -1).Select(e => $"{e.Ligne}:{e.Zone}");
        // 1 : matière et emballage absents ; 2 : emballage ≤ 1 ; 3 : matière inconnue ; 4 : réservation entamée, non contrôlée
        Assert.Equal(["0:Matiere", "0:Emballage", "1:Emballage", "2:Matiere"], zones);
        Assert.Empty(RepartitionDossierService.Controler(s, p with { MatiereEditable = false }, formes, new HashSet<int>(), new HashSet<int>())
            .Where(e => e.Planche == -1));
    }

    // PUBOX = 1 : la forme de chaque planche où l'article a des poses doit être liée au BOX de sa fiche de composition
    [Fact]
    public void Forme_liee_au_box_de_la_fiche_de_composition()
    {
        var s = Saisie(Ligne(1, 999999, 0), Ligne(2, 999999, 0), Ligne(3, 999999, 0));
        s.Planches[0].Poses = 3;
        var formes = new Dictionary<int, FormeDecoupe> { [10987] = new(false, 10) };
        var boxes = new Dictionary<int, string> { [1] = "BOX-A", [2] = "BOX-B" };      // ligne 3 : pas de fiche de composition
        var liens = new HashSet<(string, int)> { ("BOX-A", 10987) };
        var p = new ParametresRepartition(false, true, true, ControleBox: true);
        Assert.Equal([1, 2], RepartitionDossierService.Controler(s, p, formes, new HashSet<int>(), null, boxes, liens)
            .Where(e => e.Ligne >= 0).Select(e => e.Ligne));
    }

    [Fact]
    public void Caisses_et_quantite_reservee()
    {
        Assert.Equal(11, ReservationEmballageDb2.Caisses(1_001, 100, 4711));
        Assert.Equal(0, ReservationEmballageDb2.Caisses(1_001, 100, 999999));
        Assert.Equal(16m, ReservationEmballageDb2.QuantiteReservee(11, sortieParCaisse: false));     // 5 caisses de marge
        Assert.Equal(11m, ReservationEmballageDb2.QuantiteReservee(11, sortieParCaisse: true));
    }

    // Répartition de la société 11 : réservation d'emballage écrite (n° RV, AJ001, AJ002 avec les caisses + 5) ; transaction annulée
    [FactDb2Ecriture]
    public async Task Reservation_d_emballage_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle; int matiere;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT e.RDOSS, e.LADCLE, (SELECT MIN(c.RMATIE) FROM {b}.C000F c WHERE c.RSOC = e.RSOC AND c.RMATIE > 1 AND c.RMATIE < 999999)
            FROM {b}.ABREPE e JOIN {b}.AB001 a ON a.RSOC = e.RSOC AND a.RDOSS = e.RDOSS AND a.CCDCLE = e.LADCLE
            WHERE e.RSOC = 11 AND e.LRRESM = 0 AND a.CCTAGS = ' ' ORDER BY e.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle, matiere) = (rd.Entier(0), rd.Texte(1), rd.Entier(2));
        }
        var lu = await RepartitionDossierDb2.LireDansAsync(cnx, null, b, 11, numero, cle, null, default);
        var lignes = lu!.Saisie.Lignes.Select(l => { var x = l.Copier(); (x.MatiereUc, x.EmballagePar, x.Quantite) = (matiere, 100, 1_001); return x; }).ToList();

        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await ReservationEmballageDb2.ReserverAsync(cnx, tx, b, 11, numero, cle, lignes, new DateTime(2026, 11, 14, 10, 0, 0), default);
            int reservation;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT LRRESM FROM {b}.ABREPE WHERE RSOC = 11 AND RDOSS = ? AND LADCLE = ?", default, numero, cle))
            {
                Assert.True(await rd.ReadAsync());
                reservation = rd.Entier(0);
            }
            Assert.NotEqual(0, reservation);
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT COUNT(*), MIN(RDQRES), MAX(RDQRES) FROM {b}.AJ002 WHERE RSOC = 11 AND RDRES = ? AND RDDOS = ?
                """, default, reservation, numero))
            {
                Assert.True(await rd.ReadAsync());
                Assert.Equal(lignes.Count, rd.Entier(0));
                Assert.Equal(16m, rd.Nombre(1));                                           // 1 001 / 100 → 11 caisses + 5
                Assert.Equal(16m, rd.Nombre(2));
            }
            // 2e passage : les lignes non entamées sont réécrites, pas dupliquées
            await ReservationEmballageDb2.ReserverAsync(cnx, tx, b, 11, numero, cle, lignes, new DateTime(2026, 11, 14, 10, 0, 1), default);
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT COUNT(*) FROM {b}.AJ002 WHERE RSOC = 11 AND RDRES = ?", default, reservation))
            {
                Assert.True(await rd.ReadAsync());
                Assert.Equal(lignes.Count, rd.Entier(0));
            }
        }
        finally
        {
            await tx.RollbackAsync();
        }
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT LRRESM FROM {b}.ABREPE WHERE RSOC = 11 AND RDOSS = ? AND LADCLE = ?", default, numero, cle))
        {
            Assert.True(await rd.ReadAsync());
            Assert.Equal(0, rd.Entier(0));
        }
    }
}
