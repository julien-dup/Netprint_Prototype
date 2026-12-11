using System.Data.Odbc;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// Écritures du picking CFP (lot CF3)
internal sealed record PickingCfpAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, string EmplacementPreBl, int PreBl, int Palette,
    int Element, int Ligne, string Sscc, decimal Quantite);

// =====================================================================
// Prépa CFP (lot CF2), reprise de CFPpreBL (articles_controllerCFP.php de rest_netprintGRA) : lignes du pré-BL non livré
// (EXP510 élément, EXP516 ligne, EXP509 en-tête, SPF010 article, AA0003 client) et, par ligne, les unités prévues (EXP517
// et PROD_ENTITE) : quantité préparée (unités au statut ≠ 0), palettes complètes (quantité = colisage × palettisation de
// l'article ou de la ligne), nombre d'unités. Tous dépôts (le filtre par dépôt de la tablette est en commentaire dans le PHP).
// =====================================================================
internal sealed partial class ProduitsFinisDb2
{
    public async Task<PreBlCfp?> PreBlCfpAsync(OdbcConnection cnx, int societe, int numero, CancellationToken ct)
    {
        var lignes = new List<LignePreBlCfp>();
        string dateDepart = "", client = "";
        var nombre = 0;
        await using (var rd = await Lire(cnx, """
                         SELECT a.HNUM, c.HNPALT, c.HDEXAA * 10000 + c.HDEXMM * 100 + c.HDEXJJ, a.DART, a.DIND, d.DNQTPL, d.DNDEP,
                                d.DNLOT, COALESCE(art.ARFIMP, ''), COALESCE(cli.CMODIR, ''), COALESCE(TRIM(art.ADES), ''), a.DEEMBPE,
                                a.DEMBP1, d.DCLOTU, d.DNLIG,
                                COALESCE((SELECT SUM(CAST(b.QUANTITE_EX AS INTEGER)) FROM {b}.EXP517 z
                                          JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                          WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG
                                            AND b.STATUT <> '0'), 0),
                                (SELECT COUNT(*) FROM {b}.EXP517 z
                                 JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                 WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG
                                   AND (b.QUANTITE_EX = a.DEMBP1 * art.ANPAL OR b.QUANTITE_EX = a.DEEMBPE * a.DENPALE)),
                                (SELECT COUNT(*) FROM {b}.EXP517 z
                                 JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                 WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG)
                         FROM {b}.EXP510 a
                         LEFT OUTER JOIN {b}.SPF010 art ON a.RSOC = art.RSOC AND a.DART = art.AARTIC AND a.DIND = art.AINDIC
                         JOIN {b}.EXP509 c ON a.RSOC = c.RSOC AND a.HNOBL = c.HNOBL
                         JOIN {b}.AA0003 cli ON cli.RSOC = a.RSOC AND cli.RGEN = c.HGENE AND cli.RCLI = c.HCLIE
                         JOIN {b}.EXP516 d ON a.RSOC = d.RSOC AND a.HNOBL = d.DNBL AND a.HNUM = d.DNUM
                         WHERE a.RSOC = ? AND a.HNOBL = ? AND c.HENBL <> 'O'
                         ORDER BY d.DCLOTU DESC, a.HNUM, d.DNLIG
                         """, ct, societe, numero))
        {
            while (await rd.ReadAsync(ct))
            {
                if (lignes.Count == 0) (nombre, dateDepart, client) = (rd.Entier(1), rd.Date(2), rd.Texte(9).Trim());
                var preparee = rd.Nombre(15);
                var completes = rd.Entier(16);
                lignes.Add(new LignePreBlCfp(
                    Element: rd.Entier(0), Ligne: rd.Entier(14), Article: rd.Texte(3).Trim(), Indice: rd.Texte(4).Trim(),
                    Designation: rd.Texte(10).Trim(), RefClient: rd.Texte(8).Trim(), Lot: rd.Texte(7).Trim(), Depot: rd.Entier(6),
                    QuantiteAttendue: rd.Nombre(5), QuantitePreparee: preparee, PalettesCompletes: completes,
                    PalettesIncompletes: ReglesPrepaCfp.PalettesIncompletes(rd.Entier(17), completes),
                    QuantiteColisIncomplet: ReglesPrepaCfp.ColisIncomplet(preparee, rd.Nombre(11), rd.Nombre(12)),
                    Cloturee: ReglesPrepaCfp.Cloturee(rd.Texte(13))));
            }
        }
        return lignes.Count == 0 ? null : new PreBlCfp(numero, dateDepart, client, nombre, lignes);
    }

    // ---------- Lot CF3 : picking prépa ----------

