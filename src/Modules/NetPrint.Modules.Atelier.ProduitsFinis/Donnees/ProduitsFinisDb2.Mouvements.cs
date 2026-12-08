using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Rangement et transferts (lot T3), repris du PHP rest_netprint :
//   - lectures : emplacement (STO050 / STO005, emplacement/{code}), dépôts (B100F, APDepots, depot/{code}), articles d'un OF
//     (getofarticles), unités réservées (pré-BL EXP517, demande de déstockage EXP520 / EXP520D) ;
//   - écritures, chacune en UNE transaction (le PHP n'en a pas), unités relues et verrouillées :
//       rangement (GRAStockageKimmel, genereTransfertEmplacement) : A900F « TE », PROD_ENTITE (emplacement, statut 2) ;
//       transfert de dépôt en détail / en global (APGenereTransfertDepotDetail / Global) : A700F « TD » S / E, A900F,
//         PROD_ENTITE (unité, pseudo-unité du dépôt global, palettes « P ») ;
//       entrée simple (APGenereEntreeSimple) : A700F « ES » E valorisée, palettes « P » ou pseudo-unité, SYN100.
//   Après la validation : STOREVNAV de chaque dépôt et article touchés, étiquettes des palettes « P » (DOS158NAV).
// Tables journalisées : PROD_ENTITE, A900F, A700F (scripts des lots SF), OPR015 et AA00082 (écrites en transaction par la
// logistique).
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

internal sealed record TransfertDetailAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, IReadOnlyList<string> Sscc, int DepotOrigine,
    DepotAtelier Destination, string EmplacementDefaut);

internal sealed record TransfertGlobalAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, int NumeroOf, string CleOf, int Ligne, int DepotOrigine,
    DepotAtelier Destination, string EmplacementDefaut, decimal Quantite, IReadOnlyList<PalettesSaisies> Palettes);

internal sealed record EntreeAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, int NumeroOf, string CleOf, string Article, string Indice,
    DepotAtelier Depot, string Emplacement, decimal Quantite, IReadOnlyList<PalettesSaisies> Palettes);

// Écriture faite : nombre d'unités ou quantité, palettes « P » créées, recalculs de stock à lancer (type de stock, dépôt,
// article, indice)
internal sealed record MouvementEcrit(
    int Unites, decimal Quantite, IReadOnlyList<string> PalettesCreees,
    IReadOnlyList<(string TypeStock, int Depot, string Article, string Indice)> Stocks);

internal sealed partial class ProduitsFinisDb2
{
    // ---------- Lectures ----------

