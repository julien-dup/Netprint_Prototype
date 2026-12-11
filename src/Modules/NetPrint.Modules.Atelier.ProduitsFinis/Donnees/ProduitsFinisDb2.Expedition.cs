using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Expédition (lot T6), repris du PHP rest_netprint (ArticlesControllerGRAPPG) : pré-BL (PPGpreBL), pointage et dépointage
// (preBLPointePalette, preBLDepointePalette), picking (PPGpreBLPalettePicking), chargement (preBLExpediePalette), fiche
// d'expédition (editeFicheExpedition : DOS156NAV ; DOS157NAV pour GRAPHIDECOR).
// Palettes prévues : EXP517 (DNBL, DNUM, DNLIG, DPSSCC, DPQTEP, DPPICK, DPOBS) ; en-tête EXP509 (HENBL : « E » en cours de
// préparation, « O » livré). Transferts d'emplacement A900F au code MVTPREPA (« TP ») ; une transaction par opération, unités
// relues et verrouillées ; STOREVNAV et étiquettes après la validation.
// =====================================================================

// Ligne prévue au pré-BL (EXP517)
internal sealed record LignePrevue(string Sscc, decimal Quantite, bool Picking, int Element, int Ligne517);

internal sealed record PointageAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, int PreBl, string Palette, string EmplacementPreBl);

internal sealed record PickingAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, int PreBl, string Sscc, decimal Quantite, int Element,
    int Ligne517, string EmplacementPreBl);

internal sealed record ChargementAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, int PreBl, IReadOnlyList<string> Sscc,
    string EmplacementPreBl, string EmplacementPrepa);

internal sealed partial class ProduitsFinisDb2
{
    // Palettes prévues au pré-BL, tous dépôts (PPGpreBL), en stock (quantité > 0), pré-BL non livré ; null si aucune.
    // GRAPHIDECOR (preBL) : seulement celles des dépôts de la tablette (ReglesExpedition.DansDepotsTablette)
    public async Task<PreBl?> PreBlAsync(OdbcConnection cnx, int societe, int numero, (int NonPaye, int Paye)? depotsTablette,
        CancellationToken ct)
    {
        var palettes = new List<PalettePreBl>();
        string dateDepart = "", client = "";
        var nombre = 0;
        await using (var rd = await Lire(cnx, """
                         SELECT c.HNPALT, c.HDEXAA * 10000 + c.HDEXMM * 100 + c.HDEXJJ, a.DPSSCC, b.STATUT, a.DPQTEP, a.DPPICK, b.EMPLACEMENT,
                                b.DEPOT, b.NUMERO_OF, b.CLE_OF, b.ARTICLE, b.INDICE, COALESCE(art.ARFIMP, ''), b.PALETTE_GROUP,
                                COALESCE(cli.CMODIR, ''), a.DNUM, a.DNLIG, DIGITS(d.HNODOS) CONCAT d.HCLEF, d.HNUMLC, COALESCE(c.HSTOCKP, '')
                         FROM {b}.EXP517 a
                         JOIN {b}.PROD_ENTITE b ON a.RSOC = b.SOCIETE AND a.DPSSCC = b.NUMERO_SSCC
                         LEFT OUTER JOIN {b}.SPF010 art ON b.SOCIETE = art.RSOC AND b.ARTICLE = art.AARTIC AND b.INDICE = art.AINDIC
                         JOIN {b}.EXP509 c ON a.RSOC = c.RSOC AND a.DNBL = c.HNOBL
                         JOIN {b}.EXP510 d ON a.RSOC = d.RSOC AND a.DNBL = d.HNOBL AND a.DNUM = d.HNUM
                         LEFT OUTER JOIN {b}.AA0003 cli ON cli.RSOC = a.RSOC AND cli.RGEN = c.HGENE AND cli.RCLI = c.HCLIE
                         WHERE a.RSOC = ? AND a.DNBL = ? AND b.QUANTITE_EX > 0 AND c.HENBL <> 'O'
                         ORDER BY b.STATUT, b.EMPLACEMENT
                         """, ct, societe, numero))
        {
            while (await rd.ReadAsync(ct))
            {
                if (depotsTablette is { } t && !ReglesExpedition.DansDepotsTablette(rd.Texte(19), rd.Entier(7), t.NonPaye, t.Paye)) continue;
                if (palettes.Count == 0) (nombre, dateDepart, client) = (rd.Entier(0), rd.Date(1), rd.Texte(14).Trim());
                palettes.Add(new PalettePreBl(
                    Sscc: rd.Texte(2).Trim(), PaletteGroupee: rd.Texte(13).Trim(), Article: rd.Texte(10).Trim(), Indice: rd.Texte(11).Trim(),
                    RefImprime: rd.Texte(12).Trim(), Depot: rd.Entier(7), Emplacement: rd.Texte(6).Trim(), Quantite: rd.Nombre(4),
                    Picking: rd.Texte(5).Trim() == "O", Statut: rd.Texte(3).Trim(), Element: rd.Entier(15), Ligne517: rd.Entier(16),
                    NumeroOf: rd.Entier(8), CleOf: rd.Texte(9), Commande: rd.Texte(17).Trim(), LigneCommande: rd.Entier(18)));
            }
        }
        return palettes.Count == 0 ? null : new PreBl(numero, dateDepart, client, nombre, palettes);
    }

