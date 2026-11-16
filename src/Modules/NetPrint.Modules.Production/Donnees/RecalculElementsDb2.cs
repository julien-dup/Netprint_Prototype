using System.Data.Odbc;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Recalcul des éléments AB003 d'un dossier ouvert pour sa quantité (DOS500 SPRECE, voir RecalculElements), dans la transaction
// de l'ouverture. Type de produit « mille plus » : AA0002 du type de la catégorie (AA0009.TTYPDT), pour la catégorie, sinon
// pour la catégorie blanche.
// =====================================================================
internal static class RecalculElementsDb2
{
    // Paramètres du dossier pour le calcul (tolérance CCTOLP et macule TPMACU : poids détaillé) ; null si le dossier n'existe pas
    public static async Task<RecalculElements.Dossier?> DossierAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero,
        string cle, CancellationToken ct)
    {
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT a.CCQTEC, a.CCNEXP, a.CCEXPL, a.CCODHT, a.CCGACT,
                   COALESCE(p.TPMILL, ' '), a.CCTOLP, COALESCE(p.TPMACU, 0)
            FROM {b}.AB001 a
            LEFT OUTER JOIN {b}.AA0009 t ON t.RSOC = a.RSOC AND t.RCAT = a.CCAT
            LEFT OUTER JOIN LATERAL (SELECT x.TPMILL, x.TPMACU FROM {b}.AA0002 x WHERE x.RSOC = a.RSOC AND x.RTYPD = t.TTYPDT AND x.RCAT IN (a.CCAT, ' ')
                                     ORDER BY CASE WHEN x.RCAT = a.CCAT THEN 0 ELSE 1 END FETCH FIRST 1 ROW ONLY) p ON 1 = 1
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
            """, ct, societe, numero, cle);
        return await rd.ReadAsync(ct)
            ? new(rd.Nombre(0), rd.Nombre(1), rd.Texte(2), rd.Texte(3), rd.Nombre(4), rd.Texte(5) == "O", rd.Nombre(6), rd.Nombre(7))
            : null;
    }

    public static async Task RecalculerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var dossier = await DossierAsync(cnx, tx, b, societe, numero, cle, ct);
        if (dossier is null) return;

        var elements = new List<(int Ligne, RecalculElements.Element Element, decimal QteFeuilles)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT F3LIG, F3QTEE, F3IDEM, F3POSE, F3GACV, F3NTRG, F3NBFT, F3HAFT, F3US, F3FOUB, F3LRFP, F3HAFP, F3GRAM, F3QTE, F3QTNF
            FROM {b}.AB003 WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ?
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
                elements.Add((rd.Entier(0), new RecalculElements.Element(rd.Nombre(1), rd.Nombre(2), rd.Nombre(3), rd.Nombre(4), rd.Nombre(5),
                    rd.Nombre(6), rd.Nombre(7), rd.Texte(8), rd.Texte(9), rd.Entier(10), rd.Entier(11), rd.Entier(12), rd.Nombre(13)), rd.Nombre(14)));

        foreach (var (ligne, element, qteFeuilles) in elements)
        {
            var r = RecalculElements.Recalculer(element, dossier, qteFeuilles);
            await using var cmd = Db2Production.Commande(cnx, tx, $"""
                UPDATE {b}.AB003 SET F3NTR = ?, F3NTRM = ?, F3NML = ?, F3QTML = ?, F3QTNF = ?, F3QTE = ?
                WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ?
                """, [r.Tours, r.ToursMille, r.Metres, r.QuantiteMetres, r.QuantiteFeuilles, r.Quantite, societe, numero, cle, ligne]);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
