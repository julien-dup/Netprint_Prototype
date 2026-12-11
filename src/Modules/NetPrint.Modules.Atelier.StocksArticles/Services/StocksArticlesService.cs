using System.Data.Odbc;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Donnees;
using NetPrint.Modules.Atelier.StocksArticles.Impressions;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Noyau.Messagerie;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;
using Microsoft.Extensions.Logging;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Service serveur de la famille « Stocks articles » de la tablette (IStocksArticles), appelé par l'API de la famille. Session
// d'atelier exigée ; les droits AUTO_* sont relus et contrôlés à chaque appel. Ce qui distingue les versions de la famille
// (StocksArticles, StocksArticles PETREL) : IParticularitesStocks, résolue d'après la version de la session.
// =====================================================================
internal sealed class StocksArticlesService(StocksArticlesDb2 db, IUtilisateurCourant utilisateur, IParticularitesStocks particularites,
    IMessagerie messagerie, IJournalEnvois journalEnvois, ILogger<StocksArticlesService> journal) : IStocksArticles
{
    public async Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        sscc = (sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Consultation);
        sscc = ReglesConsultationStocks.Sscc(sscc, await db.ParametreAsync(cnx, u.Societe, ParametresStocks.PartieFixeSscc, ct));
        return await db.FicheAsync(cnx, u.Societe, sscc, ct) ?? throw new RefusAtelierException("Unité inexistante.", sscc);
    }

    public async Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        sscc = (sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        if (sscc.Length > ReglesConsultationStocks.LongueurSscc)
            throw new RefusAtelierException($"Unité {sscc} trop longue pour l'étiquette.", sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Consultation);
        if (await db.FicheAsync(cnx, u.Societe, sscc, ct) is null) throw new RefusAtelierException("Unité inexistante.", sscc);
        if (!await db.ReediterEtiquetteAsync(cnx, u.Societe, sscc, particularites.ProgrammeEtiquetteSscc, ct))
            throw new RefusAtelierException("Erreur lors de l'appel de l'édition : réessayez ou prévenez le service informatique.", sscc);
        return $"Étiquette de l'unité {sscc} envoyée.";
    }

    public async Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        emplacement = (emplacement ?? "").Trim();
        if (emplacement == "") throw new RefusAtelierException("L'emplacement doit être saisi.");
        if (emplacement.Length > ReglesConsultationCommunes.LongueurEmplacement)
            throw new RefusAtelierException($"L'emplacement fait au plus {ReglesConsultationCommunes.LongueurEmplacement} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Consultation);
        var unites = await db.UnitesEmplacementAsync(cnx, u.Societe, emplacement, ReglesConsultationStocks.MaximumUnitesEmplacement, ct);
        if (unites.Count == 0) throw new RefusAtelierException("Emplacement vide ou non trouvé.");
        var limite = unites.Count > ReglesConsultationStocks.MaximumUnitesEmplacement;
        return new ContenuEmplacement(emplacement, [.. unites.Take(ReglesConsultationStocks.MaximumUnitesEmplacement)], limite);
    }

    // ---------- Lot SA2 : déclaration de fabrication ----------

    public async Task<ContexteDeclaration> ContexteDeclarationAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.DeclarationFab);
        var depots = await db.DepotsAsync(cnx, u.Societe, ct);
        if (depots.Count == 0) throw new RefusAtelierException("Aucun dépôt n'est proposé aux tablettes (B100F, DTABLET = O).");
        var principal = int.TryParse(await db.ParametreAsync(cnx, u.Societe, ParametresTablette.DepotPrincipal, ct), out var d) ? d : 0;
        return new ContexteDeclaration(depots, depots.Any(x => x.Code == principal) ? principal : 0);
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerDeclarationAsync(ControleDeclaration controle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.DeclarationFab);
        var (unites, _, _) = await ControlerAsync(cnx, u.Societe, controle, ct);
        return unites;
    }

    // genereSortieFab : la ligne AB0020 choisie, le dépôt choisi (proposé à la tablette), l'emplacement de mise en stock et le
    // type de stock des produits finis de la société ; quantité = somme des unités (relues dans la transaction)
    public async Task<DeclarationStocksFaite> DeclarerFabricationAsync(DeclarationStocks declaration, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsStocks.DeclarationFab);
        var (unites, sscc, ligne) = await ControlerAsync(cnx, u.Societe,
            new ControleDeclaration(declaration.NumeroOf, declaration.CleOf, declaration.Ligne, declaration.Sscc), ct);

        if (!(await db.DepotsAsync(cnx, u.Societe, ct)).Any(x => x.Code == declaration.Depot))
            throw new RefusAtelierException($"Le dépôt {declaration.Depot} n'est pas proposé aux tablettes (B100F, DTABLET = O).");
        var typeStock = await db.ParametreAsync(cnx, u.Societe, ParametresTablette.TypeStockProduitsFinis, ct)
                        ?? throw new RefusAtelierException(NonParametre(ParametresTablette.TypeStockProduitsFinis, "type de stock des produits finis"));
        var emplacement = await db.ParametreAsync(cnx, u.Societe, ParametresStocks.EmplacementMiseEnStock, ct) ?? "";

        var cle = declaration.CleOf.Trim().ToUpperInvariant();
        var ecrite = await db.DeclarerFabricationAsync(cnx, new DeclarationAEcrire(
            u.Societe, compte.Login, declaration.NumeroOf, cle, ligne.Article.Trim(), ligne.Indice.Trim(), sscc, declaration.ASolder,
            declaration.Depot, emplacement.Trim(), typeStock.Trim(), Ligne: ligne.Ligne), ct);
        return new DeclarationStocksFaite(declaration.NumeroOf, cle, ligne.Article.Trim(), ligne.Indice.Trim(), unites.Count,
            ecrite.Quantite, ecrite.NumeroSortie, ecrite.Soldee, ecrite.Avertissements);
    }

    // ---------- Lot SA3 : mises en stock et transferts ----------

    public async Task<IReadOnlyList<UniteAtelier>> ControlerMouvementAsync(ControleMouvement controle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var droit = ReglesMouvementsStocks.Droit(controle.Type ?? "")
                    ?? throw new RefusAtelierException($"Type de contrôle « {controle.Type} » inconnu.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), droit);
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, controle.Emplacement, ct);
        var (unites, _) = await UnitesMouvementControleesAsync(cnx, u.Societe, controle.Type!, controle.Sscc, emplacement.Code, ct);
        return unites;
    }

    // Validation : contrôles refaits (le PHP ne revérifiait que les statuts 1 à 4, fait aussi par les écritures) ; MSP : rangement
    // du socle ; MSS / SVM : transfert de dépôt de la famille
    public async Task<OperationStocks> ValiderMouvementAsync(MouvementStocks mouvement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var droit = ReglesMouvementsStocks.Droit(mouvement.Type ?? "")
                    ?? throw new RefusAtelierException($"Type de contrôle « {mouvement.Type} » inconnu.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, droit);
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, mouvement.Emplacement, ct);
        var (_, sscc) = await UnitesMouvementControleesAsync(cnx, u.Societe, mouvement.Type!, mouvement.Sscc, emplacement.Code, ct);
        var typeStock = await TypeStockAsync(cnx, u.Societe, ct);
        switch (mouvement.Type)
        {
            case TypesMouvementStocks.MiseEnStock:
                var ecrit = await db.RangerAsync(cnx, new RangementAEcrire(u.Societe, compte.Login, typeStock, sscc, emplacement.Code,
                    AvecGroupage: false), ct);
                return new OperationStocks($"{ecrit.Unites} unité(s) mise(s) en stock en {emplacement.Formate}.",
                    await db.RecalculerStocksAsync(cnx, u.Societe, ecrit));
            default:
                // MSS : vers le dépôt surplus ; SVM : vers le dépôt principal (genereTransfertDepot)
                var surplus = mouvement.Type == TypesMouvementStocks.MiseEnStockSurplus;
                var (cle, libelle) = surplus
                    ? (ParametresTablette.DepotSurplus, "dépôt surplus")
                    : (ParametresTablette.DepotPrincipal, "dépôt principal");
                var depot = int.TryParse(await db.ParametreAsync(cnx, u.Societe, cle, ct), out var d) && d > 0
                    ? d
                    : throw new RefusAtelierException(NonParametre(cle, libelle));
                var code = (await db.ParametreAsync(cnx, u.Societe, ParametresStocks.MouvementTransfert, ct))?.Trim() is { Length: > 0 } c
                    ? c
                    : throw new RefusAtelierException(NonParametre(ParametresStocks.MouvementTransfert, "code mouvement des transferts"));
                var transfert = await db.TransfererDepotAsync(cnx, new TransfertStocksAEcrire(u.Societe, compte.Login, typeStock, code,
                    sscc, depot, emplacement.Code), ct);
                return new OperationStocks(
                    $"{transfert.Unites} unité(s) {(surplus ? "mise(s) en stock" : "transférée(s)")} au {libelle} ({depot}) en {emplacement.Formate}.",
                    await db.RecalculerStocksAsync(cnx, u.Societe, transfert));
        }
    }

    // Fonction 6 : unités de l'emplacement exact (le terminal les affiche toutes avant de transférer)
    public async Task<IReadOnlyList<UniteAtelier>> UnitesEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.TransfertEmplacement);
        var origine = await EmplacementExistantAsync(cnx, u.Societe, emplacement, ct);
        var unites = await db.UnitesEmplacementExactAsync(cnx, u.Societe, origine.Code, particularites.MaximumUnites, ct);
        if (unites.Count == 0) throw new RefusAtelierException("Emplacement vide ou non trouvé.");
        if (unites.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Plus de {particularites.MaximumUnites} unités dans l'emplacement {origine.Formate} : transférez-les en plusieurs fois (Mise en stock magasin).");
        return unites;
    }

    // Fonction 6 (genereTransfertEmplacement) : chaque unité doit être encore dans l'emplacement d'origine ; statuts 1 à 4
    // (écriture du socle)
    public async Task<OperationStocks> TransfererEmplacementAsync(TransfertEmplacementStocks transfert, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = (transfert.Sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").ToList();
        if (sscc.Count == 0) throw new RefusAtelierException("Aucune unité à transférer.");
        if (sscc.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} unités par transfert.");
        if (ReglesDeclarationStocks.Doublon(sscc) is { } doublon) throw new RefusAtelierException(ReglesCodeBarre.UniteEnDouble, doublon);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsStocks.TransfertEmplacement);
        var origine = await EmplacementExistantAsync(cnx, u.Societe, transfert.Origine, ct);
        var destination = await EmplacementExistantAsync(cnx, u.Societe, transfert.Destination, ct);
        if (origine.Code == destination.Code)
            throw new RefusAtelierException("Les emplacements d'origine et de destination sont identiques.");
        var lues = (await db.UnitesAsync(cnx, u.Societe, sscc, ct)).ToDictionary(x => x.Sscc.Trim(), StringComparer.Ordinal);
        foreach (var s in sscc)
        {
            if (!lues.TryGetValue(s, out var unite)) throw new RefusAtelierException($"L'unité {s} n'existe pas.", s);
            if (unite.Emplacement.Trim() != origine.Code)
                throw new RefusAtelierException($"L'unité {s} n'est plus dans l'emplacement {origine.Formate} : relisez l'emplacement.", s);
        }
        var ecrit = await db.RangerAsync(cnx, new RangementAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct), sscc,
            destination.Code, AvecGroupage: false), ct);
        return new OperationStocks($"{ecrit.Unites} unité(s) transférée(s) de {origine.Formate} en {destination.Formate}.",
            await db.RecalculerStocksAsync(cnx, u.Societe, ecrit));
    }

    // Contrôle MSP / MSS / SVM (controleSSCC) : SSCC nettoyés (SSCC court complété par la partie fixe), uniques, au plus le maximum de la version ;
    // unités existantes, puis règles du type dans l'ordre du scan
    private async Task<(IReadOnlyList<UniteAtelier> Unites, List<string> Sscc)> UnitesMouvementControleesAsync(OdbcConnection cnx,
        int societe, string type, IReadOnlyList<string>? saisie, string emplacement, CancellationToken ct)
    {
        var sscc = await SsccAsync(cnx, societe, saisie, ct);
        if (sscc.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} unités par opération.");
        var depotSurplus = type == TypesMouvementStocks.TransfertSurplus
            ? int.TryParse(await db.ParametreAsync(cnx, societe, ParametresTablette.DepotSurplus, ct), out var d) ? d : 0
            : 0;
        if (type == TypesMouvementStocks.TransfertSurplus && depotSurplus <= 0)
            throw new RefusAtelierException(NonParametre(ParametresTablette.DepotSurplus, "dépôt surplus"));
        var lues = (await db.UnitesAsync(cnx, societe, sscc, ct)).ToDictionary(x => x.Sscc.Trim(), StringComparer.Ordinal);
        var unites = new List<UniteAtelier>();
        foreach (var s in sscc)
        {
            if (!lues.TryGetValue(s, out var unite)) throw new RefusAtelierException($"L'unité {s} n'existe pas.", s);
            if (ReglesMouvementsStocks.Refus(type, unite, emplacement, depotSurplus) is { } refus) throw new RefusAtelierException(refus, s);
            unites.Add(unite);
        }
        return (unites, sscc);
    }

    // SSCC saisis : nettoyés, au moins un, SSCC court complété par la partie fixe, uniques, 18 caractères au plus
    private async Task<List<string>> SsccAsync(OdbcConnection cnx, int societe, IReadOnlyList<string>? saisie, CancellationToken ct)
    {
        var saisis = (saisie ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").ToList();
        if (saisis.Count == 0) throw new RefusAtelierException(ReglesDeclarationStocks.AucuneUnite);
        var partieFixe = saisis.Any(s => s.Length == ReglesConsultationStocks.LongueurSsccCourt)
            ? await db.ParametreAsync(cnx, societe, ParametresStocks.PartieFixeSscc, ct)
            : null;
        var sscc = saisis.Select(s => ReglesConsultationStocks.Sscc(s, partieFixe)).ToList();
        if (ReglesDeclarationStocks.Doublon(sscc) is { } doublon) throw new RefusAtelierException(ReglesCodeBarre.UniteEnDouble, doublon);
        if (sscc.FirstOrDefault(s => s.Length > ReglesConsultationStocks.LongueurSscc) is { } tropLong)
            throw new RefusAtelierException(ReglesCodeBarre.SsccIncorrect, tropLong);
        return sscc;
    }

    private async Task<EmplacementAtelier> EmplacementExistantAsync(OdbcConnection cnx, int societe, string? code, CancellationToken ct)
    {
        code = (code ?? "").Trim();
        if (code == "") throw new RefusAtelierException("L'emplacement doit être saisi.");
        if (code.Length > ReglesConsultationCommunes.LongueurEmplacement)
            throw new RefusAtelierException($"L'emplacement fait au plus {ReglesConsultationCommunes.LongueurEmplacement} caractères.");
        return await db.EmplacementAsync(cnx, societe, code, ct) ?? throw new RefusAtelierException($"Emplacement {code} inexistant.");
    }

    private async Task<string> TypeStockAsync(OdbcConnection cnx, int societe, CancellationToken ct) =>
        (await db.ParametreAsync(cnx, societe, ParametresTablette.TypeStockProduitsFinis, ct))?.Trim() is { Length: > 0 } t
            ? t
            : throw new RefusAtelierException(NonParametre(ParametresTablette.TypeStockProduitsFinis, "type de stock des produits finis"));

    // ---------- Lot SA4 : sortie de stock - prépa ----------

    public async Task<OprStocks> OprAsync(int opr, string article = "", CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (opr <= 0) throw new RefusAtelierException("Le n° d'OPR doit être saisi.");
        article = (article ?? "").Trim().ToUpperInvariant();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.SortiePrepa);
        var lu = await LireOprAsync(cnx, u.Societe, opr, article, ct);
        if (lu is null || (lu.Lignes.Count == 0 && article == "")) throw new RefusAtelierException("OPR non trouvé ou aucune ligne restante.");
        if (lu.Lignes.Count == 0) throw new RefusAtelierException("L'article n'est dans aucun OPR.");
        // StocksArticles PETREL : commentaires de l'OPR pas montrés à la préparation (ils le restent au conditionnement)
        return particularites.CommentairesOprEnPrepa ? lu : lu with { Commentaires = "" };
    }

    // getOpr / PETgetOpr : ordre des lignes et présentation des commentaires de la version
    private async Task<OprStocks?> LireOprAsync(OdbcConnection cnx, int societe, int opr, string article, CancellationToken ct) =>
        await db.OprAsync(cnx, societe, opr, article, await TypeStockAsync(cnx, societe, ct),
            await DepotParametreAsync(cnx, societe, ParametresTablette.DepotPrincipal, "dépôt principal", ct),
            new PresentationOpr(particularites.OprParCommande, particularites.CommentairesOprSurLignes), ct);

    public async Task<IReadOnlyList<StockArticleStocks>> StockArticleAsync(string article, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        article = (article ?? "").Trim();
        if (article == "") throw new RefusAtelierException("L'article doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.SortiePrepa);
        return await db.StockArticleAsync(cnx, u.Societe, article, await TypeStockAsync(cnx, u.Societe, ct), ct);
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerPrepaAsync(ControlePrepa controle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.SortiePrepa);
        var (unites, _, _) = await UnitesPrepaControleesAsync(cnx, u.Societe, controle.Opr, controle.Ligne, controle.Sscc,
            await TypeStockAsync(cnx, u.Societe, ct), ct);
        return unites;
    }

    // generePrepa : contrôles refaits, dépôt principal, emplacement de préparation, code mouvement des transferts
    public async Task<OperationStocks> PreparerAsync(PrepaStocks prepa, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsStocks.SortiePrepa);
        var typeStock = await TypeStockAsync(cnx, u.Societe, ct);
        var (unites, sscc, ligne) = await UnitesPrepaControleesAsync(cnx, u.Societe, prepa.Opr, prepa.Ligne, prepa.Sscc, typeStock, ct);
        var depot = await DepotParametreAsync(cnx, u.Societe, ParametresTablette.DepotPrincipal, "dépôt principal", ct);
        var emplacement = await TexteParametreAsync(cnx, u.Societe, ParametresStocks.EmplacementPrepa, "emplacement de préparation", ct);
        var code = await TexteParametreAsync(cnx, u.Societe, ParametresStocks.MouvementTransfert, "code mouvement des transferts", ct);
        List<(int, string)> ofADeclarer = [.. unites.Where(x => x.Statut.Trim() == "0").Select(x => (x.NumeroOf, x.CleOf.Trim())).Distinct()];
        var ecrite = await db.PreparerAsync(cnx, new PrepaAEcrire(u.Societe, compte.Login, typeStock, code, prepa.Opr, ligne, prepa.Ligne,
            sscc, depot, emplacement), ofADeclarer, ct);
        var m = ecrite.Mouvement;
        return new OperationStocks(
            $"{m.Unites} unité(s) préparée(s) sur l'OPR {prepa.Opr} ({m.Quantite:N0} ex.)"
            + (ecrite.Declarees > 0 ? $", dont {ecrite.Declarees} déclarée(s) au passage." : "."),
            await db.RecalculerStocksAsync(cnx, u.Societe, m));
    }

    // Contrôle PREP (controleSSCC) : ligne d'OPR existante et non livrée ; SSCC nettoyés, uniques, au plus le maximum de la version ; unités
    // existantes ; statut, DLU, article de la ligne ; statut 0 : OF de la commande de la ligne (AB0020)
    private async Task<(IReadOnlyList<UniteAtelier> Unites, List<string> Sscc, LigneOprLue Ligne)> UnitesPrepaControleesAsync(
        OdbcConnection cnx, int societe, int opr, int numeroLigne, IReadOnlyList<string>? saisie, string typeStock, CancellationToken ct)
    {
        var ligne = await db.LigneOprAsync(cnx, societe, opr, numeroLigne, ct)
                    ?? throw new RefusAtelierException("La ligne d'OPR n'existe plus : relisez l'OPR.");
        if (ligne.Livree) throw new RefusAtelierException("La ligne d'OPR est déjà livrée.");
        var sscc = await SsccAsync(cnx, societe, saisie, ct);
        if (sscc.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} unités par préparation.");
        var lues = (await db.UnitesAsync(cnx, societe, sscc, ct)).ToDictionary(x => x.Sscc.Trim(), StringComparer.Ordinal);
        var dlu = await db.DluAsync(cnx, societe, typeStock, sscc, ct);
        var aujourdhui = ReglesDeclaration.Aaaammjj(DateOnly.FromDateTime(DateTime.Now));
        var unites = new List<UniteAtelier>();
        foreach (var s in sscc)
        {
            if (!lues.TryGetValue(s, out var unite)) throw new RefusAtelierException($"L'unité {s} n'existe pas.", s);
            if (ReglesPrepa.Refus(s, unite.Statut, unite.Article, unite.Indice, dlu.GetValueOrDefault(s), ligne.Article, ligne.Indice,
                    aujourdhui) is { } refus)
                throw new RefusAtelierException(refus, s);
            if (unite.Statut.Trim() == "0"
                && await db.LigneFabricationAsync(cnx, null, societe, unite.NumeroOf, unite.CleOf.Trim(), unite.Article.Trim(),
                    unite.Indice.Trim(), ligne.Commande, ligne.CleCommande, ct) == 0)
                throw new RefusAtelierException(ReglesPrepa.Incoherence, s);
            unites.Add(unite);
        }
        return (unites, sscc, ligne);
    }

    // Paramètre texte obligatoire (emplacement, code mouvement) : refus clair s'il manque
    private async Task<string> TexteParametreAsync(OdbcConnection cnx, int societe, string cle, string libelle, CancellationToken ct) =>
        (await db.ParametreAsync(cnx, societe, cle, ct))?.Trim() is { Length: > 0 } t ? t : throw new RefusAtelierException(NonParametre(cle, libelle));

    // ---------- Lot SA5 : conditionnement ----------

    public async Task<ConditionnementOpr> ConditionnementAsync(int opr, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (opr <= 0) throw new RefusAtelierException("Le n° d'OPR doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Conditionnement);
        return await ConditionnementAsync(cnx, u.Societe, opr, ct);
    }

    public async Task<ContenuCarton> ContenuCartonAsync(string code, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (opr, numero) = CodesCarton.Lire(code) ?? throw new RefusAtelierException("Code de carton incorrect (OPR sur 6 chiffres et carton sur 4).");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Conditionnement);
        var conditionnement = await ConditionnementAsync(cnx, u.Societe, opr, ct);
        var carton = conditionnement.Cartons.FirstOrDefault(c => c.Numero == numero) ?? throw new RefusAtelierException("Le carton n'existe pas.");
        return new ContenuCarton(conditionnement.Opr, carton);
    }

    // Type de carton : seulement pour une version à cartons typés (StocksArticles PETREL) ; 0 = aucun
    public async Task<OperationStocks> NouveauCartonAsync(int opr, int matiere = 0, CancellationToken ct = default)
    {
        var (u, compte, cnx) = await ConditionnerAsync(opr, ct);
        await using (cnx)
        {
            int? type = null;
            if (particularites.TypesCarton)
            {
                if (matiere != 0 && (await db.TypesCartonAsync(cnx, u.Societe, ct)).All(t => t.Code != matiere))
                    throw new RefusAtelierException("Type de carton inconnu : choisissez-le dans la liste.");
                type = matiere;
            }
            else if (matiere != 0) throw new RefusAtelierException("Cette application ne gère pas de types de carton.");
            var numero = await db.NouveauCartonAsync(cnx, u.Societe, opr, compte.Login, type, ct);
            return new OperationStocks($"Carton {numero} créé sur l'OPR {opr}.", []);
        }
    }

    public async Task<IReadOnlyList<TypeCarton>> TypesCartonAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Conditionnement);
        if (!particularites.TypesCarton) return [];
        return [.. await db.TypesCartonAsync(cnx, u.Societe, ct), ReglesConditionnement.Aucun];
    }

    // PETclotureOPR : contrôles, puis courriel aux assistantes des commandes (expéditeur : celui de la société, FAC010) ; la
    // clôture n'écrit rien en base, un courriel qui ne part pas n'annule donc rien (avertissement)
    public async Task<OperationStocks> CloturerOprAsync(ClotureOpr cloture, CancellationToken ct = default)
    {
        if (!particularites.ClotureOpr) throw new RefusAtelierException("Cette application ne clôture pas les OPR.");
        var (u, compte, cnx) = await ConditionnerAsync(cloture.Opr, ct);
        await using (cnx)
        {
            var (ouverts, nonConditionnees, aPreparer) = await db.EtatClotureOprAsync(cnx, u.Societe, cloture.Opr, ct);
            if (ReglesClotureOpr.Refus(ouverts, nonConditionnees, aPreparer) is { } refus) throw new RefusAtelierException(refus);
            var (lues, client, lignes) = await db.CourrielClotureOprAsync(cnx, u.Societe, cloture.Opr, ct);
            var adresses = ReglesClotureOpr.Adresses(lues);
            var message = $"OPR {cloture.Opr} clôturé.";
            if (adresses.Count == 0) return new OperationStocks(message, ["Aucune assistante à prévenir (adresse absente du profil de l'OPR)."]);
            var operateur = compte.Nom.Trim() is { Length: > 0 } nom ? nom : compte.Login;
            // Messagerie indisponible (non paramétrée, désactivée) : rien n'est tenté, rien n'est tracé (comme l'ARC)
            var etat = await messagerie.EtatAsync(u.Societe, null, ct);
            if (!etat.Disponible) return new OperationStocks(message, [$"Courriel à l'assistante non envoyé : {etat.Raison}"]);
            var courriel = new MessageBrouillon(adresses, [], ReglesClotureOpr.Objet(cloture.Opr),
                ReglesClotureOpr.Texte(cloture.Opr, operateur, client, lignes), []);
            try
            {
                await messagerie.EnvoyerAsync(u.Societe, courriel, null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await TracerClotureOprAsync(u.Societe, compte.Login, cloture.Opr, courriel, StatutsEnvoi.Echec, etat, ex.Message);
                return new OperationStocks(message, [$"Courriel à l'assistante non envoyé : {ex.Message}"]);
            }
            await TracerClotureOprAsync(u.Societe, compte.Login, cloture.Opr, courriel,
                etat.Redirection is null ? StatutsEnvoi.Envoye : StatutsEnvoi.Test, etat, "");
            return new OperationStocks($"{message} Courriel envoyé à {string.Join(", ", adresses)}"
                + (etat.Redirection is { } r ? $" (redirigé vers {r})." : "."), []);
        }
    }

    // Journal des envois (ENV100, type OPR, n° d'OPR en ENNDOC, sans PDF) ; le journal ne fait jamais échouer la clôture
    private async Task TracerClotureOprAsync(int societe, string login, int opr, MessageBrouillon courriel, string statut,
        EtatMessagerie etat, string erreur)
    {
        try
        {
            await journalEnvois.EcrireAsync([new EnvoiDocument(societe, Guid.NewGuid().ToString("N"), login.Length > 10 ? login[..10] : login,
                TypesEnvoi.ClotureOpr, 0, "", 0, 0, CanauxEnvoi.Smtp, statut, etat.Expediteur, courriel.Destinataires, courriel.Copies,
                etat.Redirection ?? "", courriel.Objet, erreur, "", null, opr)], CancellationToken.None);
        }
        catch (Exception ex)
        {
            journal.LogWarning(ex, "Journal des envois (ENV100) non écrit pour la clôture de l'OPR {Opr}", opr);
        }
    }

    public async Task<decimal> PoidsCartonAsync(CartonOpr carton, CancellationToken ct = default)
    {
        var (u, _, cnx) = await ConditionnerAsync(carton.Opr, ct);
        await using (cnx)
        {
            await CartonAsync(cnx, u.Societe, carton.Opr, carton.Carton, ouvertExige: false, ct);
            if (!particularites.TypesCarton) return 0;
            var (unites, vide) = await db.PoidsCartonAsync(cnx, u.Societe, carton.Opr, carton.Carton, ct);
            return ReglesConditionnement.PoidsPropose(unites, vide);
        }
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerCartonAsync(UnitesCarton unites, CancellationToken ct = default)
    {
        var (u, _, cnx) = await ConditionnerAsync(unites.Opr, ct);
        await using (cnx)
        {
            await CartonAsync(cnx, u.Societe, unites.Opr, unites.Carton, ouvertExige: true, ct);
            var (lues, _) = await UnitesCartonControleesAsync(cnx, u.Societe, unites, ct);
            return lues;
        }
    }

    public async Task<OperationStocks> AjouterUnitesAsync(UnitesCarton unites, CancellationToken ct = default)
    {
        var (u, _, cnx) = await ConditionnerAsync(unites.Opr, ct);
        await using (cnx)
        {
            await CartonAsync(cnx, u.Societe, unites.Opr, unites.Carton, ouvertExige: true, ct);
            var (_, sscc) = await UnitesCartonControleesAsync(cnx, u.Societe, unites, ct);
            var faites = await db.AjouterUnitesAsync(cnx, u.Societe, unites.Opr, unites.Carton, sscc, ct);
            return new OperationStocks($"{faites} unité(s) ajoutée(s) au carton {unites.Carton}.", []);
        }
    }

    public async Task<OperationStocks> RetirerUnitesAsync(UnitesCarton unites, CancellationToken ct = default)
    {
        var sscc = (unites.Sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").Distinct(StringComparer.Ordinal).ToList();
        if (sscc.Count == 0) throw new RefusAtelierException("Le carton n'a pas été modifié.");
        if (sscc.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} unités à la fois.");
        var (u, _, cnx) = await ConditionnerAsync(unites.Opr, ct);
        await using (cnx)
        {
            await CartonAsync(cnx, u.Societe, unites.Opr, unites.Carton, ouvertExige: true, ct);
            var faites = await db.RetirerUnitesAsync(cnx, u.Societe, unites.Opr, unites.Carton, sscc, ct);
            return new OperationStocks($"{faites} unité(s) retirée(s) du carton {unites.Carton}.", []);
        }
    }

    public async Task<OperationStocks> SupprimerCartonAsync(CartonOpr carton, CancellationToken ct = default)
    {
        var (u, _, cnx) = await ConditionnerAsync(carton.Opr, ct);
        await using (cnx)
        {
            await CartonAsync(cnx, u.Societe, carton.Opr, carton.Carton, ouvertExige: false, ct);
            var unites = await db.SupprimerCartonAsync(cnx, u.Societe, carton.Opr, carton.Carton, ct);
            return new OperationStocks($"Carton {carton.Carton} supprimé ; {unites} unité(s) remise(s) en préparation.", []);
        }
    }

    public async Task<OperationStocks> CloturerCartonAsync(ClotureCarton cloture, CancellationToken ct = default)
    {
        if (ReglesConditionnement.RefusPoids(cloture.Poids) is { } refusPoids) throw new RefusAtelierException(refusPoids);
        var (u, _, cnx) = await ConditionnerAsync(cloture.Opr, ct);
        await using (cnx)
        {
            var c = await CartonAsync(cnx, u.Societe, cloture.Opr, cloture.Carton, ouvertExige: true, ct);
            if (c.Unites.Count == 0) throw new RefusAtelierException($"Le carton {c.Numero} est vide.");
            // StocksArticles PETREL : hauteur exigée pour une palette, écrite (0 pour un carton)
            decimal? hauteur = null;
            if (particularites.TypesCarton)
            {
                if (ReglesConditionnement.RefusHauteur(c.Palette, cloture.HauteurPalette) is { } refusHauteur)
                    throw new RefusAtelierException(refusHauteur);
                hauteur = c.Palette ? cloture.HauteurPalette : 0m;
            }
            await db.FermerCartonAsync(cnx, u.Societe, cloture.Opr, cloture.Carton, cloture: true, cloture.Poids, hauteur, ct);
            return new OperationStocks($"Carton {cloture.Carton} clôturé ({cloture.Poids:0.###} kg"
                + (hauteur is > 0 ? $", hauteur {hauteur:0.###}" : "") + ").",
                await EtiquetteContenuAsync(cnx, u, cloture.Opr, cloture.Carton, ct));
        }
    }

    public async Task<OperationStocks> OuvrirCartonAsync(CartonOpr carton, CancellationToken ct = default)
    {
        var (u, _, cnx) = await ConditionnerAsync(carton.Opr, ct);
        await using (cnx)
        {
            await CartonAsync(cnx, u.Societe, carton.Opr, carton.Carton, ouvertExige: false, ct);
            await db.FermerCartonAsync(cnx, u.Societe, carton.Opr, carton.Carton, cloture: false, 0,
                particularites.TypesCarton ? 0m : null, ct);
            return new OperationStocks($"Carton {carton.Carton} ouvert.", []);
        }
    }

    // Étiquette carton (editeEtiquetteCarton), à la demande ; PDF déposé sur l'IFS
    public async Task<OperationStocks> EditerEtiquetteCartonAsync(CartonOpr demande, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (demande.Opr <= 0) throw new RefusAtelierException("Le n° d'OPR doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Conditionnement);
        var conditionnement = await ConditionnementAsync(cnx, u.Societe, demande.Opr, ct);
        if (conditionnement.Cartons.All(c => c.Numero != demande.Carton)) throw new RefusAtelierException("Le carton n'existe pas.");
        var (format, dossier) = await FormatEtiquetteAsync(cnx, u.Societe, u.NomSociete, ct);
        var code = CodesCarton.Code(demande.Opr, demande.Carton);
        var pdf = EtiquettesCarton.Carton(format, conditionnement.Opr, demande.Carton);
        return await db.EcrireIfsAsync(cnx, $"{dossier}/{code}-{Horodatage()}.pdf", pdf, ct)
            ? new OperationStocks($"Étiquette du carton {demande.Carton} envoyée.", [])
            : throw new RefusAtelierException($"L'étiquette du carton {demande.Carton} n'a pas pu être déposée dans {dossier} : prévenez le service informatique.");
    }

    // Étiquette de contenu (editeEtiquetteContenu), après la clôture : un échec n'annule pas la clôture (avertissement)
    private async Task<IReadOnlyList<string>> EtiquetteContenuAsync(OdbcConnection cnx, UtilisateurConnecte u, int opr, int numero,
        CancellationToken ct)
    {
        try
        {
            var carton = (await db.CartonsAsync(cnx, u.Societe, opr, ct)).FirstOrDefault(c => c.Numero == numero);
            if (carton is null) return [];
            var (format, dossier) = await FormatEtiquetteAsync(cnx, u.Societe, u.NomSociete, ct);
            var pdf = EtiquettesCarton.Contenu(format, opr, numero, EtiquettesCarton.Contenus(carton, particularites.EtiquetteRefClient), DateOnly.FromDateTime(DateTime.Now));
            if (await db.EcrireIfsAsync(cnx, $"{dossier}/Contenu-{CodesCarton.Code(opr, numero)}-{Horodatage()}.pdf", pdf, ct)) return [];
        }
        catch (RefusAtelierException ex)
        {
            return [$"Étiquette de contenu non éditée : {ex.Message}"];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [$"Étiquette de contenu non éditée ({ex.GetType().Name}) : prévenez le service informatique."];
        }
        return ["Étiquette de contenu non déposée sur l'IFS : prévenez le service informatique."];
    }

    // Format des étiquettes carton et dossier de l'IFS (paramètres de la société ; expéditeur : nom de la société à défaut)
    private async Task<(FormatEtiquette Format, string Dossier)> FormatEtiquetteAsync(OdbcConnection cnx, int societe, string nomSociete,
        CancellationToken ct)
    {
        var dossier = (await TexteParametreAsync(cnx, societe, ParametresStocks.DossierEtiquettesCarton, "dossier des étiquettes carton", ct))
            .TrimEnd('/');
        var largeur = int.TryParse(await db.ParametreAsync(cnx, societe, ParametresStocks.LargeurEtiquetteCarton, ct), out var l) && l > 0 ? l : 100;
        var hauteur = int.TryParse(await db.ParametreAsync(cnx, societe, ParametresStocks.HauteurEtiquetteCarton, ct), out var h) && h > 0 ? h : 100;
        var expediteur = (await db.ParametreAsync(cnx, societe, ParametresStocks.Expediteur, ct))?.Trim() is { Length: > 0 } e ? e : nomSociete;
        var ville = (await db.ParametreAsync(cnx, societe, ParametresStocks.VilleExpediteur, ct))?.Trim() ?? "";
        return (new FormatEtiquette(expediteur, ville, largeur, hauteur), dossier);
    }

    // Suffixe des noms de fichiers (le PHP ajoutait microtime()) : deux étiquettes du même carton ne s'écrasent pas
    private static string Horodatage() => DateTime.Now.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture);

    // Fonction 7 : session, droit de conditionnement, OPR existant et non livré ; la connexion ouverte est rendue à l'appelant
    private async Task<(UtilisateurConnecte U, CompteAtelier Compte, OdbcConnection Cnx)> ConditionnerAsync(int opr, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        if (opr <= 0) throw new RefusAtelierException("Le n° d'OPR doit être saisi.");
        var cnx = await db.OuvrirAsync(ct);
        try
        {
            var compte = await CompteAsync(cnx, u, ct);
            Exiger(compte, DroitsStocks.Conditionnement);
            var statut = await db.StatutOprAsync(cnx, u.Societe, opr, ct) ?? throw new RefusAtelierException("OPR non trouvé.");
            if (statut == "4") throw new RefusAtelierException("L'OPR est livré.");
            return (u, compte, cnx);
        }
        catch
        {
            await cnx.DisposeAsync();
            throw;
        }
    }

    // Carton de l'OPR (avec ses unités), état contrôlé
    private async Task<CartonStocks> CartonAsync(OdbcConnection cnx, int societe, int opr, int numero, bool ouvertExige, CancellationToken ct)
    {
        var carton = (await db.CartonsAsync(cnx, societe, opr, ct)).FirstOrDefault(c => c.Numero == numero);
        if (ReglesConditionnement.RefusCarton(carton, ouvertExige) is { } refus) throw new RefusAtelierException(refus);
        return carton!;
    }

    // Contrôle COL (controleSSCC) : SSCC nettoyés, uniques, au plus le maximum de la version ; unités existantes, préparées sur l'OPR
    private async Task<(IReadOnlyList<UniteAtelier> Unites, List<string> Sscc)> UnitesCartonControleesAsync(OdbcConnection cnx,
        int societe, UnitesCarton demande, CancellationToken ct)
    {
        var sscc = await SsccAsync(cnx, societe, demande.Sscc, ct);
        if (sscc.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} unités à la fois.");
        var lues = (await db.UnitesAsync(cnx, societe, sscc, ct)).ToDictionary(x => x.Sscc.Trim(), StringComparer.Ordinal);
        var unites = new List<UniteAtelier>();
        foreach (var s in sscc)
        {
            if (!lues.TryGetValue(s, out var unite)) throw new RefusAtelierException($"L'unité {s} n'existe pas.", s);
            if (ReglesConditionnement.Refus(s, unite.Statut, unite.NumeroOpr, demande.Opr) is { } refus) throw new RefusAtelierException(refus, s);
            unites.Add(unite);
        }
        return (unites, sscc);
    }

    // En-tête de l'OPR (lignes non livrées, getOpr), statut et cartons
    private async Task<ConditionnementOpr> ConditionnementAsync(OdbcConnection cnx, int societe, int opr, CancellationToken ct)
    {
        var statut = await db.StatutOprAsync(cnx, societe, opr, ct) ?? throw new RefusAtelierException("OPR non trouvé.");
        var entete = await LireOprAsync(cnx, societe, opr, "", ct) ?? throw new RefusAtelierException("OPR non trouvé.");
        return new ConditionnementOpr(entete, statut == "4", await db.CartonsAsync(cnx, societe, opr, ct))
        {
            TypesCarton = particularites.TypesCarton,
            ClotureOpr = particularites.ClotureOpr,
        };
    }

    // ---------- Lot SA6 : sortie destruction ----------

    public async Task<IReadOnlyList<UniteAtelier>> ControlerSortieAsync(SortieStocks sortie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Destruction);
        var (unites, _) = await UnitesSortieControleesAsync(cnx, u.Societe, sortie.Sscc, ct);
        return unites;
    }

    // genereSortie : type et n° de bon contrôlés, code mouvement de la société, contrôles SOR refaits
    public async Task<OperationStocks> SortirAsync(SortieStocks sortie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (parametre, libelle) = ReglesSortie.Code(sortie.Type ?? "") ?? throw new RefusAtelierException("Choisissez Sortie ou Destruction.");
        if (ReglesSortie.RefusBon(sortie.Bon) is { } refusBon) throw new RefusAtelierException(refusBon);
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Destruction);
        var (_, sscc) = await UnitesSortieControleesAsync(cnx, u.Societe, sortie.Sscc, ct);
        var code = await TexteParametreAsync(cnx, u.Societe, parametre, $"code mouvement de {libelle}", ct);
        var ecrit = await db.SortirAsync(cnx, new SortieAEcrire(u.Societe, await TypeStockAsync(cnx, u.Societe, ct), code,
            (sortie.Bon ?? "").Trim(), sscc), ct);
        return new OperationStocks($"{ecrit.Unites} unité(s) en {libelle} ({ecrit.Quantite:N0} ex.).",
            await db.RecalculerStocksAsync(cnx, u.Societe, ecrit));
    }

    // Contrôle SOR (controleSSCC) : SSCC nettoyés, uniques, au plus le maximum de la version ; unités existantes, statut 1 ou 2
    private async Task<(IReadOnlyList<UniteAtelier> Unites, List<string> Sscc)> UnitesSortieControleesAsync(OdbcConnection cnx,
        int societe, IReadOnlyList<string>? saisie, CancellationToken ct)
    {
        var sscc = await SsccAsync(cnx, societe, saisie, ct);
        if (sscc.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} unités à la fois.");
        var lues = (await db.UnitesAsync(cnx, societe, sscc, ct)).ToDictionary(x => x.Sscc.Trim(), StringComparer.Ordinal);
        var unites = new List<UniteAtelier>();
        foreach (var s in sscc)
        {
            if (!lues.TryGetValue(s, out var unite)) throw new RefusAtelierException($"L'unité {s} n'existe pas.", s);
            if (ReglesSortie.Refus(s, unite.Statut) is { } refus) throw new RefusAtelierException(refus, s);
            unites.Add(unite);
        }
        return (unites, sscc);
    }

    // ---------- Lot SA6 : inventaire SSCC ----------

    public async Task<EmplacementAtelier> ControlerInventaireAsync(int inventaire, string emplacement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (inventaire <= 0) throw new RefusAtelierException("L'inventaire doit être renseigné.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Inventaire);
        if (!await db.InventaireEnCoursAsync(cnx, u.Societe, inventaire, ct)) throw new RefusAtelierException("Inventaire non trouvé ou soldé.");
        return await EmplacementExistantAsync(cnx, u.Societe, emplacement, ct);
    }

    public async Task<OperationStocks> PointerAsync(PointageInventaire pointage, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (pointage.Inventaire <= 0) throw new RefusAtelierException("L'inventaire doit être renseigné.");
        var saisis = (pointage.Sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").ToList();
        if (saisis.Count == 0) throw new RefusAtelierException("Au moins un SSCC doit être saisi.");
        if (saisis.Count > particularites.MaximumUnites)
            throw new RefusAtelierException($"Au plus {particularites.MaximumUnites} SSCC à la fois.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsStocks.Inventaire);
        if (!await db.InventaireEnCoursAsync(cnx, u.Societe, pointage.Inventaire, ct)) throw new RefusAtelierException("Inventaire non trouvé ou soldé.");
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, pointage.Emplacement, ct);
        var partieFixe = saisis.Any(s => s.Length == ReglesConsultationStocks.LongueurSsccCourt)
            ? await db.ParametreAsync(cnx, u.Societe, ParametresStocks.PartieFixeSscc, ct)
            : null;
        var sscc = new List<string>();
        foreach (var s in saisis)
            sscc.Add(ReglesInventaire.Sscc(s, partieFixe) ?? throw new RefusAtelierException(ReglesCodeBarre.SsccIncorrect, s));
        if (ReglesDeclarationStocks.Doublon(sscc) is { } doublon) throw new RefusAtelierException("Le n° SSCC doit être unique.", doublon);
        var faits = await db.PointerAsync(cnx, u.Societe, pointage.Inventaire, emplacement.Code, sscc, ct);
        return new OperationStocks($"{faits} SSCC pointé(s) en {emplacement.Formate} sur l'inventaire {pointage.Inventaire}.", []);
    }

    // Dépôt paramétré (DEPOTPRINCIPAL, DEPOTSURPLUS) : refus clair s'il manque
    private async Task<int> DepotParametreAsync(OdbcConnection cnx, int societe, string cle, string libelle, CancellationToken ct) =>
        int.TryParse(await db.ParametreAsync(cnx, societe, cle, ct), out var d) && d > 0
            ? d
            : throw new RefusAtelierException(NonParametre(cle, libelle));

    // Contrôle MES (controleSSCC) : SSCC nettoyés (SSCC court complété par la partie fixe), uniques ; ligne d'OF existante ;
    // unités existantes, déclarées, de l'article et de l'OF de la ligne
    private async Task<(IReadOnlyList<UniteAtelier> Unites, List<string> Sscc, ArticleOf Ligne)> ControlerAsync(OdbcConnection cnx,
        int societe, ControleDeclaration controle, CancellationToken ct)
    {
        var saisis = (controle.Sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").ToList();
        if (saisis.Count == 0) throw new RefusAtelierException(ReglesDeclarationStocks.AucuneUnite);
        var partieFixe = saisis.Any(s => s.Length == ReglesConsultationStocks.LongueurSsccCourt)
            ? await db.ParametreAsync(cnx, societe, ParametresStocks.PartieFixeSscc, ct)
            : null;
        var sscc = saisis.Select(s => ReglesConsultationStocks.Sscc(s, partieFixe)).ToList();
        if (ReglesDeclarationStocks.Doublon(sscc) is { } doublon) throw new RefusAtelierException(ReglesCodeBarre.UniteEnDouble, doublon);
        if (sscc.FirstOrDefault(s => s.Length > ReglesConsultationStocks.LongueurSscc) is { } tropLong)
            throw new RefusAtelierException(ReglesCodeBarre.SsccIncorrect, tropLong);

        var cle = (controle.CleOf ?? "").Trim().ToUpperInvariant();
        if (controle.NumeroOf <= 0 || cle == "") throw new RefusAtelierException("L'OF doit être choisi.");
        var of = await db.ArticlesOfAsync(cnx, societe, controle.NumeroOf, cle, "", "", ct)
                 ?? throw new RefusAtelierException("Dossier non trouvé.");
        var ligne = of.Articles.FirstOrDefault(a => a.Ligne == controle.Ligne)
                    ?? throw new RefusAtelierException($"La ligne {controle.Ligne} n'est plus sur l'OF {controle.NumeroOf:00000}/{cle} : choisissez l'article à nouveau.");

        var lues = await db.UnitesAsync(cnx, societe, sscc, ct);
        if (ReglesDeclarationStocks.Refus(sscc, lues, ligne, controle.NumeroOf, cle) is { } refus)
            throw new RefusAtelierException(refus.Message, refus.Sscc);
        var parSscc = lues.ToDictionary(x => x.Sscc.Trim(), StringComparer.Ordinal);
        return (sscc.Select(s => parSscc[s]).ToList(), sscc, ligne);
    }

    private static string NonParametre(string cle, string libelle) =>
        $"Le {libelle} de la tablette n'est pas paramétré pour la société (paramètre {ParametresStocks.Domaine} / {cle}).";

    // Compte de la session : il doit encore exister dans USERS_TAB
    private async Task<CompteAtelier> CompteAsync(OdbcConnection cnx, UtilisateurConnecte u, CancellationToken ct) =>
        await db.CompteAsync(cnx, u.Profil, ct)
        ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");

    private static void Exiger(CompteAtelier compte, string droit)
    {
        if (!compte.Droits.Contains(droit))
            throw new AccesAtelierRefuseException(
                $"Cette fonction n'est pas autorisée à {compte.Login} ({StocksArticlesDb2.ColonnesDroits[droit]} de USERS_TAB).");
    }
}
