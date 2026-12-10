using System.Data.Odbc;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Déclaration de fabrication de StocksArticles (lot SA2) : lecture des unités scannées (controleSSCC, type MES). L'écriture
// (genereSortieFab) est commune avec PPG : AtelierDb2.DeclarerFabricationAsync (socle).
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    // Unités scannées, quel que soit leur statut (le service refuse celles qui ne sont pas déclarées) ; absentes : non lues
    public async Task<List<UniteAtelier>> UnitesDeclarationAsync(OdbcConnection cnx, int societe, IReadOnlyList<string> sscc,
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
}
