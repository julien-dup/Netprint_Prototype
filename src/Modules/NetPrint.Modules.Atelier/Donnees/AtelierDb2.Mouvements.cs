using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Donnees;

// =====================================================================
// Mouvements d'unités communs aux versions (lot T3 de PPG, remontés au socle au lot SA3), repris du PHP rest_netprint :
//   - rangement (GRAStockageKimmel de GRAPPG, genereTransfertEmplacement d'ArticlesController : mêmes écritures) : A900F « TE »,
//     PROD_ENTITE (emplacement, statut 2, OPR détaché), OPR015.ODQPREP si l'unité était en prépa ;
//   - aides des familles : transaction, unités relues et verrouillées, A900F, A700F de transfert de dépôt, famille de l'article ;
//   - après la validation : STOREVNAV de chaque dépôt et article touchés (avertissement s'il échoue).
// Tables journalisées : PROD_ENTITE, A900F, A700F (scripts des lots SF), OPR015 (écrite en transaction par la logistique).
// =====================================================================

// Unité relue pour une écriture (verrouillée)
internal sealed record UniteMouvement(
    string Sscc, string Statut, int Depot, string Emplacement, string Article, string Indice, int NumeroOf, string CleOf,
    decimal Quantite, int NumeroOpr, int LigneOpr, string PaletteGroupee = "")
{
    public bool EstPaletteGroupee => Sscc.StartsWith('G');
    public string Lot => ReglesDeclaration.Lot(NumeroOf, CleOf);
}

// Rangement : unités (et unités des palettes « G » listées si AvecGroupage) vers un emplacement
internal sealed record RangementAEcrire(
    int Societe, string Operateur, string TypeStock, IReadOnlyList<string> Sscc, string Emplacement, bool AvecGroupage);

// Écriture faite : nombre d'unités ou quantité, palettes « P » créées, recalculs de stock à lancer (type de stock, dépôt,
// article, indice)
internal sealed record MouvementEcrit(
    int Unites, decimal Quantite, IReadOnlyList<string> PalettesCreees,
    IReadOnlyList<(string TypeStock, int Depot, string Article, string Indice)> Stocks);

