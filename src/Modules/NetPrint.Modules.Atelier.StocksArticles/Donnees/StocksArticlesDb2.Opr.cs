using System.Data.Odbc;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Lectures de la sortie de stock - Prépa (lot SA4) : getOpr et getQuantitesStockArticle d'ArticlesController, requêtes
// paramétrées. Stock : type de stock des produits finis ; dépôts surplus = B100F.DSTYPE = S.
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    // OPR et ses lignes non livrées (OPR015.ODLIVR <> O), par article puis commande, ou par commande puis article (PETgetOpr) ;
    // null si l'OPR n'existe pas. Comme le PHP, seules les lignes qui ont leur ligne de commande (NEG100) sont lues.
    public async Task<OprStocks?> OprAsync(OdbcConnection cnx, int societe, int opr, string article, string typeStock, int depotPrincipal,
        PresentationOpr presentation, CancellationToken ct)
    {
        var commentaires = (string?)null;
        await using (var rd = await Lire(cnx, "SELECT OETXT1, OETXT2, OETXT3, OETXT4 FROM {b}.OPR010 WHERE RSOC = ? AND OENUM = ?",
                         ct, societe, opr))
            if (await rd.ReadAsync(ct))
            {
                string[] morceaux = [rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3)];
                commentaires = presentation.CommentairesSurLignes ? ReglesPrepa.Lignes(morceaux) : ReglesPrepa.Texte(morceaux);
            }
        if (commentaires is null) return null;

        var filtreArticle = article == "" ? "" : " AND a.ODART = ?";
        object?[] valeurs = article == ""
            ? [typeStock, typeStock, depotPrincipal, societe, opr]
            : [typeStock, typeStock, depotPrincipal, societe, opr, article];
        var lignes = new List<(LigneOprStocks Ligne, string Client, AdresseLivraison Livraison)>();
        await using (var rd = await Lire(cnx, $"""
                         SELECT a.ODNLIG, a.ODART, a.ODIND, COALESCE(d.ARFIMP, ''), COALESCE(d.ADES, ''), a.ODDTLV, a.ODQTEA, a.ODQPREP,
                                a.ODNCDE, a.ODNCLE, COALESCE(c.CMODIR, ''), COALESCE(f.DNLIGA, 0),
                                COALESCE(i.ALRS, ''), COALESCE(i.ALPOST, ''), COALESCE(i.ALVILL, ''),
                                COALESCE(f.DNRS, ''), COALESCE(f.DNPOST, ''), COALESCE(f.DNVILL, ''),
                                COALESCE(c.CNOM, ''), COALESCE(c.CPOSTA, ''), COALESCE(c.CVILLE, ''),
                                COALESCE(g.OTTXT1, ''), COALESCE(g.OTTXT2, ''), COALESCE(g.OTTXT3, ''), COALESCE(g.OTTXT4, ''),
                                COALESCE(g.OTTXT5, ''), COALESCE(g.OTTXT6, ''), COALESCE(g.OTTXT7, ''), COALESCE(g.OTTXT8, ''),
                                COALESCE(g.OTTXT9, ''), COALESCE(g.OTTX10, ''),
                                (SELECT COALESCE(SUM(k.PRQENT), 0) FROM {"{b}"}.AK00F k WHERE k.RSOC = a.RSOC AND k.PRTSTO = ?
                                    AND k.PRREF = a.ODART AND k.PRIND = a.ODIND
                                    AND k.PRDEP NOT IN (SELECT s.RDEP FROM {"{b}"}.B100F s WHERE s.RSOC = a.RSOC AND s.DSTYPE = 'S')),
                                (SELECT COALESCE(SUM(k.PRQCDE), 0) FROM {"{b}"}.AK00F k WHERE k.RSOC = a.RSOC AND k.PRTSTO = ?
                                    AND k.PRREF = a.ODART AND k.PRIND = a.ODIND AND k.PRDEP = ?),
                                COALESCE(i.ALRUE1, ''), COALESCE(i.ALRUE2, ''), COALESCE(f.DNRUE1, ''), COALESCE(f.DNRUE2, ''),
                                COALESCE(c.CRUE1, ''), COALESCE(c.CRUE2, '')
                         FROM {"{b}"}.OPR010 e
                         JOIN {"{b}"}.OPR015 a ON a.RSOC = e.RSOC AND a.ODNUM = e.OENUM
                         LEFT JOIN {"{b}"}.AB001 b ON a.RSOC = b.RSOC AND a.ODNCDE = b.RDOSS AND a.ODNCLE = b.CCDCLE
                         LEFT JOIN {"{b}"}.AA0003 c ON b.RSOC = c.RSOC AND b.RGEN = c.RGEN AND b.RCLI = c.RCLI
                         LEFT JOIN {"{b}"}.SPF010 d ON a.RSOC = d.RSOC AND a.ODART = d.AARTIC AND a.ODIND = d.AINDIC
                         JOIN {"{b}"}.NEG100 f ON a.RSOC = f.RSOC AND a.ODNCDE = f.RDOSS AND a.ODNCLE = f.DNDCLE AND a.ODDLIG = f.DNNLIG
                         LEFT JOIN {"{b}"}.OPR016 g ON a.RSOC = g.RSOC AND a.ODNUM = g.ODNUM AND a.ODNLIG = g.ODNLIG
                         LEFT JOIN {"{b}"}.A500F i ON f.RSOC = i.RSOC AND f.DNLIGA = i.ALNLIG AND c.RGEN = i.RGEN AND c.RCLI = i.RCLI
                         WHERE e.RSOC = ? AND e.OENUM = ? AND a.ODLIVR <> 'O'{filtreArticle}
                         ORDER BY {(presentation.ParCommande ? "a.ODNCDE, a.ODART" : "a.ODART, a.ODNCDE")}, a.ODNLIG
                         """, ct, valeurs))
        {
            while (await rd.ReadAsync(ct))
            {
                var livraison = ReglesPrepa.Livraison(rd.Entier(11),
                    new AdresseLivraison(rd.Texte(12).Trim(), rd.Texte(33).Trim(), rd.Texte(34).Trim(), rd.Texte(13).Trim(), rd.Texte(14).Trim()),
                    new AdresseLivraison(rd.Texte(15).Trim(), rd.Texte(35).Trim(), rd.Texte(36).Trim(), rd.Texte(16).Trim(), rd.Texte(17).Trim()),
                    new AdresseLivraison(rd.Texte(18).Trim(), rd.Texte(37).Trim(), rd.Texte(38).Trim(), rd.Texte(19).Trim(), rd.Texte(20).Trim()));
                var texte = ReglesPrepa.Texte(Enumerable.Range(21, 10).Select(rd.Texte));
                lignes.Add((new LigneOprStocks(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim(), rd.Texte(3).Trim(), rd.Texte(4).Trim(),
                    rd.Date(5), rd.Nombre(6), rd.Nombre(7), rd.Nombre(31), rd.Nombre(32), texte, rd.Entier(8), rd.Texte(9).Trim(), []),
                    rd.Texte(10).Trim(), livraison));
            }
        }

        // OF affectés à la commande de chaque ligne (AB0020 de l'article pour la commande)
        var completes = new List<LigneOprStocks>();
        foreach (var (ligne, _, _) in lignes)
        {
            var lots = new List<string>();
            await using var rd = await Lire(cnx, """
                SELECT RDOSS, LADCLE FROM {b}.AB0020 WHERE RSOC = ? AND LAART = ? AND LAIND = ? AND LADOSC = ? AND LACLDC = ?
                ORDER BY RDOSS, LADCLE
                """, ct, societe, ligne.Article, ligne.Indice, ligne.Commande, ligne.CleCommande);
            while (await rd.ReadAsync(ct)) lots.Add(ReglesDeclaration.Lot(rd.Entier(0), rd.Texte(1).Trim()));
            completes.Add(ligne with { Lots = lots });
        }
        if (lignes.Count == 0) return new OprStocks(opr, "", "", "", "", "", "", "", commentaires, []);
        var (_, client, l) = lignes[0];
        return new OprStocks(opr, client, completes[0].DatePrevue, l.Nom, l.Rue1, l.Rue2, l.CodePostal, l.Ville, commentaires, completes);
    }

    // Clôture de l'OPR (StocksArticles PETREL, PETclotureOPR) : cartons ouverts, unités de l'OPR hors carton ou pas au statut 4,
    // lignes d'articles stockés pas entièrement préparées (OPR015.ODQTEA > ODQPREP, SPF010.ASTK = O)
    public async Task<(int CartonsOuverts, int UnitesNonConditionnees, int LignesAPreparer)> EtatClotureOprAsync(OdbcConnection cnx,
        int societe, int opr, CancellationToken ct)
    {
        async Task<int> Compter(string sql)
        {
            await using var rd = await Lire(cnx, sql, ct, societe, opr);
            return await rd.ReadAsync(ct) ? rd.Entier(0) : 0;
        }
        return (
            await Compter("SELECT COUNT(*) FROM {b}.PROD_COLISAGE WHERE SOCIETE = ? AND NUMERO_OPR = ? AND CLOTURE <> 'O'"),
            await Compter("""
                SELECT COUNT(*) FROM {b}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_OPR = ? AND (NUMERO_COLISAGE = 0 OR STATUT <> '4')
                """),
            await Compter("""
                SELECT COUNT(*) FROM {b}.OPR015 a JOIN {b}.SPF010 s ON a.RSOC = s.RSOC AND a.ODART = s.AARTIC AND a.ODIND = s.AINDIC
                WHERE a.RSOC = ? AND a.ODNUM = ? AND a.ODQTEA > a.ODQPREP AND s.ASTK = 'O'
                """));
    }

    // Courriel de clôture de l'OPR : adresses des assistantes des commandes (AI00F.ACMELE du profil OPR010.OEPROF), client et
    // lignes des commandes (quantité préparée, unité de vente)
    public async Task<(List<string> Adresses, string Client, List<LigneClotureOpr> Lignes)> CourrielClotureOprAsync(OdbcConnection cnx,
        int societe, int opr, CancellationToken ct)
    {
        var adresses = new List<string>();
        await using (var rd = await Lire(cnx, """
                         SELECT DISTINCT COALESCE(c.ACMELE, '') FROM {b}.OPR010 a
                         JOIN {b}.AI00F c ON c.RPRF = a.OEPROF
                         WHERE a.RSOC = ? AND a.OENUM = ?
                         """, ct, societe, opr))
            while (await rd.ReadAsync(ct)) adresses.Add(rd.Texte(0));
        var client = "";
        var lignes = new List<LigneClotureOpr>();
        await using (var rd = await Lire(cnx, """
                         SELECT a.RDOSS, a.CCDCLE, b.ODART, b.ODIND, COALESCE(d.DNDESA, ''), b.ODQPREP, COALESCE(c.AUNITE, ''),
                                COALESCE(e.CNOM, '')
                         FROM {b}.OPR015 b
                         JOIN {b}.AB001 a ON a.RSOC = b.RSOC AND a.RDOSS = b.ODNCDE AND a.CCDCLE = b.ODNCLE
                         JOIN {b}.SPF010 c ON c.RSOC = b.RSOC AND c.AARTIC = b.ODART AND c.AINDIC = b.ODIND
                         JOIN {b}.NEG100 d ON d.RSOC = b.RSOC AND d.RDOSS = b.ODNCDE AND d.DNDCLE = b.ODNCLE AND d.DNNLIG = b.ODDLIG
                         LEFT JOIN {b}.AA0003 e ON e.RSOC = a.RSOC AND e.RGEN = a.RGEN AND e.RCLI = a.RCLI
                         WHERE b.RSOC = ? AND b.ODNUM = ?
                         ORDER BY a.RDOSS, a.CCDCLE, b.ODART
                         """, ct, societe, opr))
            while (await rd.ReadAsync(ct))
            {
                if (client == "") client = rd.Texte(7).Trim();
                lignes.Add(new LigneClotureOpr(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim(), rd.Texte(3).Trim(), rd.Texte(4).Trim(),
                    rd.Nombre(5), rd.Texte(6).Trim()));
            }
        return (adresses, client, lignes);
    }

    // Stock de l'article par lot et emplacement (AP00F) hors dépôts surplus, puis le total des dépôts surplus (« SURPLUS »)
    public async Task<List<StockArticleStocks>> StockArticleAsync(OdbcConnection cnx, int societe, string article, string typeStock,
        CancellationToken ct)
    {
        var stock = new List<StockArticleStocks>();
        await using (var rd = await Lire(cnx, """
                         SELECT PELOT, TRIM(PEEMP), CAST(SUM(PEQTE) AS DECIMAL(15, 3)) FROM {b}.AP00F
                         WHERE RSOC = ? AND PETSTO = ? AND PEREF = ? AND PEQTE > 0
                               AND PEDEP NOT IN (SELECT RDEP FROM {b}.B100F WHERE RSOC = ? AND DSTYPE = 'S')
                         GROUP BY PELOT, TRIM(PEEMP)
                         ORDER BY PELOT, 2
                         """, ct, societe, typeStock, article, societe))
            while (await rd.ReadAsync(ct)) stock.Add(new StockArticleStocks(rd.Texte(0).Trim(), rd.Texte(1).Trim(), rd.Nombre(2)));
        await using (var rd = await Lire(cnx, """
                         SELECT COALESCE(SUM(PLQENT), 0) FROM {b}.AL00F
                         WHERE RSOC = ? AND PLTSTO = ? AND PLREF = ? AND PLQENT > 0
                               AND PLDEP IN (SELECT RDEP FROM {b}.B100F WHERE RSOC = ? AND DSTYPE = 'S')
                         """, ct, societe, typeStock, article, societe))
            if (await rd.ReadAsync(ct) && rd.Nombre(0) > 0) stock.Add(new StockArticleStocks("", ReglesPrepa.Surplus, rd.Nombre(0)));
        return stock;
    }
}
