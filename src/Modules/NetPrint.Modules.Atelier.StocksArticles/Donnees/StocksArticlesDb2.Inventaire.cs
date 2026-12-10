using System.Data.Odbc;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Inventaire SSCC de StocksArticles (lot SA6) : inventaireSSCC (STOS10E) et pointeSSCC (STOS20) d'ArticlesController. Le
// pointage s'écrit en UNE transaction (STOS20 journalisée : db/db2/20261210-1000_journalisation_stos20.sql) ; aucun mouvement
// de stock (l'inventaire est traité ailleurs).
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    // Inventaire en cours (STOS10E.ETAT = E)
    public async Task<bool> InventaireEnCoursAsync(OdbcConnection cnx, int societe, int inventaire, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT 1 FROM {b}.STOS10E WHERE SOCIETE = ? AND INVENTAIRE = ? AND ETAT = 'E' FETCH FIRST 1 ROW ONLY",
            ct, societe, inventaire);
        return await rd.ReadAsync(ct);
    }

    // SSCC pointés (STOS20 : à supprimer « N », quantité pointée 0) ; refus si l'un l'est déjà sur l'inventaire
    public async Task<int> PointerAsync(OdbcConnection cnx, int societe, int inventaire, string emplacement, IReadOnlyList<string> sscc,
        CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            object?[] valeurs = [societe, inventaire, .. sscc];
            await using (var rd = await Lire(cnx, tx, $"""
                             SELECT SSCC, EMPLACEMENT FROM {"{b}"}.STOS20
                             WHERE SOCIETE = ? AND INVENTAIRE = ? AND SSCC IN ({Marques(sscc.Count)})
                             """, ct, valeurs))
                if (await rd.ReadAsync(ct))
                    throw new RefusAtelierException($"Le SSCC {rd.Texte(0).Trim()} est déjà pointé sur cet inventaire (emplacement {rd.Texte(1).Trim()}).",
                        rd.Texte(0).Trim());
            foreach (var s in sscc)
                await Executer(cnx, tx, """
                    INSERT INTO {b}.STOS20 (SOCIETE, INVENTAIRE, EMPLACEMENT, SSCC, A_SUPRIMER, QUANTITE_POINTEE) VALUES (?, ?, ?, ?, 'N', 0)
                    """, ct, societe, inventaire, emplacement, s);
            return sscc.Count;
        }, ct);
}
