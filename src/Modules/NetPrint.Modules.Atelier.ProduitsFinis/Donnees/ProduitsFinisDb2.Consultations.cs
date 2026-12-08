using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Consultations (lot T2) : lectures de getEmplacementsArticle (ArticlesController) et getUnitesEmplacements
// (ArticlesControllerGRAPPG), réédition d'étiquette de GRAediteEtiquetteSSCC (DOS158NAV). Requêtes paramétrées, société de la
// session ; unités « en stock » : statut hors 0, 5, 6, 7 partout (le PHP gardait les unités sorties ou retournées dans la
// liste des unités d'une référence).
// =====================================================================

// Ligne de stock lue (AP00F), avant le rattachement de ses unités
internal sealed record LigneStockLue(
    int Depot, string NomDepot, string Lot, int NumeroOf, string CleOf, string Emplacement, string Indice, decimal Quantite,
    int NombreUnites, string RefImprime, string Designation, string Client);

internal sealed partial class ProduitsFinisDb2
{
    private static readonly string StatutsHorsStock = string.Join(", ", ReglesConsultation.StatutsHorsStock.Select(s => $"'{s}'"));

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

    // Unités en stock (quantité > 0) des emplacements commençant par la saisie, triées par emplacement, article, SSCC ;
    // au plus « maximum » unités, plus une pour savoir si la liste est coupée
    public async Task<List<UniteAtelier>> UnitesEmplacementAsync(OdbcConnection cnx, int societe, string emplacement, int maximum,
        CancellationToken ct)
    {
        var unites = new List<UniteAtelier>();
        await using var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresUnite}
            WHERE a.SOCIETE = ? AND a.QUANTITE_EX > 0 AND a.EMPLACEMENT LIKE CAST(? AS VARCHAR(40)) ESCAPE '\'
                  AND a.STATUT NOT IN ({StatutsHorsStock})
            ORDER BY a.EMPLACEMENT, a.ARTICLE, a.NUMERO_SSCC
            FETCH FIRST {maximum + 1} ROWS ONLY
            """, ct, societe, ReglesConsultation.DebutEmplacement(emplacement));
        while (await rd.ReadAsync(ct)) unites.Add(LireUnite(rd));
        return unites;
    }

    // Réédition de l'étiquette d'une unité : programme DOS158NAV de l'IBM i (bibliothèque des programmes) ; false si l'appel
    // échoue (journalisé)
    public async Task<bool> ReediterEtiquetteAsync(OdbcConnection cnx, int societe, string sscc, string profil, CancellationToken ct)
    {
        var parametre = ReglesConsultation.ParametreReedition(societe, sscc, profil);
        try
        {
            await Executer(cnx, null, "CALL QSYS2.QCMDEXC(?)", ct,
                $"CALL PGM({BibliothequePgm}/DOS158NAV) PARM('{parametre.Replace("'", "''")}')");
            return true;
        }
        catch (OdbcException ex)
        {
            Journal.LogWarning(ex, "Atelier : DOS158NAV non exécuté (société {Societe}, unité {Sscc}, profil {Profil})", societe, sscc, profil);
            return false;
        }
    }
}
