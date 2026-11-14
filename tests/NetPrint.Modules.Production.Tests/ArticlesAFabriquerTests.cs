using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Stock;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P6b : articles à fabriquer d'un OF (DOS591, AB0020)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class ArticlesAFabriquerTests
{
    private static readonly ReferencesArticle Negoce = new(true, false, "1", true, true, "3");

    private static List<string> Zones(IReadOnlyList<LigneArticle> lignes, IReadOnlyList<ReferencesArticle> refs, IReadOnlySet<string>? etude = null,
        Dictionary<int, LigneArticle>? anciennes = null) =>
        [.. ArticlesAFabriquerService.Controler([.. lignes.Select(ArticlesAFabriquerService.Normaliser)], anciennes ?? [], refs, etude)
            .Select(e => $"{e.Index}:{e.Zone}")];

    [Fact]
    public void Controles_de_SPCTL()
    {
        var d = new DateOnly(2026, 12, 1);
        Assert.Equal(["0:QuantiteLancee", "1:QuantiteAffectee", "2:Commande", "3:Article", "3:DateFin"], Zones(
        [
            new() { Article = "A1", DateFin = d },                                                     // lancée manquante
            new() { Article = "A1", QuantiteLancee = 100, QuantiteAffectee = 200, Commande = 1, DateFin = d },
            new() { Article = "A2", QuantiteLancee = 100, QuantiteAffectee = 50, DateFin = d },          // affectée sans commande
            new() { QuantiteLancee = 100 },                                                             // article et date manquants
        ], [Negoce, Negoce, Negoce, Negoce]));
    }

    [Fact]
    public void Type_de_commande_et_d_article()
    {
        var d = new DateOnly(2026, 12, 1);
        var produitFiniSurNegoce = new ReferencesArticle(true, false, "2", true, true, "3");
        Assert.Equal(["0:Article"], Zones([new() { Article = "PF1", QuantiteLancee = 10, Commande = 5, DateFin = d }], [produitFiniSurNegoce]));
        var dossierDeFab = new ReferencesArticle(true, false, "1", true, true, "2");
        Assert.Equal(["0:Commande"], Zones([new() { Article = "N1", QuantiteLancee = 10, Commande = 5, DateFin = d }], [dossierDeFab]));
    }

    [Fact]
    public void Doublon_et_etude()
    {
        var d = new DateOnly(2026, 12, 1);
        var lignes = new List<LigneArticle>
        {
            new() { Article = "A1", QuantiteLancee = 10, Commande = 5, DateFin = d },
            new() { Article = "A1", QuantiteLancee = 20, Commande = 5, DateFin = d },
        };
        Assert.Equal(["1:Article", "0:Article", "1:Article", "-1:"], Zones(lignes, [Negoce, Negoce], new HashSet<string> { "B9|" }));
    }

    [Theory]
    [InlineData(false, "O", 20261201, PastilleBag.Aucune)]
    [InlineData(true, " ", 20261201, PastilleBag.EnAttente)]
    [InlineData(true, "M", 20261201, PastilleBag.EnAttente)]
    [InlineData(true, "O", 0, PastilleBag.EnAttente)]
    [InlineData(true, "O", 20261201, PastilleBag.Retourne)]
    public void Pastille_BAG_de_SPBAG(bool cycle, string action, int dateRetour, PastilleBag attendue) =>
        Assert.Equal(attendue, ArticlesAFabriquerService.Pastille(cycle, action, dateRetour));

    [Fact]
    public void Ligne_protegee_ou_soldee_non_recontrolee()
    {
        var protegee = new LigneArticle { Ligne = 3, Article = "A1", Type = "S" };
        Assert.Empty(Zones([new() { Ligne = 3, Article = "A1" }], [Negoce], anciennes: new() { [3] = protegee }));
    }

    // OF récent de la société 22 : une ligne ajoutée (même article qu'une ligne existante, sans commande) ; l'attendu de l'article
    // augmente de la quantité lancée ; transaction annulée
    [FactDb2Ecriture]
    public async Task Ajout_d_une_ligne_et_attendu_recalcule_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a JOIN {b}.AB0020 l ON l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE
            JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ASTK = 'O' AND s.ATYPEA = '2'
            WHERE a.RSOC = 22 AND a.CCTYPC = '2' AND a.CCTAGS = ' ' AND a.CCOP11 <> 'O' AND l.LASOLD <> 'O' AND l.LATYPE <> 'S'
              AND NOT EXISTS (SELECT 1 FROM {b}.ETU010E e WHERE e.RSOC = a.RSOC AND e.ETDOSS = a.RDOSS AND e.ETDCLE = a.CCDCLE)
            ORDER BY a.CCDATA DESC, a.CCDATM DESC FETCH FIRST 1 ROW ONLY
            """, []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var donnees = new ArticlesAFabriquerDb2(BaseDeTest.Configuration);
        var lu = await donnees.LireAsync(22, numero, cle, null, default);
        Assert.NotNull(lu);
        LigneArticle? modele = null;
        PositionStock? position = null;
        foreach (var l in lu.Lignes.Where(l => !l.Soldee && !l.Protegee))
            if (await AttenduStock.PositionAsync(cnx, null, b, 22, l.Article, l.Indice == "" ? " " : l.Indice, default) is { } p)
            {
                (modele, position) = (l, p);
                break;
            }
        Assert.NotNull(modele);
        Assert.NotNull(position);
        var empreinte = ArticlesAFabriquerService.Empreinte(lu.Lignes);
        var saisies = lu.Lignes.Select(l => l.Copier()).ToList();
        saisies.Add(new LigneArticle { Article = modele.Article, Indice = modele.Indice, QuantiteLancee = 777, DateFin = lu.DateLivraison ?? new DateOnly(2026, 12, 31) });
        saisies = [.. saisies.Select(ArticlesAFabriquerService.Normaliser)];

        async Task<decimal> Valeur(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToDecimal(await cmd.ExecuteScalarAsync() ?? 0m);
        }
        const string attendu = "SELECT COALESCE(SUM(PRQCDE), 0) FROM {0}.AK00F WHERE RSOC = 22 AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ?";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var avant = (await AttenduStock.CalculerAsync(cnx, tx, b, 22, position, default)).Quantite;
            await ArticlesAFabriquerDb2.EnregistrerDansAsync(cnx, tx, b, 22, numero, cle, saisies, empreinte, ArticlesAFabriquerService.Empreinte, default);
            Assert.Equal(1, await Valeur(tx, $"SELECT COUNT(*) FROM {b}.AB0020 WHERE RSOC = 22 AND RDOSS = ? AND LADCLE = ? AND LAQTEC = 777", numero, cle));
            Assert.Equal(avant + 777, await Valeur(tx, string.Format(attendu, b), position.TypeStock, position.Depot, position.Reference, position.Indice));
            await Assert.ThrowsAsync<RegleMetierException>(() =>
                ArticlesAFabriquerDb2.EnregistrerDansAsync(cnx, tx, b, 22, numero, cle, saisies, empreinte, ArticlesAFabriquerService.Empreinte, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Valeur(null, $"SELECT COUNT(*) FROM {b}.AB0020 WHERE RSOC = 22 AND RDOSS = ? AND LADCLE = ? AND LAQTEC = 777", numero, cle));
    }
}
