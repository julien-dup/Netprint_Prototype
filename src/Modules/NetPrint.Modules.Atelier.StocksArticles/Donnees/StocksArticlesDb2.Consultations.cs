using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Consultations de StocksArticles (lot SA1) : getEntite, getUnitesEmplacements et editeEtiquetteSSCC d'ArticlesController.
// Écarts avec PPG (analyse § 5) : jointures internes sur l'article, l'OF et le client (une unité sans l'un d'eux n'est pas
// trouvée) et aucune condition de statut pour la fiche ; pas de filtre de quantité pour un emplacement ; réédition par
// DOS159NAV (DOS158NAV et profil d'impression pour PPG).
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    private static readonly string StatutsHorsStock =
        string.Join(", ", ReglesConsultationCommunes.StatutsHorsStock.Select(s => $"'{s}'"));

    private const string JointuresInternes = """
        {b}.PROD_ENTITE a
        JOIN {b}.SPF010 b ON a.SOCIETE = b.RSOC AND a.ARTICLE = b.AARTIC AND a.INDICE = b.AINDIC
        JOIN {b}.AB001 c ON a.SOCIETE = c.RSOC AND a.NUMERO_OF = c.RDOSS AND a.CLE_OF = c.CCDCLE
        JOIN {b}.AA0003 d ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
        LEFT OUTER JOIN {b}.B100F e ON a.SOCIETE = e.RSOC AND a.DEPOT = e.RDEP
        LEFT OUTER JOIN {b}.PROD_COLISAGE f ON a.SOCIETE = f.SOCIETE AND a.NUMERO_COLISAGE = f.NUMERO_COLISAGE AND a.NUMERO_OPR = f.NUMERO_OPR
        LEFT OUTER JOIN {b}.EXP009 g ON a.SOCIETE = g.RSOC AND a.NUMERO_BL = g.HNOBL
        LEFT OUTER JOIN {b}.OPR015 h ON a.SOCIETE = h.RSOC AND a.NUMERO_OPR = h.ODNUM AND a.NUMERO_LIGNE_OPR = h.ODNLIG
        """;

    // Fiche d'une unité (getEntite) ; null si elle n'existe pas (ou sans article, OF ou client)
    public async Task<FicheUnite?> FicheAsync(OdbcConnection cnx, int societe, string sscc, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresInternes}
            WHERE a.SOCIETE = ? AND a.NUMERO_SSCC = ?
            """, ct, societe, sscc);
        return await rd.ReadAsync(ct) ? new FicheUnite(false, "", [LireUnite(rd)]) : null;
    }

    // Unités des emplacements commençant par la saisie (getUnitesEmplacements), hors statuts 0, 5, 6, 7, triées par
    // emplacement, article, SSCC ; au plus « maximum » unités, plus une pour savoir si la liste est coupée
    public async Task<List<UniteAtelier>> UnitesEmplacementAsync(OdbcConnection cnx, int societe, string emplacement, int maximum,
        CancellationToken ct)
    {
        var unites = new List<UniteAtelier>();
        await using var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresUnite}
            WHERE a.SOCIETE = ? AND a.EMPLACEMENT LIKE CAST(? AS VARCHAR(40)) ESCAPE '\'
                  AND a.STATUT NOT IN ({StatutsHorsStock})
            ORDER BY a.EMPLACEMENT, a.ARTICLE, a.NUMERO_SSCC
            FETCH FIRST {maximum + 1} ROWS ONLY
            """, ct, societe, ReglesConsultationCommunes.DebutEmplacement(emplacement));
        while (await rd.ReadAsync(ct)) unites.Add(LireUnite(rd));
        return unites;
    }

    // Réédition de l'étiquette d'une unité : programme de la version (DOS159NAV ; DOS155NAV pour StocksArticles PETREL) dans la
    // bibliothèque des programmes de l'IBM i ; false si l'appel échoue (journalisé)
    public async Task<bool> ReediterEtiquetteAsync(OdbcConnection cnx, int societe, string sscc, string programme, CancellationToken ct)
    {
        var parametre = ReglesConsultationStocks.ParametreReedition(societe, sscc);
        try
        {
            await ExecuterAsync(cnx, null, "CALL QSYS2.QCMDEXC(?)", ct,
                $"CALL PGM({BibliothequePgm}/{programme}) PARM('{parametre.Replace("'", "''")}')");
            return true;
        }
        catch (OdbcException ex)
        {
            Journal.LogWarning(ex, "Atelier : {Programme} non exécuté (société {Societe}, unité {Sscc})", programme, societe, sscc);
            return false;
        }
    }
}
