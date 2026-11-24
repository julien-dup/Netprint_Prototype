using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P6c : répartition des articles par planche (DOSREP)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class RepartitionDossierTests
{
    private static readonly ParametresRepartition Simples = new(false, false, false);

    private static SaisieRepartition Saisie(int?[] planches, params (long Quantite, int?[] Poses)[] lignes)
    {
        var s = new SaisieRepartition();
        for (var n = 0; n < planches.Length; n++) s.Planches[n] = new PlancheRepartition { Poses = planches[n], Code = planches[n] is > 0 ? $"{n + 1}" : "" };
        var ligne = 0;
        foreach (var (q, poses) in lignes)
        {
            var l = new LigneRepartition { Ligne = ++ligne, Article = $"A{ligne}", Quantite = q };
            for (var n = 0; n < poses.Length; n++) l.Poses[n] = poses[n];
            s.Lignes.Add(l);
        }
        return s;
    }

    private static List<string> Zones(SaisieRepartition s, ParametresRepartition? p = null, Dictionary<int, FormeDecoupe>? formes = null,
        HashSet<int>? process = null) =>
        [.. RepartitionDossierService.Controler(RepartitionDossierService.Normaliser(s), p ?? Simples, formes ?? [], process ?? [])
            .Select(e => $"{e.Ligne}:{e.Planche}:{e.Zone}")];

    // CalcDet / CalcTot : exemplaires = quantité × poses de la planche / poses de l'article (arrondi), feuilles tronquées
    [Fact]
    public void Exemplaires_et_feuilles()
    {
        var t = RepartitionDossierService.Calculer(Saisie([3, 2], (10_000, [2, 1]), (5_000, [1, 1])));
        Assert.Equal(6_667 + 2_500, t.Exemplaires[0]);         // 10 000 × 2/3 arrondi + 5 000 × 1/2
        Assert.Equal(3_333 + 2_500, t.Exemplaires[1]);
        Assert.Equal(3_056, t.Feuilles[0]);      // 9 167 / 3 = 3 055,7 : arrondi au supérieur (David, 24/11)
        Assert.Equal(2_917, t.Feuilles[1]);      // 5 833 / 2 = 2 916,5
        Assert.Equal([3, 2], t.PosesArticles.Take(2));
        Assert.Equal(0, t.Vides[0]);
    }

    // Les 15 planches comptent dans les poses de l'article (DOSREP : 10, anomalie 1)
    [Fact]
    public void Poses_de_l_article_sur_15_planches()
    {
        var poses = new int?[15];
        poses[0] = 1;
        poses[11] = 1;
        var planches = new int?[15];
        planches[0] = 1;
        planches[11] = 1;
        var t = RepartitionDossierService.Calculer(Saisie(planches, (1_000, poses)));
        Assert.Equal(500, t.Exemplaires[0]);
        Assert.Equal(500, t.Exemplaires[11]);
    }

    [Fact]
    public void Controles_des_planches()
    {
        var s = Saisie([2, 0, 3], (100, [2, 0, 1]));
        s.Planches[1].Code = "9";                          // code sans poses
        s.Planches[2].Code = "1";                          // code en double ; poses ≠ poses des articles
        Assert.Equal(["-1:1:Poses", "-1:2:Code", "-1:2:Poses"], Zones(s));
    }

    [Fact]
    public void Forme_et_process()
    {
        var s = Saisie([4, 2], (100, [4, 2]));
        s.Planches[0].Forme = 11;                          // détruite
        s.Planches[1].Forme = 12;                          // 1 pose seulement
        s.Planches[1].Process = 7;                         // inconnu
        var formes = new Dictionary<int, FormeDecoupe> { [11] = new(true, 10), [12] = new(false, 1) };
        Assert.Equal(["-1:0:Forme", "-1:0:Process", "-1:1:Poses", "-1:1:Process"],
            Zones(s, new ParametresRepartition(true, false, true), formes));
        s.Planches[0].Forme = RepartitionDossierService.SansForme;
        Assert.DoesNotContain(Zones(s, new ParametresRepartition(false, true, false), formes), z => z.StartsWith("-1:0"));
    }

    // Avec une étude, les poses de la planche peuvent dépasser celles des articles (poses vides)
    [Fact]
    public void Poses_vides_avec_une_etude()
    {
        var s = Saisie([5], (100, [4]));
        Assert.Equal(["-1:0:Poses"], Zones(s));
        s.Etude = 12;
        Assert.Empty(Zones(s));
        Assert.Equal(1, RepartitionDossierService.Calculer(s).Vides[0]);
    }

    [Fact]
    public void Process_retires()
    {
        var avant = Saisie([1, 1]);
        avant.Planches[0].Process = 5;
        avant.Planches[1].Process = 6;
        var apres = avant.Copier();
        apres.Planches[1].Process = 5;
        Assert.Equal([6], RepartitionDossierService.ProcessRetires(avant, apres));
    }

    // Dossier récent de la société 11 avec une répartition : relu, réenregistré avec une pose de plus sur une planche vide
    // (exemplaires et feuilles écrits), puis refus sur empreinte périmée ; transaction annulée
    [FactDb2Ecriture]
    public async Task Relecture_et_enregistrement_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.ABREPE e JOIN {b}.AB001 a ON a.RSOC = e.RSOC AND a.RDOSS = e.RDOSS AND a.CCDCLE = e.LADCLE
            WHERE e.RSOC = ? AND a.CCTAGS = ' ' AND e.LRNEX1 <> 0 AND e.LRPO15 = 0
              AND (SELECT COUNT(*) FROM {b}.ETU010E t WHERE t.RSOC = a.RSOC AND t.ETDOSS = a.RDOSS AND t.ETDCLE = a.CCDCLE) = 0
            ORDER BY a.CCDATA DESC, a.CCDATM DESC FETCH FIRST 1 ROW ONLY
            """, [11]))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var lu = await RepartitionDossierDb2.LireDansAsync(cnx, null, b, 11, numero, cle, null, default);
        Assert.NotNull(lu);
        Assert.NotEmpty(lu.Saisie.Lignes);
        var empreinte = RepartitionDossierService.Empreinte(lu.Saisie);
        var s = RepartitionDossierService.Normaliser(lu.Saisie);
        s.Planches[14] = new PlancheRepartition { Poses = 1, Code = "Z9" };
        s.Lignes[0].Poses[14] = 1;
        var totaux = RepartitionDossierService.Calculer(s);

        async Task<decimal> Valeur(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, [numero, cle]);
            return Convert.ToDecimal(await cmd.ExecuteScalarAsync() ?? -1m);
        }
        const string ou = "WHERE RSOC = 11 AND RDOSS = ? AND LADCLE = ?";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await RepartitionDossierDb2.EnregistrerDansAsync(cnx, tx, b, 11, numero, cle, s, totaux, new HashSet<int>(), empreinte,
                RepartitionDossierService.Empreinte, default);
            Assert.Equal(1, await Valeur(tx, $"SELECT LRPO15 FROM {b}.ABREPE {ou}"));
            Assert.Equal(totaux.Exemplaires[14], await Valeur(tx, $"SELECT LRNE15 FROM {b}.ABREPE {ou}"));
            Assert.Equal(totaux.Feuilles[0], await Valeur(tx, $"SELECT LRNFL1 FROM {b}.ABREPE {ou}"));
            Assert.Equal(s.Lignes.Count, await Valeur(tx, $"SELECT COUNT(*) FROM {b}.ABREPD {ou}"));
            var relu = await RepartitionDossierDb2.LireDansAsync(cnx, tx, b, 11, numero, cle, null, default);
            Assert.Equal(1, relu!.Saisie.Lignes[0].Poses[14]);
            await Assert.ThrowsAsync<RegleMetierException>(() => RepartitionDossierDb2.EnregistrerDansAsync(cnx, tx, b, 11, numero, cle, s, totaux,
                new HashSet<int>(), empreinte, RepartitionDossierService.Empreinte, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Valeur(null, $"SELECT LRPO15 FROM {b}.ABREPE {ou}"));
    }
}