    // Palette d'expédition (CFPpreBLPalettesExpe) : lignes non clôturées du pré-BL non livré portant ce n° de palette (DNPALM),
    // quantités à picker et pickée hors palettes complètes ; null si aucune
    public async Task<PaletteExpeditionCfp?> PaletteExpeditionCfpAsync(OdbcConnection cnx, int societe, int preBl, int palette,
        CancellationToken ct)
    {
        var lignes = new List<LignePickingCfp>();
        await using (var rd = await Lire(cnx, """
                         SELECT a.DART, a.DIND, d.DNQTPL, COALESCE(art.ARFIMP, ''), COALESCE(TRIM(art.ADES), ''), d.DNDEP, d.DNLOT,
                                a.HNUM, d.DNLIG, DIGITS(a.HNODOS) CONCAT '/' CONCAT a.HCLEF, a.DEEMBPE, a.DENPALE, a.DEMBP1,
                                COALESCE(art.ANPAL, 0),
                                COALESCE((SELECT SUM(b.QUANTITE_EX) FROM {b}.EXP517 z
                                          JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                          WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG), 0)
                         FROM {b}.EXP510 a
                         LEFT OUTER JOIN {b}.SPF010 art ON a.RSOC = art.RSOC AND a.DART = art.AARTIC AND a.DIND = art.AINDIC
                         JOIN {b}.EXP509 c ON a.RSOC = c.RSOC AND a.HNOBL = c.HNOBL
                         JOIN {b}.AA0003 cli ON cli.RSOC = a.RSOC AND cli.RGEN = c.HGENE AND cli.RCLI = c.HCLIE
                         JOIN {b}.EXP516 d ON a.RSOC = d.RSOC AND a.HNOBL = d.DNBL AND a.HNUM = d.DNUM
                         WHERE a.RSOC = ? AND a.HNOBL = ? AND c.HENBL <> 'O' AND d.DCLOTU <> 'O' AND d.DNPALM = ?
                         ORDER BY a.HNUM, d.DNLIG
                         """, ct, societe, preBl, palette))
        {
            while (await rd.ReadAsync(ct))
            {
                var (colisage, palettisation, colisageArticle, palettisationArticle) = (rd.Nombre(10), rd.Nombre(11), rd.Nombre(12), rd.Nombre(13));
                lignes.Add(new LignePickingCfp(
                    Element: rd.Entier(7), Ligne: rd.Entier(8), Article: rd.Texte(0).Trim(), Indice: rd.Texte(1).Trim(),
                    Designation: rd.Texte(4).Trim(), RefClient: rd.Texte(3).Trim(), Lot: rd.Texte(6).Trim(), Depot: rd.Entier(5),
                    Commande: rd.Texte(9).Trim(),
                    QuantitePicking: ReglesPickingCfp.HorsPalettesCompletes(rd.Nombre(2), colisage, palettisation, colisageArticle, palettisationArticle),
                    QuantitePickee: ReglesPickingCfp.HorsPalettesCompletes(rd.Nombre(14), colisage, palettisation, colisageArticle, palettisationArticle)));
            }
        }
        return lignes.Count == 0 ? null : new PaletteExpeditionCfp(preBl, palette, lignes);
    }

