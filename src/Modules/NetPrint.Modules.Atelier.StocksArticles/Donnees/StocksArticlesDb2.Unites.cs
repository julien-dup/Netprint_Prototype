using System.Data.Odbc;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Lectures des unités de StocksArticles pour les contrôles de controleSSCC (déclaration, lot SA2 ; mises en stock et transferts,
// lot SA3). Les écritures sont dans le socle (AtelierDb2.DeclarerFabricationAsync, RangerAsync) ou dans .Mouvements.
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    // Unités scannées, quel que soit leur statut (le service applique les règles du type) ; absentes : non lues
    public async Task<List<UniteAtelier>> UnitesAsync(OdbcConnection cnx, int societe, IReadOnlyList<string> sscc,
        CancellationToken ct)
    {
        var unites = new List<UniteAtelier>();
        if (sscc.Count == 0) return unites;
        object?[] valeurs = [societe, .. sscc];
        await using var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresUnite}
            WHERE a.SOCIETE = ? AND a.NUMERO_SSCC IN ({Marques(sscc.Count)})
            """, ct, valeurs);
        while (await rd.ReadAsync(ct)) unites.Add(LireUnite(rd));
        return unites;
    }

    // Unités en stock d'un emplacement exact (fonction 6), hors statuts 0, 5, 6, 7, par article et SSCC ; au plus « maximum »
    // unités, plus une pour savoir si la liste est coupée. Le PHP (getUnitesEmplacements) prenait les emplacements qui
    // commencent par la saisie.
    public async Task<List<UniteAtelier>> UnitesEmplacementExactAsync(OdbcConnection cnx, int societe, string emplacement, int maximum,
        CancellationToken ct)
    {
        var unites = new List<UniteAtelier>();
        await using var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresUnite}
            WHERE a.SOCIETE = ? AND a.EMPLACEMENT = ? AND a.STATUT NOT IN ({StatutsHorsStock})
            ORDER BY a.ARTICLE, a.NUMERO_SSCC
            FETCH FIRST {maximum + 1} ROWS ONLY
            """, ct, societe, emplacement);
        while (await rd.ReadAsync(ct)) unites.Add(LireUnite(rd));
        return unites;
    }
}