    // Pointage : la palette (ou les unités prévues de la palette groupée) passe dans l'emplacement du pré-BL, statut 3 ; A900F si
    // l'emplacement change ; pré-BL « en cours » (EXP509.HENBL = E)
    public async Task<MouvementEcrit> PointerPreBlAsync(OdbcConnection cnx, PointageAEcrire p, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesPreBlAsync(cnx, tx, p.Societe, p.PreBl, p.Palette, ct);
            var maintenant = DateTime.Now;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites.Where(u => u.Quantite > 0))
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                if (u.Emplacement != p.EmplacementPreBl)
                    await InsererA900Async(cnx, tx, p.Societe, maintenant, p.TypeStock, u.Depot, u.Lot, u.Emplacement, p.EmplacementPreBl,
                        u.Article, u.Indice, u.Quantite, u.Sscc, ct, p.CodeMouvement);
                await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET EMPLACEMENT = ?, STATUT = '3' WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                    ct, p.EmplacementPreBl, p.Societe, u.Sscc);
                stocks.Add((p.TypeStock, u.Depot, u.Article, u.Indice));
            }
            if (stocks.Count == 0) throw new RefusAtelierException($"La palette {p.Palette} n'est plus en stock.", p.Palette);
            await Executer(cnx, tx, "UPDATE {b}.EXP509 SET HENBL = 'E' WHERE RSOC = ? AND HNOBL = ?", ct, p.Societe, p.PreBl);
            return new MouvementEcrit(stocks.Count, unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    // Dépointage : palette de picking (SSCC d'origine) rendue à son unité d'origine (statut 6 pour elle, quantité et statut 2
    // pour l'origine, A900F, EXP517 rendu à l'origine en picking) ; palette entière : statut 2 (l'emplacement reste celui du
    // pré-BL, comme le PHP). Pré-BL plus « en cours » s'il n'a plus de palette pointée.
    public async Task<MouvementEcrit> DepointerPreBlAsync(OdbcConnection cnx, PointageAEcrire p, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesPreBlAsync(cnx, tx, p.Societe, p.PreBl, p.Palette, ct);
            var maintenant = DateTime.Now;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesMouvementsCommuns.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
                var origine = "";
                await using (var rd = await Lire(cnx, tx, "SELECT SSCC_ORIGINE FROM {b}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                                 ct, p.Societe, u.Sscc))
                    if (await rd.ReadAsync(ct)) origine = rd.Texte(0).Trim();
                if (origine == "")
                {
                    await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET STATUT = '2' WHERE SOCIETE = ? AND NUMERO_SSCC = ?", ct, p.Societe, u.Sscc);
                    continue;
                }
                var emplacementOrigine = "";
                await using (var rd = await Lire(cnx, tx, """
                                 SELECT EMPLACEMENT FROM {b}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
                                 """, ct, p.Societe, origine))
                {
                    if (!await rd.ReadAsync(ct)) throw new RefusAtelierException($"L'unité d'origine {origine} de la palette {u.Sscc} n'existe plus.", u.Sscc);
                    emplacementOrigine = rd.Texte(0).Trim();
                }
                await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = 0, STATUT = '6' WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                    ct, p.Societe, u.Sscc);
                await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = QUANTITE_EX + ?, STATUT = '2' WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                    ct, u.Quantite, p.Societe, origine);
                if (emplacementOrigine != u.Emplacement)
                    await InsererA900Async(cnx, tx, p.Societe, maintenant, p.TypeStock, u.Depot, u.Lot, u.Emplacement, emplacementOrigine,
                        u.Article, u.Indice, u.Quantite, u.Sscc, ct, p.CodeMouvement);
                await Executer(cnx, tx, """
                    UPDATE {b}.EXP517 SET DPSSCC = ?, DPPICK = 'O', DPOBS = ' ' WHERE RSOC = ? AND DNBL = ? AND DPSSCC = ?
                    """, ct, origine, p.Societe, p.PreBl, u.Sscc);
                stocks.Add((p.TypeStock, u.Depot, u.Article, u.Indice));
            }
            await Executer(cnx, tx, """
                UPDATE {b}.EXP509 SET HENBL = ' ' WHERE RSOC = ? AND HNOBL = ? AND HENBL = 'E' AND NOT EXISTS (
                    SELECT 1 FROM {b}.EXP517 a JOIN {b}.PROD_ENTITE b ON a.RSOC = b.SOCIETE AND a.DPSSCC = b.NUMERO_SSCC
                    WHERE a.RSOC = ? AND a.DNBL = ? AND b.STATUT = '3')
                """, ct, p.Societe, p.PreBl, p.Societe, p.PreBl);
            return new MouvementEcrit(unites.Count, unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    // Picking : palette « P » de la quantité prévue (statut 3, emplacement du pré-BL, SSCC d'origine), quantité retirée de l'unité,
    // A900F, ligne EXP517 portée sur la palette (plus en picking)
    public async Task<MouvementEcrit> PickingPreBlAsync(OdbcConnection cnx, PickingAEcrire p, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var prevue = (await LignesPrevuesAsync(cnx, tx, p.Societe, p.PreBl, ct))
                .FirstOrDefault(l => l.Sscc == p.Sscc && l.Element == p.Element && l.Ligne517 == p.Ligne517)
                ?? throw new RefusAtelierException($"L'unité {p.Sscc} n'est pas prévue dans le pré-BL {p.PreBl}.", p.Sscc);
            if (!prevue.Picking) throw new RefusAtelierException($"L'unité {p.Sscc} n'est pas prévue en picking dans le pré-BL {p.PreBl}.", p.Sscc);
            if (ReglesExpedition.RefusPicking(p.Quantite, prevue.Quantite) is { } refusQuantite) throw new RefusAtelierException(refusQuantite, p.Sscc);
            var u = (await UnitesMouvementAsync(cnx, tx, p.Societe, [p.Sscc], false, ct)).FirstOrDefault()
                    ?? throw new RefusAtelierException($"L'unité {p.Sscc} n'existe pas.", p.Sscc);
            if (u.Statut is not ("1" or "2" or "3")) throw new RefusAtelierException($"L'unité {p.Sscc} est épuisée.", p.Sscc);
            if (ReglesMouvements.RefusPrelevement(p.Quantite, u.Quantite) is { } refus) throw new RefusAtelierException(refus, p.Sscc);
            var palette = ReglesMouvements.SsccPalette(await NumerosAsync(cnx, tx, p.Societe, "G1", 1, ct));
            await InsererPaletteAsync(cnx, tx, p.Societe, palette, u.Article, u.Indice, u.NumeroOf, u.CleOf, p.Quantite, u.Depot,
                p.EmplacementPreBl, p.Operateur, " ", p.Sscc, " ", ct, statut: "3");
            if (u.Emplacement != p.EmplacementPreBl)
                await InsererA900Async(cnx, tx, p.Societe, DateTime.Now, p.TypeStock, u.Depot, u.Lot, u.Emplacement, p.EmplacementPreBl,
                    u.Article, u.Indice, p.Quantite, p.Sscc, ct, p.CodeMouvement);
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = QUANTITE_EX - ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                ct, p.Quantite, p.Societe, p.Sscc);
            await Executer(cnx, tx, """
                UPDATE {b}.EXP517 SET DPSSCC = ?, DPPICK = 'N', DPOBS = ?
                WHERE RSOC = ? AND DNBL = ? AND DPPICK = 'O' AND DPSSCC = ? AND DNUM = ? AND DNLIG = ?
                """, ct, palette, Tronquer($"Picking sur {p.Sscc}", 50), p.Societe, p.PreBl, p.Sscc, p.Element, p.Ligne517);
            await Executer(cnx, tx, "UPDATE {b}.EXP509 SET HENBL = 'E' WHERE RSOC = ? AND HNOBL = ?", ct, p.Societe, p.PreBl);
            return new MouvementEcrit(1, p.Quantite, [palette], [(p.TypeStock, u.Depot, u.Article, u.Indice)]);
        }, ct);

    // Chargement : palettes (et unités prévues des palettes groupées) pointées dans l'emplacement du pré-BL, pas en picking,
    // passées dans l'emplacement de prépa, statut 4 ; A900F si l'emplacement change
    public async Task<MouvementEcrit> ChargerPreBlAsync(OdbcConnection cnx, ChargementAEcrire c, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var prevues = (await LignesPrevuesAsync(cnx, tx, c.Societe, c.PreBl, ct)).ToLookup(l => l.Sscc);
            var lues = await UnitesMouvementAsync(cnx, tx, c.Societe, c.Sscc, true, ct);
            ExigerToutes(lues, c.Sscc);
            var unites = lues.Where(u => !u.EstPaletteGroupee && u.Quantite > 0 && (c.Sscc.Contains(u.Sscc) || prevues.Contains(u.Sscc))).ToList();
            var maintenant = DateTime.Now;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (ReglesExpedition.RefusChargement(u.Sscc, u.Statut, u.Emplacement, c.EmplacementPreBl, prevues[u.Sscc].ToList(), c.PreBl)
                    is { } refus)
                    throw new RefusAtelierException(refus, u.Sscc);
                if (u.Emplacement != c.EmplacementPrepa)
                    await InsererA900Async(cnx, tx, c.Societe, maintenant, c.TypeStock, u.Depot, u.Lot, u.Emplacement, c.EmplacementPrepa,
                        u.Article, u.Indice, u.Quantite, u.Sscc, ct, c.CodeMouvement);
                await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET EMPLACEMENT = ?, STATUT = '4' WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                    ct, c.EmplacementPrepa, c.Societe, u.Sscc);
                stocks.Add((c.TypeStock, u.Depot, u.Article, u.Indice));
            }
            if (unites.Count == 0) throw new RefusAtelierException("Aucune palette à charger.");
            return new MouvementEcrit(unites.Count, unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    // Fiche d'expédition : programme de la version (DOS156NAV ; DOS157NAV pour GRAPHIDECOR), paramètre société sur 4, pré-BL sur
    // 6, dépôt sur 3, profil d'impression ; false si échec
    public async Task<bool> EditerFicheExpeditionAsync(OdbcConnection cnx, int societe, int preBl, int depot, string profil,
        string programme)
    {
        var parametre = ReglesExpedition.ParametreFiche(societe, preBl, depot, profil);
        try
        {
            await Executer(cnx, null, "CALL QSYS2.QCMDEXC(?)", CancellationToken.None,
                $"CALL PGM({BibliothequePgm}/{programme}) PARM('{parametre.Replace("'", "''")}')");
            return true;
        }
        catch (OdbcException ex)
        {
            Journal.LogWarning(ex, "Atelier : {Programme} non exécuté (société {Societe}, pré-BL {PreBl})", programme, societe, preBl);
            return false;
        }
    }

    private async Task<List<LignePrevue>> LignesPrevuesAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int preBl, CancellationToken ct)
    {
        var lignes = new List<LignePrevue>();
        await using var rd = await Lire(cnx, tx, "SELECT DPSSCC, DPQTEP, DPPICK, DNUM, DNLIG FROM {b}.EXP517 WHERE RSOC = ? AND DNBL = ?",
            ct, societe, preBl);
        while (await rd.ReadAsync(ct))
            lignes.Add(new LignePrevue(rd.Texte(0).Trim(), rd.Nombre(1), rd.Texte(2).Trim() == "O", rd.Entier(3), rd.Entier(4)));
        return lignes;
    }

    // Unités d'un pointage / dépointage : la palette elle-même si elle est prévue au pré-BL (le PHP ne le vérifiait pas), ou
    // les unités prévues d'une palette groupée « G » ; refus si rien n'est prévu
    private async Task<List<UniteMouvement>> UnitesPreBlAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int preBl, string palette,
        CancellationToken ct)
    {
        var prevues = (await LignesPrevuesAsync(cnx, tx, societe, preBl, ct)).Select(l => l.Sscc).ToHashSet(StringComparer.Ordinal);
        var unites = (await UnitesMouvementAsync(cnx, tx, societe, [palette], palette.StartsWith('G'), ct))
            .Where(u => !u.EstPaletteGroupee && prevues.Contains(u.Sscc)).ToList();
        if (unites.Count == 0) throw new RefusAtelierException($"La palette {palette} n'est pas prévue dans le pré-BL {preBl}.", palette);
        return unites;
    }
}
