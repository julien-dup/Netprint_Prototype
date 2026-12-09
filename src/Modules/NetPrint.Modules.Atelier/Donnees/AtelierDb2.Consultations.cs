using System.Data.Odbc;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Donnees;

// =====================================================================
// Consultations communes aux versions (getEmplacementsArticle d'ArticlesController, image de articleJPEG.php) : requêtes
// paramétrées, société de la session ; unités « en stock » : statut hors 0, 5, 6, 7 (le PHP gardait les unités sorties ou
// retournées dans la liste des unités d'une référence). Reprises de la famille Produits finis (lot T2) au lot SA1.
// =====================================================================

// Ligne de stock lue (AP00F), avant le rattachement de ses unités
internal sealed record LigneStockLue(
    int Depot, string NomDepot, string Lot, int NumeroOf, string CleOf, string Emplacement, string Indice, decimal Quantite,
    int NombreUnites, string RefImprime, string Designation, string Client);

internal partial class AtelierDb2
{
    private static readonly string StatutsHorsStock =
        string.Join(", ", ReglesConsultationCommunes.StatutsHorsStock.Select(s => $"'{s}'"));

    // Stock produits finis d'un article (type de stock TYPESTOCKPF) par lot, dépôt, emplacement : lignes AP00F en stock qui ont
    // des unités, triées par lot, dépôt, emplacement
    public async Task<List<LigneStockLue>> LignesStockAsync(OdbcConnection cnx, int societe, string typeStock, string article,
        CancellationToken ct)
    {
        var lignes = new List<LigneStockLue>();
        await using var rd = await Lire(cnx, $"""
            SELECT a.PEDEP, c.DDIR, a.PELOT, p.NUMERO_OF, p.CLE_OF, a.PEEMP, a.PEIND, a.PEQTE, COUNT(p.NUMERO_SSCC),
                   d.ARFIMP, d.ADES, COALESCE(e.CMODIR, '')
            FROM {"{b}"}.AP00F a
            JOIN {"{b}"}.PROD_ENTITE p ON a.RSOC = p.SOCIETE AND DIGITS(p.NUMERO_OF) CONCAT p.CLE_OF = a.PELOT AND a.PEDEP = p.DEPOT
                 AND a.PEREF = p.ARTICLE AND a.PEIND = p.INDICE AND a.PEEMP = p.EMPLACEMENT AND p.STATUT NOT IN ({StatutsHorsStock})
            JOIN {"{b}"}.B100F c ON a.RSOC = c.RSOC AND a.PEDEP = c.RDEP
            JOIN {"{b}"}.SPF010 d ON a.RSOC = d.RSOC AND a.PEREF = d.AARTIC AND a.PEIND = d.AINDIC
            LEFT OUTER JOIN {"{b}"}.AA0003 e ON d.RSOC = e.RSOC AND d.AGEN = e.RGEN AND d.ACLI = e.RCLI
            WHERE a.RSOC = ? AND a.PETSTO = ? AND a.PEREF = ? AND a.PEQTE > 0
            GROUP BY a.PEDEP, c.DDIR, a.PELOT, p.NUMERO_OF, p.CLE_OF, a.PEEMP, a.PEIND, a.PEQTE, d.ARFIMP, d.ADES, e.CMODIR
            ORDER BY a.PELOT, a.PEDEP, a.PEEMP
            """, ct, societe, typeStock, article);
        while (await rd.ReadAsync(ct))
            lignes.Add(new LigneStockLue(
                Depot: rd.Entier(0), NomDepot: rd.Texte(1), Lot: rd.Texte(2), NumeroOf: rd.Entier(3), CleOf: rd.Texte(4),
                Emplacement: rd.Texte(5), Indice: rd.Texte(6), Quantite: rd.Nombre(7), NombreUnites: rd.Entier(8),
                RefImprime: rd.Texte(9), Designation: rd.Texte(10), Client: rd.Texte(11)));
        return lignes;
    }

    // Unités en stock d'un article, par dépôt, emplacement, OF, clé et indice (rattachées aux lignes de stock)
    public async Task<ILookup<(int Depot, string Emplacement, int NumeroOf, string CleOf, string Indice), UniteStock>> UnitesStockAsync(
        OdbcConnection cnx, int societe, string article, CancellationToken ct)
    {
        var unites = new List<((int, string, int, string, string) Cle, UniteStock Unite)>();
        await using (var rd = await Lire(cnx, $"""
                         SELECT DEPOT, EMPLACEMENT, NUMERO_OF, CLE_OF, INDICE, NUMERO_SSCC, QUANTITE_EX, DATE_HEURE_FABRICATION,
                                NUMERO_OPR, NUMERO_COLISAGE, CDT_FINAL, PALETTE_GROUP
                         FROM {"{b}"}.PROD_ENTITE
                         WHERE SOCIETE = ? AND ARTICLE = ? AND STATUT NOT IN ({StatutsHorsStock})
                         ORDER BY NUMERO_SSCC
                         """, ct, societe, article))
        {
            while (await rd.ReadAsync(ct))
                unites.Add(((rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Texte(4)),
                    new UniteStock(rd.Texte(5), rd.Nombre(6), rd.Date(7), rd.Entier(8), rd.Entier(9), rd.Texte(10), rd.Texte(11))));
        }
        return unites.ToLookup(x => x.Cle, x => x.Unite);
    }

