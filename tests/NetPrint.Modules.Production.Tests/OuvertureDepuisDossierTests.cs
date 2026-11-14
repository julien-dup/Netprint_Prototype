using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2c : ouverture d'un OF demandé depuis le dossier précédent, recalcul des éléments (SPRECE)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class OuvertureDepuisDossierTests
{
    private static RecalculElements.Element Element(decimal qteElement = 0, decimal poses = 4, decimal gache = 0, string unite = "UN", string fb = "F",
        decimal hauteur = 450) => new(qteElement, 1, poses, gache, 100, 2, hauteur, unite, fb, 320, 450, 90, 7);

    private static RecalculElements.Dossier Dossier(decimal exemplaires = 0, string pliage = " ", string code = " ", bool millePlus = false) =>
        new(10000, exemplaires, pliage, code, 5, millePlus);

    [Fact]
    public void Feuilles_recalculees_pour_la_quantite_du_dossier()
    {
        // 10 000 / 4 poses = 2 500 tours + 5 % = 2 625 ; + 100 de gâche fixe = 2 725 feuilles, 2 au format de tirage = 1 362,5
        var r = RecalculElements.Recalculer(Element(), Dossier(), 0);
        Assert.Equal((2625m, 250m, 1226m, 1226m, 1362.5m, 1362.5m), (r.Tours, r.ToursMille, r.Metres, r.QuantiteMetres, r.QuantiteFeuilles, r.Quantite));
    }

    [Fact]
    public void Quantite_de_l_element_et_exemplaires_par_tour_en_pliage_E()
    {
        // 3 000 de l'élément / 2 exemplaires = 1 500 / 4 poses = 375 + 5 % (18) = 393
        Assert.Equal(393m, RecalculElements.Recalculer(Element(qteElement: 3000), Dossier(exemplaires: 2, pliage: "E"), 0).Tours);
        // Hors pliage E, un exemplaire par tour
        Assert.Equal(787m, RecalculElements.Recalculer(Element(qteElement: 3000), Dossier(exemplaires: 2), 0).Tours);
    }

    // Arrondi au-dessus comme le devis (David, 14/11) : OF 96331/U, 20 000 ex. sur 48 poses, gâche 15 % → 417 + 62 = 479 tours
    // (DOS500 tronquait : 416 + 62 = 478, soit 19 968 ex. avant gâche)
    [Fact]
    public void Tours_arrondis_au_dessus_comme_le_devis()
    {
        var r = RecalculElements.Recalculer(Element(poses: 48), new RecalculElements.Dossier(20000, 0, " ", " ", 15, false), 0);
        Assert.Equal(479m, r.Tours);
        Assert.Equal(260m, r.Metres);   // 0,45 m × (479 + 100 de gâche fixe) = 260,55
    }

    [Theory]
    [InlineData(0, 10000, 10500)]   // sans poses : quantité × idem, pas d'arrondi
    [InlineData(4, 10000, 2625)]    // division exacte : pas de tour en plus
    [InlineData(3, 10000, 3500)]    // 3 333,33 → 3 334, + 5 % de gâche (166) = 3 500 (tronqué : 3 333 + 166 = 3 499)
    public void Arrondi_seulement_si_la_division_n_est_pas_entiere(int poses, long quantite, int attendu)
    {
        var tours = RecalculElements.Recalculer(Element(poses: poses), new RecalculElements.Dossier(quantite, 0, " ", " ", 5, false), 0).Tours;
        Assert.Equal(attendu, (int)tours);
    }

    [Fact]
    public void Tours_au_mille_au_moins_un()
    {
        // 1 000 / 2 exemplaires par tour = 500, sur 600 poses = 0,83 → 1 (le devis force au moins 1)
        var r = RecalculElements.Recalculer(Element(poses: 600), new RecalculElements.Dossier(10000, 2, "E", " ", 5, false), 0);
        Assert.Equal(1m, r.ToursMille);
    }

    [Fact]
    public void Gache_de_l_element_et_mille_plus()
    {
        var r = RecalculElements.Recalculer(Element(gache: 10), Dossier(millePlus: true), 0);
        Assert.Equal(2750m, r.Tours);
        Assert.Equal(275m, r.ToursMille);   // 1,1 × 1 000 / 4
    }

    [Fact]
    public void Bobine_en_metres_et_unite_vide()
    {
        var bobine = RecalculElements.Recalculer(Element(unite: "ML", fb: "B"), Dossier(), 0);
        Assert.Equal(bobine.Metres, bobine.Quantite);
        Assert.Equal(0m, RecalculElements.Recalculer(Element(unite: " "), Dossier(), 0).Quantite);
        // Conversion impossible (rames depuis des mètres) : quantité inchangée
        Assert.Equal(7m, RecalculElements.Recalculer(Element(unite: "RA", fb: "B"), Dossier(), 0).Quantite);
    }

    [Fact]
    public void Hauteur_en_pouces_convertie_en_mm() => Assert.Equal(296m, RecalculElements.HauteurPoucesEnMm(114));

    [Theory]
    [InlineData(26, 2026)]
    [InlineData(2026, 2026)]
    [InlineData(0, 0)]
    public void Annee_completee(int annee, int attendu) => Assert.Equal(attendu, RecopieDossierDb2.Annee(annee));

    // Ouverture réelle de la demande d'essai 58498/Z (société 8, client 411100/20) depuis son dossier précédent 57132/1, dans une
    // transaction annulée
    [FactDb2Ecriture]
    public async Task Ouverture_depuis_le_dossier_precedent_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string nouveau = "RSOC = 8 AND RDOSS = 58498";
        const string precedent = "RSOC = 8 AND RDOSS = 57132";
        Assert.Null(await RecopieDevisDb2.DetailExistantAsync(cnx, null, b, 8, 58498, "Z", default));
        var elements = await Compter(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {precedent} AND F3DCLE = '1'");
        var matieres = await Compter(null, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {precedent} AND F2DCLE = '1'");

        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var source = new DossierPrecedentSource(57132, "1");
            await OuvertureOfDb2.OuvrirDansAsync(cnx, tx, b, 8, "ESSAI", "ESS", 58498, "Z", source, new DateOnly(2027, 1, 15), DateTime.Now, default);

            Assert.Equal(1, await Compter(tx, $"""
                SELECT COUNT(*) FROM {b}.AB001 a JOIN {b}.AB001 p ON p.RSOC = a.RSOC AND p.RDOSS = 57132 AND p.CCDCLE = '1'
                WHERE a.RSOC = 8 AND a.RDOSS = 58498 AND a.CCDCLE = 'Z' AND a.CCTYPC = '2' AND a.CCDEV = 0 AND a.CCDOSP = 57132 AND a.CCCLEP = '1'
                  AND a.CCLRFF = p.CCLRFF AND a.CCHAFF = p.CCHAFF AND a.CCMACP = p.CCMACP AND a.CCNBLV = p.CCNBLV AND a.CCPXVE = 0
                """));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB001T WHERE {nouveau} AND CCDCLE = 'Z'"));
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {nouveau} AND F3DCLE = 'Z' AND F3WRES = 'N' AND F3RES = 0"));
            Assert.Equal(matieres, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {nouveau} AND F2DCLE = 'Z' AND F2WRES = 'O'"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB007 WHERE {nouveau} AND F7DCLE = 'Z'"));
            // Un OF n'est pas livré : pas de plan de livraison (David, 14/11)
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.EXP020 WHERE {nouveau} AND F4DCLE = 'Z'"));
            // Éléments recalculés pour 20 500 exemplaires
            Assert.Equal(elements, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {nouveau} AND F3DCLE = 'Z' AND F3NTR > 0"));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Null(await RecopieDevisDb2.DetailExistantAsync(cnx, null, b, 8, 58498, "Z", default));
        Assert.Equal(1, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB001T WHERE {nouveau} AND CCDCLE = 'Z'"));
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.EXP020 WHERE {nouveau} AND F4DCLE = 'Z'"));
    }
}
