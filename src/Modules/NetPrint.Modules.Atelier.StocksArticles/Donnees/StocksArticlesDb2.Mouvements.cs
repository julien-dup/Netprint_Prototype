using System.Data.Odbc;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Transfert de dépôt de StocksArticles (lot SA3, fonctions 4 et 5) : genereTransfertDepot d'ArticlesController, en UNE
// transaction (le PHP n'en a pas), unités relues et verrouillées. Par unité :
//   - dépôt différent de la destination : A700F « MVTTRANSFERT » S (dépôt et emplacement d'origine) / E (destination,
//     emplacement de destination), SSCC en observation ; SYN100 « TD » si l'OF est synchronisé (AB001.CCOP11 = O) ;
//   - même dépôt : A900F « TE » (changement d'emplacement seul) ;
//   - PROD_ENTITE : dépôt, emplacement, statut 2, opérateur de mise en stock.
// Après la validation : STOREVNAV des deux dépôts (socle). Différent du transfert de PPG (APGenereTransfertDepotDetail :
// emplacement par défaut du dépôt, dépôt global) : reste dans la famille, avec les aides du socle.
// Tables journalisées : PROD_ENTITE, A900F, A700F, SYN100 (scripts des lots SF et T1).
// =====================================================================

internal sealed record TransfertStocksAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, IReadOnlyList<string> Sscc, int Depot, string Emplacement);

internal sealed partial class StocksArticlesDb2
{
    public async Task<MouvementEcrit> TransfererDepotAsync(OdbcConnection cnx, TransfertStocksAEcrire t, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesMouvementAsync(cnx, tx, t.Societe, t.Sscc, false, ct);
            ExigerToutes(unites, t.Sscc);
            var maintenant = DateTime.Now;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                if (ReglesMouvementsStocks.TransfertDeDepot(u.Depot, t.Depot))
                {
                    var (famille, sousFamille) = await FamilleAsync(cnx, tx, t.Societe, u.Article, u.Indice, ct);
                    await InsererTransfertA700Async(cnx, tx, t.Societe, maintenant, t.TypeStock, t.CodeMouvement, u.Depot, t.Depot,
                        u.Article, u.Indice, famille, sousFamille, u.Quantite, u.Emplacement, u.Lot, u.Sscc, ct, t.Emplacement);
                    if (await OfSynchroniseAsync(cnx, tx, t.Societe, u.NumeroOf, u.CleOf, ct))
                        await Executer(cnx, tx, """
                            INSERT INTO {b}.SYN100 (HTSOC, HTDOSS, HTDCLE, HTDATE, HTHEUR, HTSTAT, HTNBL, HTACT, HTART, HTIND, HTQTET,
                                HTDEPO, HTDEPD)
                            VALUES (?, ?, ?, ?, CURRENT_TIMESTAMP, ' ', 0, 'TD', ?, ?, ?, ?, ?)
                            """, ct, t.Societe, u.NumeroOf, u.CleOf, ReglesDeclaration.Aaaammjj(DateOnly.FromDateTime(maintenant)),
                            u.Article, u.Indice, u.Quantite, u.Depot, t.Depot);
                }
                else
                    await InsererA900Async(cnx, tx, t.Societe, maintenant, t.TypeStock, u.Depot, u.Lot, u.Emplacement, t.Emplacement,
                        u.Article, u.Indice, u.Quantite, u.Sscc, ct);
                await Executer(cnx, tx, """
                    UPDATE {b}.PROD_ENTITE SET DEPOT = ?, EMPLACEMENT = ?, STATUT = '2', OPERATEUR_MISE_EN_STOCK = ?
                    WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                    """, ct, t.Depot, t.Emplacement, t.Operateur, t.Societe, u.Sscc);
                stocks.Add((t.TypeStock, u.Depot, u.Article, u.Indice));
                stocks.Add((t.TypeStock, t.Depot, u.Article, u.Indice));
            }
            return new MouvementEcrit(unites.Count, unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    // OF synchronisé avec l'extérieur (AB001.CCOP11 = O) : ses mouvements vont dans SYN100
    private async Task<bool> OfSynchroniseAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int numero, string cle,
        CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, "SELECT CCOP11 FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
            ct, societe, numero, cle);
        return await rd.ReadAsync(ct) && rd.Texte(0).Trim() == "O";
    }
}