    // Emplacement (STO050) et sa mise en forme (STO005) ; null s'il n'existe pas
    public async Task<EmplacementAtelier?> EmplacementAsync(OdbcConnection cnx, int societe, string code, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, """
            SELECT b.ESEMP, b.ESLIB, b.ESDEP, COALESCE(c.PSEMP1, 0), COALESCE(c.PSEMP2, 0), COALESCE(c.PSEMP3, 0), b.ESOPT2
            FROM {b}.STO050 b LEFT OUTER JOIN {b}.STO005 c ON b.RSOC = c.RSOC
            WHERE b.RSOC = ? AND b.ESEMP = ?
            FETCH FIRST 1 ROW ONLY
            """, ct, societe, code);
        if (!await rd.ReadAsync(ct)) return null;
        var emplacement = rd.Texte(0).Trim();
        return new EmplacementAtelier(emplacement, rd.Texte(1).Trim(), rd.Entier(2),
            ReglesMouvements.FormaterEmplacement(emplacement, rd.Entier(3), rd.Entier(4), rd.Entier(5)), rd.Texte(6).Trim() == "O");
    }

    // Dépôts proposés à la tablette (B100F.DTABLET = O), par code
    public async Task<List<DepotAtelier>> DepotsAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var depots = new List<DepotAtelier>();
        await using var rd = await Lire(cnx, """
            SELECT RDEP, DLIB, DTABTYP, DEMPDFT FROM {b}.B100F WHERE RSOC = ? AND DTABLET = 'O' ORDER BY RDEP
            """, ct, societe);
        while (await rd.ReadAsync(ct))
            depots.Add(new DepotAtelier(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim() == "1", rd.Texte(3).Trim()));
        return depots;
    }

    // Un dépôt (B100F, depot/{code}) ; null s'il n'existe pas
    public async Task<DepotAtelier?> DepotAsync(OdbcConnection cnx, int societe, int depot, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT RDEP, DLIB, DTABTYP, DEMPDFT FROM {b}.B100F WHERE RSOC = ? AND RDEP = ?", ct, societe, depot);
        return await rd.ReadAsync(ct)
            ? new DepotAtelier(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim() == "1", rd.Texte(3).Trim())
            : null;
    }

    // Articles à fabriquer d'un OF (getofarticles) : non soldés d'abord, puis par article ; null si l'OF n'existe pas
    public async Task<ArticlesOf?> ArticlesOfAsync(OdbcConnection cnx, int societe, int numero, string cle, string article,
        string indice, CancellationToken ct)
    {
        var filtre = "";
        var valeurs = new List<object?> { societe, numero, cle };
        if (article != "") { filtre += " AND c.LAART = ?"; valeurs.Add(article); }
        if (indice != "") { filtre += " AND c.LAIND = ?"; valeurs.Add(indice); }
        var articles = new List<ArticleOf>();
        string client = "", designation1 = "", designation2 = "";
        await using (var rd = await Lire(cnx, """
                         SELECT TRIM(a.CCDES1), TRIM(a.CCDES2), TRIM(COALESCE(b.CNOM, '')), c.LALIG, c.LAART, c.LAIND, c.LAQTEC, c.LAQTEF,
                                c.LAQTEA, c.LASOLD, c.LADOSC, c.LACLDC, TRIM(d.ARFIMP), d.ASTK, TRIM(d.ADES), d.ANPAL * d.AEMBP
                         FROM {b}.AB001 a
                         LEFT OUTER JOIN {b}.AA0003 b ON a.RSOC = b.RSOC AND a.RGEN = b.RGEN AND a.RCLI = b.RCLI
                         JOIN {b}.AB0020 c ON a.RSOC = c.RSOC AND a.RDOSS = c.RDOSS AND a.CCDCLE = c.LADCLE
                         JOIN {b}.SPF010 d ON c.RSOC = d.RSOC AND c.LAART = d.AARTIC AND c.LAIND = d.AINDIC
                         WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                         """ + filtre + " ORDER BY c.LASOLD, c.LAART", ct, [.. valeurs]))
        {
            while (await rd.ReadAsync(ct))
            {
                if (articles.Count == 0) (designation1, designation2, client) = (rd.Texte(0), rd.Texte(1), rd.Texte(2));
                articles.Add(new ArticleOf(
                    Ligne: rd.Entier(3), Article: rd.Texte(4).Trim(), Indice: rd.Texte(5).Trim(), RefImprime: rd.Texte(12),
                    Designation: rd.Texte(14), QuantiteLancee: rd.Nombre(6), QuantiteFabriquee: rd.Nombre(7),
                    QuantiteAffectee: rd.Nombre(8), Soldee: rd.Texte(9) == "O", Commande: rd.Entier(10), CleCommande: rd.Texte(11),
                    QuantiteParPalette: rd.Nombre(15), GereEnStock: rd.Texte(13).Trim() == "O"));
            }
        }
        return articles.Count == 0 ? null : new ArticlesOf(numero, cle, client, designation1, designation2, articles);
    }

    // Première unité d'un pré-BL (EXP517) ou d'une demande de déstockage en cours (EXP520 / EXP520D) : pas transférable de
    // dépôt ; null si aucune
    public async Task<string?> PremiereUniteReserveeAsync(OdbcConnection cnx, int societe, IReadOnlyList<string> sscc, CancellationToken ct)
    {
        var marques = Marques(sscc.Count);
        await using var rd = await Lire(cnx, $"""
            SELECT DPSSCC FROM {"{b}"}.EXP517 WHERE RSOC = ? AND DPSSCC IN ({marques})
            UNION
            SELECT b1.DDSSCC FROM {"{b}"}.EXP520 a1 JOIN {"{b}"}.EXP520D b1 ON a1.RSOC = b1.RSOC AND a1.DEDEM = b1.DEDEM
            WHERE a1.RSOC = ? AND a1.DESTAT <> 'S' AND b1.DDSSCC IN ({marques})
            """, ct, [societe, .. sscc, societe, .. sscc]);
        return await rd.ReadAsync(ct) ? rd.Texte(0).Trim() : null;
    }

    // ---------- Écritures ----------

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
                if (ControlesUnites.RefusStatut(u.Sscc, u.Statut) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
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

    // Transfert de dépôt en détail : par unité, A700F « TD » S (dépôt d'origine) et E (destination) au lot de l'OF, SSCC en
    // observation ; destination en détail : l'unité change de dépôt (statut 2) ; en global : unité soldée (statut 6, quantité 0)
    // et pseudo-unité de la destination augmentée (créée au besoin), A900F vers l'emplacement par défaut du dépôt
    public async Task<MouvementEcrit> TransfererDepotDetailAsync(OdbcConnection cnx, TransfertDetailAEcrire t, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var unites = await UnitesMouvementAsync(cnx, tx, t.Societe, t.Sscc, false, ct);
            ExigerToutes(unites, t.Sscc);
            var maintenant = DateTime.Now;
            var destination = t.Destination.Code;
            var stocks = new List<(string, int, string, string)>();
            foreach (var u in unites)
            {
                if (u.Statut is not ("1" or "2" or "3")) throw new RefusAtelierException($"L'unité {u.Sscc} est expédiée ou détruite.", u.Sscc);
                if (u.Quantite <= 0) throw new RefusAtelierException($"L'unité {u.Sscc} n'est plus en stock.", u.Sscc);
                if (u.Depot != t.DepotOrigine) throw new RefusAtelierException($"L'unité {u.Sscc} n'est pas dans le dépôt d'origine.", u.Sscc);
                var (famille, sousFamille) = await FamilleAsync(cnx, tx, t.Societe, u.Article, u.Indice, ct);
                await InsererTransfertA700Async(cnx, tx, t.Societe, maintenant, t.TypeStock, t.CodeMouvement, u.Depot, destination,
                    u.Article, u.Indice, famille, sousFamille, u.Quantite, u.Emplacement, u.Lot, u.Sscc, ct);
                if (t.Destination.Detail)
                    await Executer(cnx, tx, """
                        UPDATE {b}.PROD_ENTITE SET DEPOT = ?, STATUT = '2', OPERATEUR_MISE_EN_STOCK = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                        """, ct, destination, t.Operateur, t.Societe, u.Sscc);
                else
                {
                    await Executer(cnx, tx, """
                        UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = 0, STATUT = '6', OPERATEUR_MISE_EN_STOCK = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                        """, ct, t.Operateur, t.Societe, u.Sscc);
                    await AjouterGlobalAsync(cnx, tx, t.Societe, destination, u.Article, u.Indice, u.NumeroOf, u.CleOf, u.Quantite,
                        t.EmplacementDefaut, ct);
                    if (t.EmplacementDefaut != "" && t.EmplacementDefaut != u.Emplacement)
                        await InsererA900Async(cnx, tx, t.Societe, maintenant, t.TypeStock, destination, u.Lot, u.Emplacement,
                            t.EmplacementDefaut, u.Article, u.Indice, u.Quantite, u.Sscc, ct);
                }
                stocks.Add((t.TypeStock, u.Depot, u.Article, u.Indice));
                stocks.Add((t.TypeStock, destination, u.Article, u.Indice));
            }
            return new MouvementEcrit(unites.Count, unites.Sum(u => u.Quantite), [], [.. stocks.Distinct()]);
        }, ct);

    // Transfert de dépôt en global : pseudo-unité de l'article et du lot au dépôt d'origine, diminuée (stock suffisant exigé) ;
    // A700F « TD » S / E ; A900F vers l'emplacement par défaut de la destination ; destination en détail : palettes « P »
    // (compteur GS1), sinon pseudo-unité de la destination augmentée
    public async Task<MouvementEcrit> TransfererDepotGlobalAsync(OdbcConnection cnx, TransfertGlobalAEcrire t, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var (article, indice) = await ArticleLigneAsync(cnx, tx, t.Societe, t.NumeroOf, t.CleOf, t.Ligne, ct);
            var lot = ReglesDeclaration.Lot(t.NumeroOf, t.CleOf);
            var origine = ReglesMouvements.SsccGlobal(t.DepotOrigine, article, indice, lot);
            decimal disponible;
            string emplacementOrigine;
            await using (var rd = await Lire(cnx, tx, """
                             SELECT QUANTITE_EX, EMPLACEMENT FROM {b}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                             WITH RS USE AND KEEP EXCLUSIVE LOCKS
                             """, ct, t.Societe, origine))
            {
                if (!await rd.ReadAsync(ct))
                    throw new RefusAtelierException($"Aucun stock de l'article {article} (lot {lot}) au dépôt {t.DepotOrigine}.");
                disponible = rd.Nombre(0);
                emplacementOrigine = rd.Texte(1).Trim();
            }
            if (disponible < t.Quantite)
                throw new RefusAtelierException($"Stock insuffisant : {disponible:0.##} au dépôt {t.DepotOrigine}.");
            var destination = t.Destination.Code;
            var emplacement = t.EmplacementDefaut != "" ? t.EmplacementDefaut : emplacementOrigine;
            var maintenant = DateTime.Now;
            var (famille, sousFamille) = await FamilleAsync(cnx, tx, t.Societe, article, indice, ct);
            await InsererTransfertA700Async(cnx, tx, t.Societe, maintenant, t.TypeStock, t.CodeMouvement, t.DepotOrigine, destination,
                article, indice, famille, sousFamille, t.Quantite, emplacementOrigine, lot, "", ct);
            if (emplacement != emplacementOrigine)
                await InsererA900Async(cnx, tx, t.Societe, maintenant, t.TypeStock, destination, lot, emplacementOrigine, emplacement,
                    article, indice, t.Quantite, "", ct);
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = QUANTITE_EX - ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                ct, t.Quantite, t.Societe, origine);
            List<string> palettes = t.Destination.Detail
                ? await CreerPalettesAsync(cnx, tx, t.Societe, t.Operateur, article, indice, t.NumeroOf, t.CleOf, destination, emplacement,
                    t.Palettes, ct)
                : [];
            if (!t.Destination.Detail)
                await AjouterGlobalAsync(cnx, tx, t.Societe, destination, article, indice, t.NumeroOf, t.CleOf, t.Quantite, emplacement, ct);
            return new MouvementEcrit(palettes.Count, t.Quantite, palettes,
                [(t.TypeStock, t.DepotOrigine, article, indice), (t.TypeStock, destination, article, indice)]);
        }, ct);

    // Entrée simple : A700F « ES » E au lot de l'OF, valorisée (SOP20, comme la déclaration de fabrication) ; dépôt en détail :
    // palettes « P » dans l'emplacement saisi, sinon pseudo-unité augmentée ; SYN100 si l'OF est synchronisé
    public async Task<MouvementEcrit> EntreeSimpleAsync(OdbcConnection cnx, EntreeAEcrire e, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var maintenant = DateTime.Now;
            var jour = DateOnly.FromDateTime(maintenant);
            var lot = ReglesDeclaration.Lot(e.NumeroOf, e.CleOf);
            var modeValorisation = "";
            await using (var rd = await Lire(cnx, tx, "SELECT SOP20 FROM {b}.AA0007 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", ct, e.Societe))
                if (await rd.ReadAsync(ct)) modeValorisation = rd.Texte(0);

            bool synchronise;
            string famille, sousFamille;
            ValorisationDeclaration valorisation;
            await using (var rd = await Lire(cnx, tx, """
                             SELECT h.CCOP11, s.AFAM, s.ASFAM, s.APRVT, c.TNUM, f.TNUM, n.DNPUS, n.DNPXCE, n.DNQTEC, a.LADOSC
                             FROM {b}.AB0020 a
                             JOIN {b}.AB001 h ON h.RSOC = a.RSOC AND h.RDOSS = a.RDOSS AND h.CCDCLE = a.LADCLE
                             JOIN {b}.SPF010 s ON s.RSOC = a.RSOC AND s.AARTIC = a.LAART AND s.AINDIC = a.LAIND
                             LEFT JOIN {b}.AA00083 c ON s.RSOC = c.RSOC AND s.AUNITE = c.RARG AND c.RTABLE = 'UV' AND c.TTAG <> '*'
                             LEFT JOIN {b}.NEG100 n ON a.RSOC = n.RSOC AND a.LADOSC = n.RDOSS AND a.LACLDC = n.DNDCLE AND a.LAART = n.DNART
                                  AND a.LAIND = n.DNIND
                                  AND n.DNNLIG = (SELECT MIN(x.DNNLIG) FROM {b}.NEG100 x WHERE x.RSOC = n.RSOC AND x.RDOSS = n.RDOSS
                                                  AND x.DNDCLE = n.DNDCLE AND x.DNART = n.DNART AND x.DNIND = n.DNIND)
                             LEFT JOIN {b}.AA00083 f ON n.RSOC = f.RSOC AND n.DNUV = f.RARG AND f.RTABLE = 'UV' AND f.TTAG <> '*'
                             WHERE a.RSOC = ? AND a.RDOSS = ? AND a.LADCLE = ? AND a.LAART = ? AND a.LAIND = ?
                             ORDER BY a.LALIG DESC FETCH FIRST 1 ROW ONLY
                             """, ct, e.Societe, e.NumeroOf, e.CleOf, e.Article, e.Indice))
            {
                if (!await rd.ReadAsync(ct))
                    throw new RefusAtelierException($"L'article {e.Article} n'est pas à fabriquer sur l'OF {lot}.");
                synchronise = rd.Texte(0) == "O";
                famille = rd.Texte(1);
                sousFamille = rd.Texte(2);
                valorisation = new ValorisationDeclaration(modeValorisation, rd.Nombre(3), rd.Entier(9), rd.Nombre(4), rd.Nombre(5),
                    rd.Nombre(6), rd.Nombre(7), rd.Nombre(8));
            }
            var dateSaisie = ReglesDeclaration.Aaaammjj(jour);
            await Executer(cnx, tx, """
                INSERT INTO {b}.A700F (RSOC, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVREF, MVIND, MVQTUS, MVUS, MVPRO, MVEMP,
                    MVLOT, MVDATS, MVDOS, MVDCLE, MVLIGB, MVFAM, MVSFAM, MVPUUS, MVCHRO, MVOBS)
                VALUES (?, ?, ?, ?, ?, ?, ?, 'E', ?, ?, ?, 'UN', ?, ?, ?, ?, 0, ' ', 0, ?, ?, ?, ?, ' ')
                """, ct, e.Societe, jour.Year, jour.Month, jour.Day, e.TypeStock, e.Depot.Code, e.CodeMouvement, e.Article, e.Indice,
                e.Quantite, ProgrammeTablette, e.Emplacement, lot, dateSaisie, famille, sousFamille,
                ReglesDeclaration.PrixEntree(valorisation), maintenant.Hour * 100 + maintenant.Minute);
            List<string> palettes = e.Depot.Detail
                ? await CreerPalettesAsync(cnx, tx, e.Societe, e.Operateur, e.Article, e.Indice, e.NumeroOf, e.CleOf, e.Depot.Code,
                    e.Emplacement, e.Palettes, ct)
                : [];
            if (!e.Depot.Detail)
                await AjouterGlobalAsync(cnx, tx, e.Societe, e.Depot.Code, e.Article, e.Indice, e.NumeroOf, e.CleOf, e.Quantite,
                    e.Emplacement, ct);
            if (synchronise)
                await Executer(cnx, tx, """
                    INSERT INTO {b}.SYN100 (HTSOC, HTDOSS, HTDCLE, HTDATE, HTHEUR, HTSTAT, HTNBL, HTACT)
                    VALUES (?, ?, ?, ?, CURRENT_TIMESTAMP, ' ', 0, 'SF')
                    """, ct, e.Societe, e.NumeroOf, e.CleOf, dateSaisie);
            return new MouvementEcrit(palettes.Count, e.Quantite, palettes, [(e.TypeStock, e.Depot.Code, e.Article, e.Indice)]);
        }, ct);

    // Suites d'une écriture (hors transaction, n'annulent rien) : STOREVNAV de chaque stock touché, étiquettes des palettes « P »
    // créées (DOS158NAV, profil d'impression) ; rend les avertissements
    public async Task<List<string>> SuitesMouvementAsync(OdbcConnection cnx, int societe, MouvementEcrit m, string profil)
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
        foreach (var palette in m.PalettesCreees)
            if (!await ReediterEtiquetteAsync(cnx, societe, palette, profil, CancellationToken.None))
                avertissements.Add($"Étiquette de la palette {palette} non imprimée : rééditez-la depuis « Informations unité ».");
        return avertissements;
    }

    // ---------- Aides ----------

    private async Task<T> TransactionAsync<T>(OdbcConnection cnx, Func<OdbcTransaction, Task<T>> traitement, CancellationToken ct)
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
    private async Task<List<UniteMouvement>> UnitesMouvementAsync(OdbcConnection cnx, OdbcTransaction tx, int societe,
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

    private static void ExigerToutes(List<UniteMouvement> unites, IReadOnlyList<string> sscc)
    {
        var lues = unites.Select(u => u.Sscc).ToHashSet(StringComparer.Ordinal);
        if (sscc.FirstOrDefault(s => !lues.Contains(s)) is { } absente)
            throw new RefusAtelierException($"L'unité {absente} n'existe pas.", absente);
    }

    private async Task<(string Famille, string SousFamille)> FamilleAsync(OdbcConnection cnx, OdbcTransaction tx, int societe,
        string article, string indice, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, "SELECT AFAM, ASFAM FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            ct, societe, article, indice);
        return await rd.ReadAsync(ct) ? (rd.Texte(0), rd.Texte(1)) : ("", "");
    }

    private async Task<(string Article, string Indice)> ArticleLigneAsync(OdbcConnection cnx, OdbcTransaction tx, int societe,
        int numero, string cle, int ligne, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, "SELECT LAART, LAIND FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?",
            ct, societe, numero, cle, ligne);
        if (!await rd.ReadAsync(ct))
            throw new RefusAtelierException($"La ligne {ligne} de l'OF {ReglesDeclaration.Lot(numero, cle)} n'existe pas.");
        return (rd.Texte(0).Trim(), rd.Texte(1).Trim());
    }

    // Transfert d'emplacement (A900F), colonnes nommées (le PHP insère par position)
    private Task<int> InsererA900Async(OdbcConnection cnx, OdbcTransaction tx, int societe, DateTime date, string typeStock, int depot,
        string lot, string origine, string destination, string article, string indice, decimal quantite, string observation,
        CancellationToken ct, string code = "TE") =>
        Executer(cnx, tx, """
            INSERT INTO {b}.A900F (RSOC, TEAA, TEMM, TEJJ, TETSTO, TEDEP, TECMVT, TELOT, TEEMPO, TEEMPD, TEREF, TEIND, TEQTUS, TEUS,
                TEPRO, TEOBS)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'UN', ?, ?)
            """, ct, societe, date.Year, date.Month, date.Day, typeStock, depot, code, lot, origine, destination, article, indice, quantite,
            ProgrammeTablette, observation);

    // Transfert de dépôt (A700F) : sortie du dépôt d'origine, entrée au dépôt de destination (dépôt de contrepartie MVDEPX)
    private async Task InsererTransfertA700Async(OdbcConnection cnx, OdbcTransaction tx, int societe, DateTime date, string typeStock,
        string code, int origine, int destination, string article, string indice, string famille, string sousFamille, decimal quantite,
        string emplacement, string lot, string observation, CancellationToken ct)
    {
        var dateSaisie = ReglesDeclaration.Aaaammjj(DateOnly.FromDateTime(date));
        var chrono = date.Hour * 100 + date.Minute;
        foreach (var (sens, depot, contrepartie) in new[] { ("S", origine, destination), ("E", destination, origine) })
            await Executer(cnx, tx, """
                INSERT INTO {b}.A700F (RSOC, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVREF, MVFAM, MVSFAM, MVQTUS, MVUS, MVPRO,
                    MVEMP, MVLOT, MVDEPX, MVOBS, MVIND, MVLOTX, MVDATS, MVCHRO)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'UN', ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """, ct, societe, date.Year, date.Month, date.Day, typeStock, depot, code, sens, article, famille, sousFamille, quantite,
                ProgrammeTablette, emplacement, lot, contrepartie, Tronquer(observation, 25), indice, lot, dateSaisie, chrono);
    }

    // Pseudo-unité d'un dépôt global (article, indice, lot) : quantité augmentée, statut 2, emplacement ; créée au besoin
    private async Task AjouterGlobalAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int depot, string article, string indice,
        int numeroOf, string cleOf, decimal quantite, string emplacement, CancellationToken ct)
    {
        var sscc = ReglesMouvements.SsccGlobal(depot, article, indice, ReglesDeclaration.Lot(numeroOf, cleOf));
        var faites = await Executer(cnx, tx, """
            UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = QUANTITE_EX + ?, STATUT = '2', EMPLACEMENT = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?
            """, ct, quantite, emplacement, societe, sscc);
        if (faites == 0)
            await Executer(cnx, tx, """
                INSERT INTO {b}.PROD_ENTITE (SOCIETE, ARTICLE, INDICE, NUMERO_OF, CLE_OF, NUMERO_SSCC, QUANTITE_EX, EMPLACEMENT, STATUT, DEPOT)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, '2', ?)
                """, ct, societe, article, indice, numeroOf, cleOf, sscc, quantite, emplacement, depot);
    }

    // Numéros pris à un compteur AA00082 (table G1 : palettes « P », GG : palettes groupées « G »), incrémenté dans la
    // transaction : rend le premier des « nombre » numéros
    private async Task<long> NumerosAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, string table, int nombre, CancellationToken ct)
    {
        if (await Executer(cnx, tx, "UPDATE {b}.AA00082 SET TNUM = TNUM + ? WHERE RSOC = ? AND RTABLE = ? AND TTAG <> '*'", ct, nombre, societe, table) != 1)
            throw new RefusAtelierException($"Compteur des palettes (AA00082, table « {table} ») absent ou en double : prévenez le service informatique.");
        await using var rd = await Lire(cnx, tx, "SELECT TNUM FROM {b}.AA00082 WHERE RSOC = ? AND RTABLE = ? AND TTAG <> '*'", ct, societe, table);
        var dernier = await rd.ReadAsync(ct) ? (long)rd.Nombre(0) : 0;
        return dernier - nombre + 1;
    }

    // Palettes « P » (statut 2) : n° pris au compteur GS1 (AA00082, table G1), incrémenté dans la transaction
    private async Task<List<string>> CreerPalettesAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, string operateur,
        string article, string indice, int numeroOf, string cleOf, int depot, string emplacement, IReadOnlyList<PalettesSaisies> saisie,
        CancellationToken ct)
    {
        var lignes = ReglesMouvements.Lignes(saisie);
        var nombre = lignes.Sum(p => p.Nombre);
        if (nombre == 0) return [];
        var numero = await NumerosAsync(cnx, tx, societe, "G1", nombre, ct) - 1;
        var palettes = new List<string>();
        foreach (var p in lignes)
            for (var i = 0; i < p.Nombre; i++)
            {
                var sscc = ReglesMouvements.SsccPalette(++numero);
                await Executer(cnx, tx, """
                    INSERT INTO {b}.PROD_ENTITE (SOCIETE, NUMERO_SSCC, ARTICLE, QUANTITE_EX, NUMERO_OF, CLE_OF, STATUT, INDICE, DEPOT,
                        EMPLACEMENT, DATE_HEURE_FABRICATION, OPERATEUR_FABRICATION, NUMERO_LIGNE_FABRICATION)
                    VALUES (?, ?, ?, ?, ?, ?, '2', ?, ?, ?, CURRENT TIMESTAMP, ?, 0)
                    """, ct, societe, sscc, article, p.Quantite, numeroOf, cleOf, indice, depot, emplacement, operateur);
                palettes.Add(sscc);
            }
        return palettes;
    }
}