    // Image d'un article (articleJPEG.php : SPF019.AIMAGE) ; null si l'article n'a pas d'image
    public async Task<byte[]?> ImageArticleAsync(OdbcConnection cnx, int societe, string article, CancellationToken ct)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT AIMAGE FROM {Bib}.SPF019 WHERE RSOC = ? AND AARTIC = ?";
        cmd.Parameters.Add(new OdbcParameter { Value = societe });
        cmd.Parameters.Add(new OdbcParameter { Value = article });
        var valeur = await cmd.ExecuteScalarAsync(ct);
        return valeur is byte[] { Length: > 0 } image ? image : null;
    }

    // Dépôts proposés à la tablette (B100F.DTABLET = O), par code
    public async Task<List<DepotAtelier>> DepotsAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var depots = new List<DepotAtelier>();
        await using var rd = await Lire(cnx, """
            SELECT RDEP, DLIB, DTABTYP, DEMPDFT FROM {b}.B100F WHERE RSOC = ? AND DTABLET = 'O' ORDER BY RDEP
            """, ct, societe);
        while (await rd.ReadAsync(ct))
            depots.Add(new DepotAtelier(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim() == "1", rd.Texte(3).Trim()));
        return depots;
    }

    // Un dépôt (B100F, depot/{code}) ; null s'il n'existe pas
    public async Task<DepotAtelier?> DepotAsync(OdbcConnection cnx, int societe, int depot, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT RDEP, DLIB, DTABTYP, DEMPDFT FROM {b}.B100F WHERE RSOC = ? AND RDEP = ?", ct, societe, depot);
        return await rd.ReadAsync(ct)
            ? new DepotAtelier(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim() == "1", rd.Texte(3).Trim())
            : null;
    }

    // Articles à fabriquer d'un OF (getofarticles) : non soldés d'abord, puis par article ; null si l'OF n'existe pas
    public async Task<ArticlesOf?> ArticlesOfAsync(OdbcConnection cnx, int societe, int numero, string cle, string article,
        string indice, CancellationToken ct)
    {
        var filtre = "";
        var valeurs = new List<object?> { societe, numero, cle };
        if (article != "") { filtre += " AND c.LAART = ?"; valeurs.Add(article); }
        if (indice != "") { filtre += " AND c.LAIND = ?"; valeurs.Add(indice); }
        var articles = new List<ArticleOf>();
        string client = "", designation1 = "", designation2 = "";
        await using (var rd = await Lire(cnx, """
                         SELECT TRIM(a.CCDES1), TRIM(a.CCDES2), TRIM(COALESCE(b.CNOM, '')), c.LALIG, c.LAART, c.LAIND, c.LAQTEC, c.LAQTEF,
                                c.LAQTEA, c.LASOLD, c.LADOSC, c.LACLDC, TRIM(d.ARFIMP), d.ASTK, TRIM(d.ADES), d.ANPAL * d.AEMBP
                         FROM {b}.AB001 a
                         LEFT OUTER JOIN {b}.AA0003 b ON a.RSOC = b.RSOC AND a.RGEN = b.RGEN AND a.RCLI = b.RCLI
                         JOIN {b}.AB0020 c ON a.RSOC = c.RSOC AND a.RDOSS = c.RDOSS AND a.CCDCLE = c.LADCLE
                         JOIN {b}.SPF010 d ON c.RSOC = d.RSOC AND c.LAART = d.AARTIC AND c.LAIND = d.AINDIC
                         WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                         """ + filtre + " ORDER BY c.LASOLD, c.LAART", ct, [.. valeurs]))
        {
            while (await rd.ReadAsync(ct))
            {
                if (articles.Count == 0) (designation1, designation2, client) = (rd.Texte(0), rd.Texte(1), rd.Texte(2));
                articles.Add(new ArticleOf(
                    Ligne: rd.Entier(3), Article: rd.Texte(4).Trim(), Indice: rd.Texte(5).Trim(), RefImprime: rd.Texte(12),
                    Designation: rd.Texte(14), QuantiteLancee: rd.Nombre(6), QuantiteFabriquee: rd.Nombre(7),
                    QuantiteAffectee: rd.Nombre(8), Soldee: rd.Texte(9) == "O", Commande: rd.Entier(10), CleCommande: rd.Texte(11),
                    QuantiteParPalette: rd.Nombre(15), GereEnStock: rd.Texte(13).Trim() == "O"));
            }
        }
        return articles.Count == 0 ? null : new ArticlesOf(numero, cle, client, designation1, designation2, articles);
    }

    // Emplacement (STO050, emplacement/{code}) et sa mise en forme (STO005) ; null s'il n'existe pas (lot T3 de PPG, socle au
    // lot SA3)
    public async Task<EmplacementAtelier?> EmplacementAsync(OdbcConnection cnx, int societe, string code, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, """
            SELECT b.ESEMP, b.ESLIB, b.ESDEP, COALESCE(c.PSEMP1, 0), COALESCE(c.PSEMP2, 0), COALESCE(c.PSEMP3, 0), b.ESOPT2
            FROM {b}.STO050 b LEFT OUTER JOIN {b}.STO005 c ON b.RSOC = c.RSOC
            WHERE b.RSOC = ? AND b.ESEMP = ?
            FETCH FIRST 1 ROW ONLY
            """, ct, societe, code);
        if (!await rd.ReadAsync(ct)) return null;
        var emplacement = rd.Texte(0).Trim();
        return new EmplacementAtelier(emplacement, rd.Texte(1).Trim(), rd.Entier(2),
            ReglesConsultationCommunes.FormaterEmplacement(emplacement, rd.Entier(3), rd.Entier(4), rd.Entier(5)), rd.Texte(6).Trim() == "O");
    }
}
