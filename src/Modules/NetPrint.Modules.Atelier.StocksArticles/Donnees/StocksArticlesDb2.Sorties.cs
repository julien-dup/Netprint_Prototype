using System.Data.Odbc;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Sortie destruction de StocksArticles (lot SA6) : genereSortie d'ArticlesController, en UNE transaction (le PHP n'en a pas),
// unités relues et verrouillées (statuts 1 à 4 à l'écriture, socle). Par unité : A700F S (dépôt, emplacement et lot de l'unité,
// code sortie simple ou destruction, n° de bon, SSCC en observation) ; SYN100 « SQ » si l'OF est synchronisé ; PROD_ENTITE
// statut 6. Après : STOREVNAV (socle). Tables journalisées : A700F, SYN100, PROD_ENTITE.
// =====================================================================
internal sealed record SortieAEcrire(int Societe, string TypeStock, string CodeMouvement, string Bon, IReadOnlyList<string> Sscc);

internal sealed partial class StocksArticlesDb2
{
    public async Task<MouvementEcrit> SortirAsync(OdbcConnection cnx, SortieAEcrire s, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesMouvementAsync(cnx, tx, s.Societe, s.Sscc, false, ct);
            ExigerToutes(unites, s.Sscc);
            var maintenant = DateTime.Now;
            var jour = ReglesDeclaration.Aaaammjj(DateOnly.FromDateTime(maintenant));
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                var (famille, sousFamille) = await FamilleAsync(cnx, tx, s.Societe, u.Article, u.Indice, ct);
                await Executer(cnx, tx, """
                    INSERT INTO {b}.A700F (RSOC, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVREF, MVFAM, MVSFAM, MVQTUS, MVUS,
                        MVPRO, MVEMP, MVLOT, MVOBS, MVIND, MVBON, MVDATS, MVCHRO)
                    VALUES (?, ?, ?, ?, ?, ?, ?, 'S', ?, ?, ?, ?, 'UN', ?, ?, ?, ?, ?, ?, ?, ?)
                    """, ct, s.Societe, maintenant.Year, maintenant.Month, maintenant.Day, s.TypeStock, u.Depot, s.CodeMouvement, u.Article,
                    famille, sousFamille, u.Quantite, ProgrammeTablette, u.Emplacement, u.Lot, Tronquer(u.Sscc, 25), u.Indice, s.Bon, jour,
                    maintenant.Hour * 100 + maintenant.Minute);
                if (await OfSynchroniseAsync(cnx, tx, s.Societe, u.NumeroOf, u.CleOf, ct))
                    await Executer(cnx, tx, """
                        INSERT INTO {b}.SYN100 (HTSOC, HTDOSS, HTDCLE, HTDATE, HTHEUR, HTSTAT, HTNBL, HTACT, HTART, HTIND, HTQTET, HTDEPO, HTDEPD)
                        VALUES (?, ?, ?, ?, CURRENT_TIMESTAMP, ' ', 0, 'SQ', ?, ?, ?, ?, 0)
                        """, ct, s.Societe, u.NumeroOf, u.CleOf, jour, u.Article, u.Indice, u.Quantite, u.Depot);
                await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET STATUT = '6' WHERE SOCIETE = ? AND NUMERO_SSCC = ?", ct, s.Societe, u.Sscc);
                stocks.Add((s.TypeStock, u.Depot, u.Article, u.Indice));
            }
            return new MouvementEcrit(unites.Count, unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);
}
