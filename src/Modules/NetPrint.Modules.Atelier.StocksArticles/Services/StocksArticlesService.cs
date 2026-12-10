using System.Data.Odbc;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Donnees;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Service serveur de la famille « Stocks articles » de la tablette (IStocksArticles), appelé par l'API de la famille. Session
// d'atelier exigée ; les droits AUTO_* sont relus et contrôlés à chaque appel.
// =====================================================================
internal sealed class StocksArticlesService(StocksArticlesDb2 db, IUtilisateurCourant utilisateur) : IStocksArticles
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
        if (!await db.ReediterEtiquetteAsync(cnx, u.Societe, sscc, ct))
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

        var lues = await db.UnitesDeclarationAsync(cnx, societe, sscc, ct);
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
