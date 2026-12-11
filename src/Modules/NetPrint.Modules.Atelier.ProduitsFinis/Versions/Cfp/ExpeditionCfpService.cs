using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Socle.Session;
using static NetPrint.Modules.Atelier.ProduitsFinis.Services.ProduitsFinisService;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

// Expédition de la version CFP (IExpeditionCfp, lots CF2 et CF3) : appelée par l'API propre à la version (ExigerVersion
// « CFP »). Session d'atelier exigée, droits AUTO_* relus à chaque appel, comme le service de la famille.
internal sealed class ExpeditionCfpService(ProduitsFinisDb2 db, IUtilisateurCourant utilisateur) : IExpeditionCfp
{
    public async Task<PreBlCfp> PreBlAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (numero <= 0) throw new RefusAtelierException("Le n° de pré-BL doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        ExigerUnDe(await CompteAsync(db, cnx, u, ct), DroitsAtelier.SortiePrepa, DroitsAtelier.Expedition);
        return await db.PreBlCfpAsync(cnx, u.Societe, numero, ct) ?? throw new RefusAtelierException("Pré-BL non trouvé ou déjà livré.");
    }

    public async Task<PaletteExpeditionCfp> PaletteExpeditionAsync(int preBl, string palette, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (preBl <= 0) throw new RefusAtelierException("Le n° de pré-BL doit être saisi.");
        var (numero, refus) = ReglesPickingCfp.PaletteExpedition(palette, preBl);
        if (refus is not null) throw new RefusAtelierException(refus);
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(db, cnx, u, ct), DroitsAtelier.SortiePrepa);
        return await db.PaletteExpeditionCfpAsync(cnx, u.Societe, preBl, numero, ct)
               ?? throw new RefusAtelierException("Palette expé non trouvée ou prépa clôturée.");
    }

    public async Task<UniteAtelier> ControlerPickingAsync(ControlePickingCfp controle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = (controle.Sscc ?? "").Trim().ToUpperInvariant();
        if (ReglesPickingCfp.RefusSaisieUnite(sscc) is { } refus) throw new RefusAtelierException(refus, sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(db, cnx, u, ct), DroitsAtelier.SortiePrepa);
        await db.ControlerPickingCfpAsync(cnx, u.Societe, controle.PreBl, controle.Palette, controle.Element, controle.Ligne, sscc, ct);
        return (await db.FicheAsync(cnx, u.Societe, sscc, ct))?.Unites.FirstOrDefault()
               ?? throw new RefusAtelierException($"L'unité {sscc} n'existe pas.", sscc);
    }

    public async Task<OperationAtelier> PickerAsync(PickingCfp picking, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = (picking.Sscc ?? "").Trim().ToUpperInvariant();
        if (ReglesPickingCfp.RefusSaisieUnite(sscc) is { } refus) throw new RefusAtelierException(refus, sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(db, cnx, u, ct);
        Exiger(compte, DroitsAtelier.SortiePrepa);
        var ecrit = await db.PickerCfpAsync(cnx, new PickingCfpAEcrire(u.Societe, compte.Login, await TypeStockAsync(db, cnx, u.Societe, ct),
            await CodeMouvementAsync(db, cnx, u.Societe, ParametresAtelier.MouvementPrepa, "TP", ct),
            await EmplacementParametreAsync(db, cnx, u.Societe, ParametresAtelier.EmplacementPreBl, "code d'emplacement du pré-BL", ct),
            picking.PreBl, picking.Palette, picking.Element, picking.Ligne, sscc, picking.Quantite), ct);
        // Pas d'étiquette pour la palette de picking : son édition est en commentaire dans CFPpreBLPalettePicking
        var avertissements = await db.SuitesMouvementAsync(cnx, u.Societe, ecrit with { PalettesCreees = [] }, "");
        return new OperationAtelier($"Picking de {picking.Quantite:N0} sur l'unité {sscc} pour la palette expé {picking.PreBl}-{picking.Palette}.",
            ecrit.PalettesCreees, avertissements);
    }
}
