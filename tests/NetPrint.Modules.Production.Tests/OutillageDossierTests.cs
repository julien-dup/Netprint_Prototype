using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P7a : outillage d'un dossier (DOSAFC ; AFC020, ABCONTB)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class OutillageDossierTests
{
    private static readonly Dictionary<string, string> Destinations = new()
    {
        ["E00038"] = "D", ["E00049"] = "G", ["E00050"] = "E", ["E00051"] = "A", ["E00099"] = "R",
    };

    private static SaisieOutillage Saisie(params LigneOutillage[] lignes) => new() { Lignes = [.. lignes] };

    private static LigneOutillage Ligne(int fiche = 12, bool ficheExiste = true) =>
        new() { Ligne = 1, Article = "395411", Fiche = fiche, FicheExiste = ficheExiste };

    private static List<string> Zones(SaisieOutillage s, bool parFiche = false, string contact = "") =>
        [.. OutillageDossierService.Controler(OutillageDossierService.Normaliser(s), parFiche, contact, Destinations)
            .Select(e => $"{e.Ligne}:{e.Zone}:{e.Position}")];

    // Toutes les positions sont contrôlées : existence et destination (le RPG refusait E / A en gaufrage 4 et ne contrôlait pas
    // l'existence des outils cachés 3 à 5)
    [Fact]
    public void Outils_existants_et_bien_destines()
    {
        var l = Ligne();
        l.Fers[0] = "e00038";                 // minuscules : normalisé
        l.Fers[4] = "E00049";                 // gaufrage en position de fer
        l.Gaufrages[3] = "E00050";            // E accepté en position 4
        l.Gaufrages[4] = "INCONNU";
        l.Gaufrages[1] = "E00038";            // fer en position de gaufrage
        Assert.Equal(["0:Gaufrages:1", "0:Fers:4", "0:Gaufrages:4"], Zones(Saisie(l)));
    }

    [Fact]
    public void Fiche_de_composition_exigee_quand_l_outillage_y_est_porte()
    {
        Assert.Empty(Zones(Saisie(Ligne(0)), parFiche: false));
        Assert.Equal(["0:Fiche:0"], Zones(Saisie(Ligne(0)), parFiche: true));
        Assert.Equal(["0:Fiche:0"], Zones(Saisie(Ligne(12, ficheExiste: false)), parFiche: true));
    }

    [Fact]
    public void Cotes_a_deux_decimales()
    {
        var l = Ligne();
        (l.Format1, l.Format2) = (12.5m, 10_000m);
        Assert.Equal(["0:Format:0"], Zones(Saisie(l)));
        l.Format2 = 9_999.99m;
        Assert.Empty(Zones(Saisie(l)));
    }

    // Les valeurs proposées (ligne sans historique) ne comptent pas dans l'empreinte de concurrence
    [Fact]
    public void Empreinte_stockee_sans_les_valeurs_proposees()
    {
        var proposee = Ligne();
        var s = Saisie(proposee);
        var avant = OutillageDossierService.EmpreinteStockee(s);
        proposee.Box = "AUTRE";
        Assert.Equal(avant, OutillageDossierService.EmpreinteStockee(s));
        proposee.Historique = true;
        Assert.NotEqual(avant, OutillageDossierService.EmpreinteStockee(s));
    }

    [Fact]
    public void Emails_du_bag()
    {
        var s = Saisie(Ligne());
        s.Emails = ["bag@client.fr", "contact@client.fr", "BAG@client.fr", "pas une adresse"];
        Assert.Equal(["-1:Email:1", "-1:Email:2", "-1:Email:3"], Zones(s, contact: "contact@client.fr"));
    }

    // Pré-remplissage depuis l'article (PUBOX = 2) : outils classés par destination, 5 de chaque au plus, inconnus ignorés
    [Fact]
    public void Outils_de_l_article_classes_par_destination()
    {
        var (fers, gaufrages) = OutillageDossierService.OutilsArticle(["E00049", "INCONNU", "E00038", "E00099"], Destinations);
        Assert.Equal(["E00038", "", "", "", ""], fers);
        Assert.Equal(["E00049", "E00099", "", "", ""], gaufrages);
    }

    // Dossier de la société 8 avec un historique d'outillage : relu, fer 1 et e-mails modifiés, enregistré, relu ; refus sur
    // empreinte périmée ; transaction annulée
    [FactDb2Ecriture]
    public async Task Relecture_et_enregistrement_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT f.FCDOSS, f.FCDCLE FROM {b}.AFC020 f
            JOIN {b}.AB0020 a ON a.RSOC = f.RSOC AND a.RDOSS = f.FCDOSS AND a.LADCLE = f.FCDCLE AND a.LALIG = f.LALIG
            JOIN {b}.AB001 d ON d.RSOC = f.RSOC AND d.RDOSS = f.FCDOSS AND d.CCDCLE = f.FCDCLE AND d.CCTYPC IN ('1', '2')
            JOIN {b}.SPF010 s ON s.RSOC = a.RSOC AND s.AARTIC = a.LAART AND s.AINDIC = a.LAIND AND s.ASTK = 'O'
            WHERE f.RSOC = 8 AND f.FCFAD1 <> ' ' ORDER BY f.FCDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (rd.Entier(0), rd.Texte(1));
        }
        var lu = await OutillageDossierDb2.LireDansAsync(cnx, null, b, 8, numero, cle, null, default);
        Assert.NotNull(lu);
        var l0 = Assert.Single(lu.Saisie.Lignes, l => l.Historique && l.Fers[0] != "");
        Assert.True(lu.Outils.ContainsKey(l0.Fers[0]));
        var empreinte = OutillageDossierService.EmpreinteStockee(lu.Saisie);
        var s = lu.Saisie.Copier();
        var l = s.Lignes.Single(x => x.Ligne == l0.Ligne);
        l.Fers[0] = l.Fers[0] == "E00038" ? "E00042" : "E00038";
        l.DateBat = new DateOnly(2026, 11, 14);
        s.Emails[0] = "essai.bag@exemple.fr";

        async Task<string> Texte(OdbcTransaction? tx, string sql)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, default, numero, cle);
            return await rd.ReadAsync() ? rd.Texte(0) : "";
        }
        var emailAvant = await Texte(null, $"SELECT CBMAIL1 FROM {b}.ABCONTB WHERE RSOC = 8 AND RDOSS = ? AND CCDCLE = ?");
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await OutillageDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, numero, cle, s, empreinte, OutillageDossierService.EmpreinteStockee,
                new DateOnly(2026, 11, 14), null, default);
            var relu = await OutillageDossierDb2.LireDansAsync(cnx, tx, b, 8, numero, cle, null, default);
            var lr = relu!.Saisie.Lignes.Single(x => x.Ligne == l0.Ligne);
            Assert.Equal(l.Fers[0], lr.Fers[0]);
            Assert.Equal(new DateOnly(2026, 11, 14), lr.DateBat);
            Assert.Equal("essai.bag@exemple.fr", relu.Saisie.Emails[0]);
            Assert.Equal("1", await Texte(tx, $"SELECT CHAR(COUNT(*)) FROM {b}.AFC020 WHERE RSOC = 8 AND FCDOSS = ? AND FCDCLE = ? AND LALIG = {l0.Ligne}"));
            await Assert.ThrowsAsync<RegleMetierException>(() => OutillageDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, numero, cle, s, empreinte,
                OutillageDossierService.EmpreinteStockee, new DateOnly(2026, 11, 14), null, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(emailAvant, await Texte(null, $"SELECT CBMAIL1 FROM {b}.ABCONTB WHERE RSOC = 8 AND RDOSS = ? AND CCDCLE = ?"));
    }

    // Article sans historique d'une société en PUBOX = 2 : outils de l'article (SPF025) proposés
    [FactDb2]
    public async Task Pre_remplissage_depuis_l_article()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int societe, numero; string cle;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.RSOC, a.RDOSS, a.LADCLE FROM {b}.AB0020 a
            JOIN {b}.AB001 d ON d.RSOC = a.RSOC AND d.RDOSS = a.RDOSS AND d.CCDCLE = a.LADCLE AND d.CCTYPC IN ('1', '2')
            JOIN {b}.SPF010 s ON s.RSOC = a.RSOC AND s.AARTIC = a.LAART AND s.AINDIC = a.LAIND AND s.ASTK = 'O'
            JOIN {b}.DOS006 p ON p.RSOC = a.RSOC AND p.PUBOX = '2'
            WHERE EXISTS (SELECT 1 FROM {b}.SPF025 o JOIN {b}.FOU010 t ON t.RSOC = o.RSOC AND t.DGOUT = o.AOOUT
                          WHERE o.RSOC = a.RSOC AND o.AARTIC = a.LAART AND o.AINDIC = a.LAIND)
              AND NOT EXISTS (SELECT 1 FROM {b}.AFC020 f WHERE f.RSOC = a.RSOC AND f.FCDOSS = a.RDOSS AND f.FCDCLE = a.LADCLE)
            ORDER BY a.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (societe, numero, cle) = (rd.Entier(0), rd.Entier(1), rd.Texte(2));
        }
        var lu = await OutillageDossierDb2.LireDansAsync(cnx, null, b, societe, numero, cle, null, default);
        Assert.NotNull(lu);
        Assert.False(lu.ParFicheComposition);
        Assert.Contains(lu.Saisie.Lignes, l => !l.Historique && l.Fers.Concat(l.Gaufrages).Any(o => o != ""));
    }
}
