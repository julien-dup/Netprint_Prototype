using NetPrint.Modules.Production.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Production.Tests;

// Rechargement d'un dossier depuis son devis (DOS510 F17, lot R1) : règles sans base
public class RechargementDevisTests
{
    private static readonly DevisRecharge Devis = new(15_000, 42.5m, 30m, 2.8m, 2m, "MI", 8, 210, 297, 0, "M", 500);

    [Fact]
    public void Tout_ne_se_combine_pas()
    {
        var ex = Assert.Throws<RegleMetierException>(() => RechargementDevisService.Controler(new ChoixRechargement { Tout = true, Gache = true }));
        Assert.Contains("Tout", ex.Message);
    }

    [Fact]
    public void Aucun_choix_refuse() =>
        Assert.Throws<RegleMetierException>(() => RechargementDevisService.Controler(new ChoixRechargement { Tout = false }));

    [Fact]
    public void Tout_recharge_les_chapitres_du_lot()
    {
        var e = new ChoixRechargement().Effectif();
        Assert.True(e is { Tout: false, QuantitePrix: true, Gache: true, TexteTechnique: true, Elements: true, Coloris: true, Matieres: true, SousTraitances: true });
    }

    // DOS51006 : les coloris se rechargent avec les éléments
    [Fact]
    public void Coloris_sans_elements_refuses()
    {
        var ex = Assert.Throws<RegleMetierException>(() => RechargementDevisService.Controler(new ChoixRechargement { Tout = false, Coloris = true }));
        Assert.Contains("avec les éléments", ex.Message);
    }

    [Fact]
    public void Of_sans_prix_ni_unite()
    {
        Assert.Equal(new EtatQuantitePrix(15_000, 0, 0, 0, 0, ""), RechargementDevisService.DepuisDevis(Devis, of: true));
        Assert.Equal(new EtatQuantitePrix(15_000, 42.5m, 30m, 2.8m, 2m, "MI"), RechargementDevisService.DepuisDevis(Devis, of: false));
    }

    [Fact]
    public void Journal_si_quantite_prix_ou_unite_changent()
    {
        var avant = new EtatQuantitePrix(15_000, 42.5m, 30m, 2.8m, 2m, "MI");
        Assert.False(RechargementDevisService.JournalNecessaire(avant, avant));
        Assert.True(RechargementDevisService.JournalNecessaire(avant, avant with { Quantite = 16_000 }));
        Assert.True(RechargementDevisService.JournalNecessaire(avant, avant with { Unite = "UN" }));
    }
}

// Rechargement sur NP11F, dans une transaction annulée : dossier récent de la société 11 avec devis et éléments
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class RechargementDevisDb2Tests
{
    [FactDb2Ecriture]
    public async Task Tout_recharge_transaction_annulee()
    {
        var b = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<object?> Valeur(System.Data.Odbc.OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = NetPrint.Modules.Production.Donnees.Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteScalarAsync();
        }
        var trouve = await Valeur(null, $"""
            SELECT DIGITS(a.RDOSS) || a.CCDCLE FROM {b}.AB001 a
            JOIN {b}.D5000F d ON d.RSOC = a.RSOC AND d.RCOUT = 'C' AND d.RDEV = a.CCDEV AND d.RVERS = a.CCVERS AND d.RHYPO = a.CCHYP
            WHERE a.RSOC = 11 AND a.CCTAGS = ' ' AND a.CCTYPC IN ('1', '2') AND a.CCDEV > 0 AND a.CCARC IN (' ', 'C')
              AND EXISTS (SELECT 1 FROM {b}.AB003 e WHERE e.RSOC = a.RSOC AND e.RDOSS = a.RDOSS AND e.F3DCLE = a.CCDCLE)
              AND NOT EXISTS (SELECT 1 FROM {b}.AB003 e WHERE e.RSOC = a.RSOC AND e.RDOSS = a.RDOSS AND e.F3DCLE = a.CCDCLE AND (e.F3RES <> 0 OR e.F3CDE <> 0))
              AND NOT EXISTS (SELECT 1 FROM {b}.AB002 m WHERE m.RSOC = a.RSOC AND m.RDOSS = a.RDOSS AND m.F2DCLE = a.CCDCLE AND m.F2RES <> 0)
              AND NOT EXISTS (SELECT 1 FROM {b}.A1002 l WHERE l.RSOC = a.RSOC AND l.CDDOS = a.RDOSS AND l.CDDCLE = a.CCDCLE)
              AND NOT EXISTS (SELECT 1 FROM {b}.CSTRD l WHERE l.RSOC = a.RSOC AND l.CDDOS = a.RDOSS AND l.CDDCLE = a.CCDCLE)
              AND EXISTS (SELECT 1 FROM {b}.D60001 x WHERE x.RSOC = d.RSOC AND x.RCOUT = d.RCOUT AND x.RDEV = d.RDEV AND x.RVERS = d.RVERS AND x.RHYPO = d.RHYPO)
            ORDER BY a.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """);
        var texte = Convert.ToString(trouve)!;
        var (numero, cle) = (int.Parse(texte[..5]), texte[5..].Trim());

        await using var tx = (System.Data.Odbc.OdbcTransaction)await cnx.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        try
        {
            var r = await NetPrint.Modules.Production.Donnees.RechargementDevisDb2.RechargerDansAsync(cnx, tx, b, 11, "NP11", numero, cle,
                new ChoixRechargement().Effectif(), null, DateTime.Now, default);
            Assert.Contains("quantité et prix", r.Recharges);
            Assert.Contains("taux de gâche", r.Recharges);
            var ecart = await Valeur(tx, $"""
                SELECT COUNT(*) FROM {b}.AB001 a JOIN {b}.D5000F d ON d.RSOC = a.RSOC AND d.RCOUT = 'C' AND d.RDEV = a.CCDEV AND d.RVERS = a.CCVERS AND d.RHYPO = a.CCHYP
                WHERE a.RSOC = 11 AND a.RDOSS = ? AND a.CCDCLE = ? AND (a.CCQTEC <> d.DEQTED OR a.CCGACT <> d.DETXGA OR a.CCLRFF <> d.DELRFF)
                """, numero, cle);
            Assert.Equal(0, Convert.ToInt32(ecart));
            Assert.Contains("éléments et coloris", r.Recharges);
            Assert.Contains("matières", r.Recharges);
            Assert.Contains("sous-traitances", r.Recharges);
            var elements = await Valeur(tx, $"""
                SELECT (SELECT COUNT(*) FROM {b}.AB003 WHERE RSOC = 11 AND RDOSS = ? AND F3DCLE = ?)
                     - (SELECT COUNT(*) FROM {b}.D60001 x JOIN {b}.AB001 a ON a.RSOC = x.RSOC AND a.CCDEV = x.RDEV AND a.CCVERS = x.RVERS AND a.CCHYP = x.RHYPO
                        WHERE x.RSOC = 11 AND x.RCOUT = 'C' AND a.RDOSS = ? AND a.CCDCLE = ?) FROM SYSIBM.SYSDUMMY1
                """, numero, cle, numero, cle);
            Assert.Equal(0, Convert.ToInt32(elements));
        }
        finally { await tx.RollbackAsync(); }
    }
}
