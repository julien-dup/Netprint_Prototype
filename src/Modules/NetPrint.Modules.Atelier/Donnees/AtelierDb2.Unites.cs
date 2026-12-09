using System.Data.Odbc;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Atelier.Donnees;

// =====================================================================
// Lecture d'une unité de PROD_ENTITE et de ce qui l'entoure, commune aux familles (colonnes de GRAGetEntite / getEntite) ;
// chaque famille écrit ses propres requêtes (jointures, filtres) avec ces briques. Remontées de Produits finis au lot SA1.
// =====================================================================
internal partial class AtelierDb2
{
    // Colonnes et jointures d'une unité et de ce qui l'entoure (GRAGetEntite, getUnitesEmplacements), lues par LireUnite
    protected const string ColonnesUnite = """
        a.NUMERO_SSCC, a.STATUT, b.ARFIMP, b.ADES, a.ARTICLE, a.INDICE, d.CNOM, a.NUMERO_OF, a.CLE_OF, c.CCDES1, c.CCDES2,
        a.QUANTITE_EX, a.DATE_HEURE_FABRICATION, a.DEPOT, CASE WHEN a.DEPOT = 0 THEN '' ELSE e.DDIR END, a.EMPLACEMENT,
        a.OPERATEUR_FABRICATION, a.OPERATEUR_MISE_EN_STOCK, a.OPERATEUR_SORTIE_STOCK, a.NUMERO_COLISAGE, f.OPERATEUR_COLISAGE,
        a.NUMERO_OPR, h.ODNCDE, h.ODNCLE, a.NUMERO_BL,
        CASE WHEN g.HDEXAA IS NULL THEN 0 ELSE g.HDEXAA * 10000 + g.HDEXMM * 100 + g.HDEXJJ END,
        a.BL_RETOUR, a.PALETTE_GROUP, a.DATE_ENT_STOCK, a.DATE_SOR_STOCK, a.SSCC_RETOUR, a.CDT_FINAL, a.SSCC_ORIGINE
        """;

    protected const string JointuresUnite = """
        {b}.PROD_ENTITE a
        LEFT OUTER JOIN {b}.SPF010 b ON a.SOCIETE = b.RSOC AND a.ARTICLE = b.AARTIC AND a.INDICE = b.AINDIC
        LEFT OUTER JOIN {b}.AB001 c ON a.SOCIETE = c.RSOC AND a.NUMERO_OF = c.RDOSS AND a.CLE_OF = c.CCDCLE
        LEFT OUTER JOIN {b}.AA0003 d ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
        LEFT OUTER JOIN {b}.B100F e ON a.SOCIETE = e.RSOC AND a.DEPOT = e.RDEP
        LEFT OUTER JOIN {b}.PROD_COLISAGE f ON a.SOCIETE = f.SOCIETE AND a.NUMERO_COLISAGE = f.NUMERO_COLISAGE AND a.NUMERO_OPR = f.NUMERO_OPR
        LEFT OUTER JOIN {b}.EXP009 g ON a.SOCIETE = g.RSOC AND a.NUMERO_BL = g.HNOBL
        LEFT OUTER JOIN {b}.OPR015 h ON a.SOCIETE = h.RSOC AND a.NUMERO_OPR = h.ODNUM AND a.NUMERO_LIGNE_OPR = h.ODNLIG
        """;

    protected static UniteAtelier LireUnite(Lecteur rd) => new(
        Sscc: rd.Texte(0), Statut: rd.Texte(1), RefImprime: rd.Texte(2), Designation: rd.Texte(3), Article: rd.Texte(4),
        Indice: rd.Texte(5), Client: rd.Texte(6), NumeroOf: rd.Entier(7), CleOf: rd.Texte(8),
        DesignationDossier1: rd.Texte(9), DesignationDossier2: rd.Texte(10), Quantite: rd.Nombre(11),
        DateFabrication: rd.Date(12), Depot: rd.Entier(13), NomDepot: rd.Texte(14), Emplacement: rd.Texte(15),
        OperateurFabrication: rd.Texte(16), OperateurMiseEnStock: rd.Texte(17), OperateurPrepa: rd.Texte(18),
        NumeroColisage: rd.Entier(19), OperateurColisage: rd.Texte(20), NumeroOpr: rd.Entier(21),
        NumeroCommande: rd.Entier(22), CleCommande: rd.Texte(23), NumeroBl: rd.Entier(24), DateBl: rd.Date(25),
        BlRetour: rd.Texte(26), PaletteGroupee: rd.Texte(27), DateEntreeStockLog: rd.Date(28),
        DateSortieStockLog: rd.Date(29), SsccRetour: rd.Texte(30), ConditionnementFinal: rd.Texte(31),
        SsccOrigine: rd.Texte(32));

    // Ordre SQL sans résultat (appel d'un programme IBM i par QSYS2.QCMDEXC…)
    protected async Task<int> ExecuterAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql.Replace("{b}", Bib);
        foreach (var v in valeurs) cmd.Parameters.Valeur(v is string t && t == "" ? " " : v);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
