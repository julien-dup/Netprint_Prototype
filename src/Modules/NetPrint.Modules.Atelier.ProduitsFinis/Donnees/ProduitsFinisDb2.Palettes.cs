using System.Data.Odbc;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Palettes (lot T5), repris du PHP rest_netprint (ArticlesControllerGRAPPG) : fusion (GRARegroupementPalette), palette groupée
// (GRACreerPaletteGroupee, GRAAjoutePalette, GRARetirePalette), picking sur palette groupée (GRAAjoutePalettePicking),
// reconditionnement (GRAReconditionnePalette). Écritures dans PROD_ENTITE seulement : le stock (dépôt, emplacement, lot) ne
// change pas, d'où ni mouvement ni STOREVNAV (comme le PHP). Une transaction par opération, unités relues et verrouillées ;
// palettes créées numérotées aux compteurs AA00082 (G1 : « P », GG : « G »), étiquettes après la validation.
// =====================================================================

internal sealed record PrelevementAEcrire(int Societe, string Operateur, string Sscc, decimal Quantite, string PaletteGroupee);

internal sealed partial class ProduitsFinisDb2
{
    // Fusion : unités contrôlées (statut, même article / lot / dépôt), soldées (statut 6, quantité 0), remplacées par une palette
    // « P » de leur quantité totale, au dépôt et à l'emplacement de la première unité scannée
    public async Task<MouvementEcrit> FusionnerAsync(OdbcConnection cnx, int societe, string operateur, IReadOnlyList<string> sscc,
        CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var lues = await UnitesMouvementAsync(cnx, tx, societe, sscc, false, ct);
            ExigerToutes(lues, sscc);
            List<UniteMouvement> unites = [.. lues.OrderBy(u => IndexDe(sscc, u.Sscc))];
            foreach (var u in unites)
            {
                if (u.EstPaletteGroupee) throw new RefusAtelierException($"L'unité {u.Sscc} n'est pas une palette unitaire.", u.Sscc);
                if (u.PaletteGroupee != "") throw new RefusAtelierException($"L'unité {u.Sscc} est groupée sur la palette {u.PaletteGroupee}.", u.Sscc);
                if (u.Statut is not ("1" or "2" or "3")) throw new RefusAtelierException($"L'unité {u.Sscc} est épuisée.", u.Sscc);
            }
            if (ReglesMouvements.RefusFusion(unites) is { } refus) throw new RefusAtelierException(refus.Message, refus.Sscc);
            var total = unites.Sum(u => u.Quantite);
            foreach (var u in unites)
                await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET STATUT = '6', QUANTITE_EX = 0 WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                    ct, societe, u.Sscc);
            var p = unites[0];
            var palette = ReglesMouvements.SsccPalette(await NumerosAsync(cnx, tx, societe, "G1", 1, ct));
            await InsererPaletteAsync(cnx, tx, societe, palette, p.Article, p.Indice, p.NumeroOf, p.CleOf, total, p.Depot, p.Emplacement,
                operateur, "", "", " ", ct);
            return new MouvementEcrit(unites.Count, total, [palette], []);
        }, ct);

    // Palette groupée vide (statut 2, sans dépôt ni emplacement, comme le PHP)
    public async Task<MouvementEcrit> CreerPaletteGroupeeAsync(OdbcConnection cnx, int societe, string operateur, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            var palette = ReglesMouvements.SsccGroupage(await NumerosAsync(cnx, tx, societe, "GG", 1, ct));
            await InsererPaletteAsync(cnx, tx, societe, palette, " ", " ", 0, " ", 0, 0, " ", operateur, "", "", " ", ct);
            return new MouvementEcrit(0, 0, [palette], []);
        }, ct);

    // Ajout d'une unité (palette unitaire en stock, pas déjà groupée) à une palette groupée existante
    public async Task GrouperAsync(OdbcConnection cnx, int societe, string palette, string sscc, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await ExigerPaletteGroupeeAsync(cnx, tx, societe, palette, ct);
            var u = (await UnitesMouvementAsync(cnx, tx, societe, [sscc], false, ct)).FirstOrDefault()
                    ?? throw new RefusAtelierException($"L'unité {sscc} n'existe pas.", sscc);
            if (u.EstPaletteGroupee) throw new RefusAtelierException($"L'unité {sscc} n'est pas une palette unitaire.", sscc);
            if (u.PaletteGroupee != "") throw new RefusAtelierException($"L'unité {sscc} est déjà groupée sur la palette {u.PaletteGroupee}.", sscc);
            if (u.Statut is not ("1" or "2" or "3")) throw new RefusAtelierException($"L'unité {sscc} est épuisée.", sscc);
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET PALETTE_GROUP = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?", ct, palette, societe, sscc);
            return 0;
        }, ct);

    // Retrait d'une unité de sa palette groupée
    public async Task DegrouperAsync(OdbcConnection cnx, int societe, string palette, string sscc, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            if (await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET PALETTE_GROUP = ' ' WHERE SOCIETE = ? AND NUMERO_SSCC = ? AND PALETTE_GROUP = ?",
                    ct, societe, sscc, palette) != 1)
                throw new RefusAtelierException($"L'unité {sscc} n'est pas sur la palette {palette}.", sscc);
            return 0;
        }, ct);

    // Prélèvement : nouvelle palette « P » de la quantité (sur la palette groupée, ou en conditionnement final), quantité retirée
    // de l'unité d'origine
    public async Task<MouvementEcrit> PreleverAsync(OdbcConnection cnx, PrelevementAEcrire p, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            if (p.PaletteGroupee != "") await ExigerPaletteGroupeeAsync(cnx, tx, p.Societe, p.PaletteGroupee, ct);
            var u = (await UnitesMouvementAsync(cnx, tx, p.Societe, [p.Sscc], false, ct)).FirstOrDefault()
                    ?? throw new RefusAtelierException($"L'unité {p.Sscc} n'existe pas.", p.Sscc);
            if (u.EstPaletteGroupee) throw new RefusAtelierException($"L'unité {p.Sscc} n'est pas une palette unitaire.", p.Sscc);
            if (u.Statut is not ("1" or "2" or "3")) throw new RefusAtelierException($"L'unité {p.Sscc} est épuisée.", p.Sscc);
            if (ReglesMouvements.RefusPrelevement(p.Quantite, u.Quantite) is { } refus) throw new RefusAtelierException(refus, p.Sscc);
            var palette = ReglesMouvements.SsccPalette(await NumerosAsync(cnx, tx, p.Societe, "G1", 1, ct));
            await InsererPaletteAsync(cnx, tx, p.Societe, palette, u.Article, u.Indice, u.NumeroOf, u.CleOf, p.Quantite, u.Depot, u.Emplacement,
                p.Operateur, p.PaletteGroupee == "" ? " " : p.PaletteGroupee, p.Sscc, p.PaletteGroupee == "" ? "O" : " ", ct);
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = QUANTITE_EX - ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?",
                ct, p.Quantite, p.Societe, p.Sscc);
            return new MouvementEcrit(1, p.Quantite, [palette], []);
        }, ct);

    private async Task ExigerPaletteGroupeeAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, string palette, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, "SELECT 1 FROM {b}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC = ?", ct, societe, palette);
        if (!palette.StartsWith('G') || !await rd.ReadAsync(ct))
            throw new RefusAtelierException($"La palette groupée {palette} n'existe pas.", palette);
    }

    private Task<int> InsererPaletteAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, string sscc, string article, string indice,
        int numeroOf, string cleOf, decimal quantite, int depot, string emplacement, string operateur, string paletteGroupee,
        string ssccOrigine, string conditionnementFinal, CancellationToken ct, string statut = "2") =>
        Executer(cnx, tx, """
            INSERT INTO {b}.PROD_ENTITE (SOCIETE, NUMERO_SSCC, ARTICLE, QUANTITE_EX, NUMERO_OF, CLE_OF, STATUT, INDICE, DEPOT, EMPLACEMENT,
                DATE_HEURE_FABRICATION, OPERATEUR_FABRICATION, NUMERO_LIGNE_FABRICATION, PALETTE_GROUP, SSCC_ORIGINE, CDT_FINAL)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, CURRENT TIMESTAMP, ?, 0, ?, ?, ?)
            """, ct, societe, sscc, article, quantite, numeroOf, cleOf, statut, indice, depot, emplacement, operateur, paletteGroupee,
            ssccOrigine, conditionnementFinal);

    private static int IndexDe(IReadOnlyList<string> liste, string valeur)
    {
        for (var i = 0; i < liste.Count; i++) if (liste[i] == valeur) return i;
        return int.MaxValue;
    }
}
