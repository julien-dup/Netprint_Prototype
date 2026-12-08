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
}
