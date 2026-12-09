using System.Data.Odbc;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Kimmel (lot T4), repris du PHP rest_netprint (ArticlesControllerGRAPPG) :
//   - emplacements de transit (GRAEmplacementsTransit : STO050.ESOPT2 = O) ;
//   - envoi (GRAGenereTransit) : unités (et unités des palettes « G ») déplacées dans l'emplacement de transit : A900F « TE »
//     (unités, si l'emplacement change), PROD_ENTITE (emplacement, opérateur de mise en stock), statut inchangé ;
//   - réception (GRAGenereReceptionKimmel) : unités passées au dépôt de réception payé (dépôt Kimmel facturé, B100F.DFACTUR = O)
//     ou non payé : A700F « TK » S / E (unités), PROD_ENTITE (dépôt, statut 2, opérateur de mise en stock) ; l'emplacement
//     reste celui de transit (comme le PHP).
// Une transaction par opération (le PHP n'en a pas), unités relues et verrouillées ; STOREVNAV après la validation.
// =====================================================================

internal sealed record EnvoiAEcrire(int Societe, string Operateur, string TypeStock, IReadOnlyList<string> Sscc, string Emplacement);

internal sealed record ReceptionAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, IReadOnlyList<string> Sscc, int DepotPaye, int DepotNonPaye);

internal sealed partial class ProduitsFinisDb2
{
    public async Task<List<EmplacementAtelier>> EmplacementsTransitAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var liste = new List<EmplacementAtelier>();
        await using var rd = await Lire(cnx, """
            SELECT b.ESEMP, b.ESLIB, b.ESDEP, COALESCE(c.PSEMP1, 0), COALESCE(c.PSEMP2, 0), COALESCE(c.PSEMP3, 0)
            FROM {b}.STO050 b LEFT OUTER JOIN {b}.STO005 c ON b.RSOC = c.RSOC
            WHERE b.RSOC = ? AND b.ESOPT2 = 'O'
            ORDER BY b.ESEMP
            """, ct, societe);
        while (await rd.ReadAsync(ct))
        {
            var code = rd.Texte(0).Trim();
            liste.Add(new EmplacementAtelier(code, rd.Texte(1).Trim(), rd.Entier(2),
                ReglesConsultationCommunes.FormaterEmplacement(code, rd.Entier(3), rd.Entier(4), rd.Entier(5)), Transit: true));
        }
        return liste;
    }

    public async Task<MouvementEcrit> EnvoyerKimmelAsync(OdbcConnection cnx, EnvoiAEcrire e, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesMouvementAsync(cnx, tx, e.Societe, e.Sscc, true, ct);
            ExigerToutes(unites, e.Sscc);
            var maintenant = DateTime.Now;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                if (!u.EstPaletteGroupee && u.Emplacement != e.Emplacement)
                {
                    await InsererA900Async(cnx, tx, e.Societe, maintenant, e.TypeStock, u.Depot, u.Lot, u.Emplacement, e.Emplacement,
                        u.Article, u.Indice, u.Quantite, u.Sscc, ct);
                    stocks.Add((e.TypeStock, u.Depot, u.Article, u.Indice));
                }
                await Executer(cnx, tx, """
                    UPDATE {b}.PROD_ENTITE SET EMPLACEMENT = ?, OPERATEUR_SORTIE_STOCK = ' ', OPERATEUR_MISE_EN_STOCK = ?
                    WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                    """, ct, e.Emplacement, e.Operateur, e.Societe, u.Sscc);
            }
            return new MouvementEcrit(unites.Count(u => !u.EstPaletteGroupee), unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    public async Task<MouvementEcrit> RecevoirKimmelAsync(OdbcConnection cnx, ReceptionAEcrire r, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesMouvementAsync(cnx, tx, r.Societe, r.Sscc, true, ct);
            ExigerToutes(unites, r.Sscc);
            var maintenant = DateTime.Now;
            var factures = new Dictionary<int, bool>();
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                if (!factures.TryGetValue(u.Depot, out var facture))
                {
                    await using (var rd = await Lire(cnx, tx, "SELECT DFACTUR FROM {b}.B100F WHERE RSOC = ? AND RDEP = ?", ct, r.Societe, u.Depot))
                        facture = await rd.ReadAsync(ct) && rd.Texte(0).Trim() == "O";
                    factures[u.Depot] = facture;
                }
                var destination = ReglesMouvements.DepotReception(facture, r.DepotPaye, r.DepotNonPaye);
                if (destination <= 0)
                    throw new RefusAtelierException(
                        $"Dépôt de réception {(facture ? "payé" : "non payé")} non paramétré (paramètre {ParametresAtelier.Domaine} / "
                        + $"{(facture ? ParametresAtelier.DepotReceptionPaye : ParametresAtelier.DepotReceptionNonPaye)}).");
                if (!u.EstPaletteGroupee)
                {
                    var (famille, sousFamille) = await FamilleAsync(cnx, tx, r.Societe, u.Article, u.Indice, ct);
                    await InsererTransfertA700Async(cnx, tx, r.Societe, maintenant, r.TypeStock, r.CodeMouvement, u.Depot, destination,
                        u.Article, u.Indice, famille, sousFamille, u.Quantite, u.Emplacement, u.Lot, u.Sscc, ct);
                    stocks.Add((r.TypeStock, u.Depot, u.Article, u.Indice));
                    stocks.Add((r.TypeStock, destination, u.Article, u.Indice));
                }
                await Executer(cnx, tx, """
                    UPDATE {b}.PROD_ENTITE SET DEPOT = ?, STATUT = '2', OPERATEUR_MISE_EN_STOCK = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                    """, ct, destination, r.Operateur, r.Societe, u.Sscc);
            }
            return new MouvementEcrit(unites.Count(u => !u.EstPaletteGroupee), unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);
}