internal partial class AtelierDb2
{
    // Rangement (GRAStockageKimmel / genereTransfertEmplacement) : par unité, A900F « TE » (pas pour une palette « G ») ; unité
    // en prépa : quantité préparée de la ligne d'OPR diminuée (OPR015.ODQPREP) ; PROD_ENTITE : emplacement, statut 2, OPR
    // détaché, opérateur de mise en stock
    public async Task<MouvementEcrit> RangerAsync(OdbcConnection cnx, RangementAEcrire r, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesMouvementAsync(cnx, tx, r.Societe, r.Sscc, r.AvecGroupage, ct);
            ExigerToutes(unites, r.Sscc);
            var maintenant = DateTime.Now;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                if (!u.EstPaletteGroupee)
                {
                    await InsererA900Async(cnx, tx, r.Societe, maintenant, r.TypeStock, u.Depot, u.Lot, u.Emplacement, r.Emplacement,
                        u.Article, u.Indice, u.Quantite, u.Sscc, ct);
                    stocks.Add((r.TypeStock, u.Depot, u.Article, u.Indice));
                }
                if (u.Statut == "3" && u.NumeroOpr != 0)
                    await Executer(cnx, tx, """
                        UPDATE {b}.OPR015 SET ODQPREP = MAX(0, ODQPREP - ?) WHERE RSOC = ? AND ODNUM = ? AND ODNLIG = ?
                        """, ct, u.Quantite, r.Societe, u.NumeroOpr, u.LigneOpr);
                await Executer(cnx, tx, """
                    UPDATE {b}.PROD_ENTITE SET EMPLACEMENT = ?, STATUT = '2', NUMERO_OPR = 0, NUMERO_LIGNE_OPR = 0,
                        OPERATEUR_SORTIE_STOCK = ' ', OPERATEUR_MISE_EN_STOCK = ?
                    WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                    """, ct, r.Emplacement, r.Operateur, r.Societe, u.Sscc);
            }
            return new MouvementEcrit(unites.Count(u => !u.EstPaletteGroupee), unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    // Recalcul du stock (STOREVNAV) de chaque stock touché, hors transaction (n'annule rien) ; rend les avertissements
    public async Task<List<string>> RecalculerStocksAsync(OdbcConnection cnx, int societe, MouvementEcrit m)
    {
        var avertissements = new List<string>();
        foreach (var (typeStock, depot, article, indice) in m.Stocks)
        {
            var parametre = $"{societe:0000}{typeStock,-2}{depot:000}{article,-15}{indice,-2}".PadRight(256);
            try
            {
                await Executer(cnx, null, "CALL QSYS2.QCMDEXC(?)", CancellationToken.None,
                    $"CALL PGM({BibliothequePgm}/STOREVNAV) PARM('{parametre.Replace("'", "''")}')");
            }
            catch (OdbcException ex)
            {
                Journal.LogWarning(ex,
                    "Atelier : STOREVNAV non exécuté (société {Societe}, dépôt {Depot}, article {Article})", societe, depot, article);
                avertissements.Add($"Recalcul du stock non fait pour l'article {article} (dépôt {depot}) : il se fera au prochain passage.");
            }
        }
        return avertissements;
    }

    // ---------- Aides des familles ----------

    protected async Task<T> TransactionAsync<T>(OdbcConnection cnx, Func<OdbcTransaction, Task<T>> traitement, CancellationToken ct)
    {
        await using var tx = cnx.BeginTransaction();
        try
        {
            var resultat = await traitement(tx);
            await tx.CommitAsync(ct);
            return resultat;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // Unités relues et verrouillées (et, si demandé, les unités des palettes « G » listées)
    protected async Task<List<UniteMouvement>> UnitesMouvementAsync(OdbcConnection cnx, OdbcTransaction tx, int societe,
        IReadOnlyList<string> sscc, bool avecGroupage, CancellationToken ct)
    {
        var marques = Marques(sscc.Count);
        var filtre = avecGroupage ? $"(NUMERO_SSCC IN ({marques}) OR PALETTE_GROUP IN ({marques}))" : $"NUMERO_SSCC IN ({marques})";
        object?[] valeurs = avecGroupage ? [societe, .. sscc, .. sscc] : [societe, .. sscc];
        var unites = new List<UniteMouvement>();
        await using var rd = await Lire(cnx, tx, $"""
            SELECT NUMERO_SSCC, STATUT, DEPOT, EMPLACEMENT, ARTICLE, INDICE, NUMERO_OF, CLE_OF, QUANTITE_EX, NUMERO_OPR, NUMERO_LIGNE_OPR,
                   PALETTE_GROUP
            FROM {"{b}"}.PROD_ENTITE WHERE SOCIETE = ? AND {filtre}
            WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, valeurs);
        while (await rd.ReadAsync(ct))
            unites.Add(new UniteMouvement(rd.Texte(0).Trim(), rd.Texte(1).Trim(), rd.Entier(2), rd.Texte(3).Trim(), rd.Texte(4).Trim(),
                rd.Texte(5).Trim(), rd.Entier(6), rd.Texte(7), rd.Nombre(8), rd.Entier(9), rd.Entier(10), rd.Texte(11).Trim()));
        unites.Sort((a, b) => string.CompareOrdinal(a.Sscc, b.Sscc));
        return unites;
    }

    protected static void ExigerToutes(List<UniteMouvement> unites, IReadOnlyList<string> sscc)
    {
        var lues = unites.Select(u => u.Sscc).ToHashSet(StringComparer.Ordinal);
        if (sscc.FirstOrDefault(s => !lues.Contains(s)) is { } absente)
            throw new RefusAtelierException($"L'unité {absente} n'existe pas.", absente);
    }

    protected async Task<(string Famille, string SousFamille)> FamilleAsync(OdbcConnection cnx, OdbcTransaction tx, int societe,
        string article, string indice, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, "SELECT AFAM, ASFAM FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            ct, societe, article, indice);
        return await rd.ReadAsync(ct) ? (rd.Texte(0), rd.Texte(1)) : ("", "");
    }

    // Transfert d'emplacement (A900F), colonnes nommées (le PHP insère par position)
    protected Task<int> InsererA900Async(OdbcConnection cnx, OdbcTransaction tx, int societe, DateTime date, string typeStock, int depot,
        string lot, string origine, string destination, string article, string indice, decimal quantite, string observation,
        CancellationToken ct, string code = "TE") =>
        Executer(cnx, tx, """
            INSERT INTO {b}.A900F (RSOC, TEAA, TEMM, TEJJ, TETSTO, TEDEP, TECMVT, TELOT, TEEMPO, TEEMPD, TEREF, TEIND, TEQTUS, TEUS,
                TEPRO, TEOBS)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'UN', ?, ?)
            """, ct, societe, date.Year, date.Month, date.Day, typeStock, depot, code, lot, origine, destination, article, indice, quantite,
            ProgrammeTablette, observation);

    // Transfert de dépôt (A700F) : sortie du dépôt d'origine, entrée au dépôt de destination (dépôt de contrepartie MVDEPX) ;
    // emplacement de l'entrée : celui de la sortie (PPG) ou l'emplacement de destination (genereTransfertDepot de StocksArticles)
    protected async Task InsererTransfertA700Async(OdbcConnection cnx, OdbcTransaction tx, int societe, DateTime date, string typeStock,
        string code, int origine, int destination, string article, string indice, string famille, string sousFamille, decimal quantite,
        string emplacement, string lot, string observation, CancellationToken ct, string? emplacementEntree = null)
    {
        var dateSaisie = ReglesDeclaration.Aaaammjj(DateOnly.FromDateTime(date));
        var chrono = date.Hour * 100 + date.Minute;
        foreach (var (sens, depot, contrepartie, empl) in new[]
                 { ("S", origine, destination, emplacement), ("E", destination, origine, emplacementEntree ?? emplacement) })
            await Executer(cnx, tx, """
                INSERT INTO {b}.A700F (RSOC, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVREF, MVFAM, MVSFAM, MVQTUS, MVUS, MVPRO,
                    MVEMP, MVLOT, MVDEPX, MVOBS, MVIND, MVLOTX, MVDATS, MVCHRO)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'UN', ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """, ct, societe, date.Year, date.Month, date.Day, typeStock, depot, code, sens, article, famille, sousFamille, quantite,
                ProgrammeTablette, empl, lot, contrepartie, Tronquer(observation, 25), indice, lot, dateSaisie, chrono);
    }
}
