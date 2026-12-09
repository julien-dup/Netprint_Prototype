using System.Data.Odbc;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Conditionnement de StocksArticles (lot SA5) : lectures des cartons d'un OPR (colis de getOpr d'ArticlesController).
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    // Statut de l'OPR (OPR010.OESTAT : 4 = livré) ; null si l'OPR n'existe pas
    public async Task<string?> StatutOprAsync(OdbcConnection cnx, int societe, int opr, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT OESTAT FROM {b}.OPR010 WHERE RSOC = ? AND OENUM = ?", ct, societe, opr);
        return await rd.ReadAsync(ct) ? rd.Texte(0).Trim() : null;
    }

    // Cartons de l'OPR (PROD_COLISAGE) et leurs unités, par carton, article, OF et SSCC
    public async Task<List<CartonStocks>> CartonsAsync(OdbcConnection cnx, int societe, int opr, CancellationToken ct)
    {
        var cartons = new List<(int Numero, decimal Poids, bool Cloture, int Bl, List<UniteCarton> Unites)>();
        await using var rd = await Lire(cnx, """
            SELECT a.NUMERO_COLISAGE, a.CLOTURE, COALESCE(a.POIDS, 0), COALESCE(a.NUMERO_BL, 0), b.NUMERO_SSCC,
                   COALESCE(b.ARTICLE, ''), COALESCE(b.INDICE, ''), COALESCE(art.ADES, ''), COALESCE(art.ARFIMP, ''),
                   COALESCE(b.DEPOT, 0), COALESCE(b.EMPLACEMENT, ''), COALESCE(b.QUANTITE_EX, 0), COALESCE(b.NUMERO_OF, 0),
                   COALESCE(b.CLE_OF, ''), COALESCE(cde.RDOSS, 0), COALESCE(cde.CCDCLE, ''), COALESCE(cde.CCREFC, ''),
                   COALESCE(d.CMODIR, '')
            FROM {b}.PROD_COLISAGE a
            LEFT JOIN {b}.PROD_ENTITE b ON a.SOCIETE = b.SOCIETE AND a.NUMERO_COLISAGE = b.NUMERO_COLISAGE AND a.NUMERO_OPR = b.NUMERO_OPR
            LEFT JOIN {b}.SPF010 art ON b.SOCIETE = art.RSOC AND b.ARTICLE = art.AARTIC AND b.INDICE = art.AINDIC
            LEFT JOIN {b}.AB001 c ON b.SOCIETE = c.RSOC AND b.NUMERO_OF = c.RDOSS AND b.CLE_OF = c.CCDCLE
            LEFT JOIN {b}.AA0003 d ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
            LEFT JOIN {b}.OPR015 opr ON b.SOCIETE = opr.RSOC AND b.NUMERO_OPR = opr.ODNUM AND b.NUMERO_LIGNE_OPR = opr.ODNLIG
            LEFT JOIN {b}.AB001 cde ON opr.RSOC = cde.RSOC AND opr.ODNCDE = cde.RDOSS AND opr.ODNCLE = cde.CCDCLE
            WHERE a.SOCIETE = ? AND a.NUMERO_OPR = ?
            ORDER BY a.NUMERO_COLISAGE, b.ARTICLE, b.NUMERO_OF, b.NUMERO_SSCC
            """, ct, societe, opr);
        while (await rd.ReadAsync(ct))
        {
            var numero = rd.Entier(0);
            if (cartons.Count == 0 || cartons[^1].Numero != numero)
                cartons.Add((numero, rd.Nombre(2), rd.Texte(1).Trim() == "O", rd.Entier(3), []));
            var sscc = rd.Texte(4).Trim();
            if (sscc == "") continue;
            cartons[^1].Unites.Add(new UniteCarton(sscc, rd.Texte(5).Trim(), rd.Texte(6).Trim(), rd.Texte(7).Trim(), rd.Texte(8).Trim(),
                rd.Entier(9), rd.Texte(10).Trim(), rd.Nombre(11), rd.Entier(12), rd.Texte(13).Trim(), rd.Entier(14), rd.Texte(15).Trim(),
                rd.Texte(16).Trim(), rd.Texte(17).Trim()));
        }
        return [.. cartons.Select(c => new CartonStocks(c.Numero, c.Poids, c.Cloture, c.Bl, c.Unites))];
    }
}