    // Contrôle PREPI : unité (existence, épuisée, statut) et ligne choisie ; dans une transaction (lecture des unités verrouillée)
    public async Task ControlerPickingCfpAsync(OdbcConnection cnx, int societe, int preBl, int palette, int element, int ligne,
        string sscc, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await UnitePourPickingAsync(cnx, tx, societe, preBl, palette, element, ligne, sscc, ct);
            return 0;
        }, ct);

    // Picking (CFPpreBLPalettePicking) : nouvelle palette « P » de la quantité (statut 3, emplacement du pré-BL, type PICK,
    // n° de palette d'expédition dans NUMERO_COLISAGE, SSCC d'origine), A900F si l'emplacement change, quantité retirée de
    // l'unité, ligne EXP517 ajoutée à la ligne du pré-BL, pré-BL « en cours » (HENBL = E)
    public async Task<MouvementEcrit> PickerCfpAsync(OdbcConnection cnx, PickingCfpAEcrire p, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var (u, l) = await UnitePourPickingAsync(cnx, tx, p.Societe, p.PreBl, p.Palette, p.Element, p.Ligne, p.Sscc, ct);
            if (ReglesPickingCfp.RefusQuantite(p.Quantite, l.APicker, l.Pickee, u.Quantite) is { } refus)
                throw new RefusAtelierException(refus, p.Sscc);
            var nouvelle = ReglesMouvements.SsccPalette(await NumerosAsync(cnx, tx, p.Societe, "G1", 1, ct));
            await InsererPaletteAsync(cnx, tx, p.Societe, nouvelle, u.Article, u.Indice, u.NumeroOf, u.CleOf, p.Quantite, u.Depot,
                p.EmplacementPreBl, p.Operateur, " ", p.Sscc, " ", ct, statut: "3");
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET TYPE_PALETTE = 'PICK', NUMERO_COLISAGE = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                ct, p.Palette, p.Societe, nouvelle);
            if (u.Emplacement != p.EmplacementPreBl)
                await InsererA900Async(cnx, tx, p.Societe, DateTime.Now, p.TypeStock, u.Depot, u.Lot, u.Emplacement, p.EmplacementPreBl,
                    u.Article, u.Indice, p.Quantite, nouvelle, ct, p.CodeMouvement);
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = QUANTITE_EX - ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                ct, p.Quantite, p.Societe, p.Sscc);
            await Executer(cnx, tx, """
                INSERT INTO {b}.EXP517 (RSOC, DNBL, DNUM, DNLIG, DPSSCC, DPQTEP, DPPICK, DPOBS) VALUES (?, ?, ?, ?, ?, ?, 'N', ?)
                """, ct, p.Societe, p.PreBl, p.Element, p.Ligne, nouvelle, p.Quantite, Tronquer($"Picking sur {p.Sscc}", 50));
            await Executer(cnx, tx, "UPDATE {b}.EXP509 SET HENBL = 'E' WHERE RSOC = ? AND HNOBL = ?", ct, p.Societe, p.PreBl);
            return new MouvementEcrit(1, p.Quantite, [nouvelle], [(p.TypeStock, u.Depot, u.Article, u.Indice)]);
        }, ct);

    // Unité scannée et ligne choisie, contrôlées (type PREPI)
    private async Task<(UniteMouvement Unite, LignePourPicking Ligne)> UnitePourPickingAsync(OdbcConnection cnx, OdbcTransaction tx,
        int societe, int preBl, int palette, int element, int ligne, string sscc, CancellationToken ct)
    {
        var u = (await UnitesMouvementAsync(cnx, tx, societe, [sscc], false, ct)).FirstOrDefault()
                ?? throw new RefusAtelierException($"L'unité {sscc} n'existe pas.", sscc);
        if (ReglesPickingCfp.RefusUnite(u.Sscc, u.Statut, u.Quantite) is { } refusUnite) throw new RefusAtelierException(refusUnite, sscc);
        var l = await LignePourPickingAsync(cnx, tx, societe, preBl, element, ligne, ct)
                ?? throw new RefusAtelierException($"La ligne {ligne} du pré-BL {preBl} n'existe pas ou le pré-BL est livré.", sscc);
        if (ReglesPickingCfp.RefusLigne(l, sscc, u.Article, u.Indice, u.Depot, u.Lot, palette, preBl) is { } refusLigne)
            throw new RefusAtelierException(refusLigne, sscc);
        return (u, l);
    }

    private async Task<LignePourPicking?> LignePourPickingAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int preBl,
        int element, int ligne, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, """
            SELECT d.DNLIG, a.DART, a.DIND, d.DNDEP, d.DNLOT, d.DPALINCOM, d.DCLOTU, d.DNPALM, d.DNQTPL, a.DEEMBPE, a.DENPALE, a.DEMBP1,
                   COALESCE(art.ANPAL, 0),
                   COALESCE((SELECT SUM(b.QUANTITE_EX) FROM {b}.EXP517 z
                             JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                             WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG), 0)
            FROM {b}.EXP510 a
            LEFT OUTER JOIN {b}.SPF010 art ON a.RSOC = art.RSOC AND a.DART = art.AARTIC AND a.DIND = art.AINDIC
            JOIN {b}.EXP509 c ON a.RSOC = c.RSOC AND a.HNOBL = c.HNOBL
            JOIN {b}.EXP516 d ON a.RSOC = d.RSOC AND a.HNOBL = d.DNBL AND a.HNUM = d.DNUM
            WHERE a.RSOC = ? AND a.HNOBL = ? AND a.HNUM = ? AND d.DNLIG = ? AND c.HENBL <> 'O'
            """, ct, societe, preBl, element, ligne);
        if (!await rd.ReadAsync(ct)) return null;
        var (colisage, palettisation, colisageArticle, palettisationArticle) = (rd.Nombre(9), rd.Nombre(10), rd.Nombre(11), rd.Nombre(12));
        return new LignePourPicking(rd.Entier(0), rd.Texte(1).Trim(), rd.Texte(2).Trim(), rd.Entier(3), rd.Texte(4).Trim(),
            rd.Texte(5).Trim() == "O", ReglesPrepaCfp.Cloturee(rd.Texte(6)), rd.Entier(7),
            ReglesPickingCfp.HorsPalettesCompletes(rd.Nombre(8), colisage, palettisation, colisageArticle, palettisationArticle),
            ReglesPickingCfp.HorsPalettesCompletes(rd.Nombre(13), colisage, palettisation, colisageArticle, palettisationArticle));
    }
}
