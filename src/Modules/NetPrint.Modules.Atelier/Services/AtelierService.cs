using System.Data.Odbc;
using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.Services;

// =====================================================================
// Service serveur de la tablette « Produits finis » (IAtelier), appelé par l'API du module. Session d'atelier exigée
// (connexion par USERS_TAB, claim « poste » = « atelier ») ; les droits AUTO_* sont relus et contrôlés à chaque appel.
// =====================================================================
internal sealed class AtelierService(AtelierDb2 db, IUtilisateurCourant utilisateur, ISocietes societes) : IAtelier
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        var depot = await DepotReceptionAsync(db, cnx, u.Societe, ct);
        var nomDepot = depot == 0 ? "" : await db.NomDepotAsync(cnx, u.Societe, depot, ct);
        var nomSociete = u.NomSociete != "" ? u.NomSociete : await societes.LireNomAsync(u.Societe, ct) ?? "";
        return new SessionAtelier(compte.Login, compte.Nom, u.Societe, nomSociete, depot, nomDepot, compte.Droits);
    }

    public async Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        sscc = (sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsAtelier.Consultation);
        return await db.FicheAsync(cnx, u.Societe, sscc, ct) ?? throw new RefusAtelierException("Unité inexistante.", sscc);
    }

    public async Task<IReadOnlyList<UniteControlee>> ControlerAsync(ControleUnites controle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(controle.Sscc);
        var droit = ControlesUnites.Droit(controle.Type)
                    ?? throw new RefusAtelierException($"Type de contrôle « {controle.Type} » inconnu.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), droit);
        return await ControlerAsync(cnx, u.Societe, sscc, controle.Type, ct);
    }

    // Déclaration de fabrication (GRAGenereSortieFab) : mêmes contrôles que le scan (type MES), un seul article d'un seul OF ;
    // dépôt principal, emplacement de mise en stock et type de stock des produits finis : paramètres de la société
    public async Task<DeclarationFaite> DeclarerFabricationAsync(DeclarationFabrication declaration, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(declaration.Sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.DeclarationFab);
        var unites = await ControlerAsync(cnx, u.Societe, sscc, TypesControle.DeclarationFab, ct);
        if (ReglesDeclaration.Refus(unites) is { } refus) throw new RefusAtelierException(refus.Message, refus.Sscc);

        var depot = int.TryParse(await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.DepotPrincipal, ct), out var d) ? d : 0;
        if (depot <= 0) throw new RefusAtelierException(NonParametre(ParametresAtelier.DepotPrincipal, "dépôt principal"));
        var typeStock = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.TypeStockProduitsFinis, ct)
                        ?? throw new RefusAtelierException(NonParametre(ParametresAtelier.TypeStockProduitsFinis, "type de stock des produits finis"));
        var emplacement = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementMiseEnStock, ct) ?? "";

        var p = unites[0];
        var ecrite = await db.DeclarerFabricationAsync(cnx, new DeclarationAEcrire(
            u.Societe, compte.Login, p.NumeroOf, p.CleOf, p.Article, p.Indice, [.. unites.Select(x => x.Sscc)], declaration.ASolder,
            depot, emplacement.Trim(), typeStock.Trim()), ct);
        return new DeclarationFaite(p.NumeroOf, p.CleOf, p.Article, p.Indice, unites.Count, ecrite.Quantite, ecrite.NumeroSortie,
            ecrite.Soldee, ecrite.Avertissements);
    }

    // Consultation d'une référence (getEmplacementsArticle) : lignes de stock produits finis, et leurs unités
    public async Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        article = (article ?? "").Trim();
        if (article == "") throw new RefusAtelierException("La référence doit être saisie.");
        if (article.Length > ReglesConsultation.LongueurArticle)
            throw new RefusAtelierException($"La référence fait au plus {ReglesConsultation.LongueurArticle} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsAtelier.Consultation);
        var typeStock = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.TypeStockProduitsFinis, ct)
                        ?? throw new RefusAtelierException(NonParametre(ParametresAtelier.TypeStockProduitsFinis, "type de stock des produits finis"));
        var lignes = await db.LignesStockAsync(cnx, u.Societe, typeStock.Trim(), article, ct);
        if (lignes.Count == 0) throw new RefusAtelierException("Article inexistant ou non trouvé en stock.");
        var unites = await db.UnitesStockAsync(cnx, u.Societe, article, ct);
        var principal = await EntierAsync(cnx, u.Societe, ParametresAtelier.DepotPrincipal, ct);
        var surplus = await EntierAsync(cnx, u.Societe, ParametresAtelier.DepotSurplus, ct);
        var p = lignes[0];
        return new StockReference(article, p.Designation, p.RefImprime, p.Client, principal, surplus,
            [.. lignes.Select(l => new StockEmplacement(l.Depot, l.NomDepot, l.Lot, l.Indice, l.Emplacement, l.Quantite, l.NombreUnites,
                [.. unites[(l.Depot, l.Emplacement, l.NumeroOf, l.CleOf, l.Indice)]]))]);
    }

    // Consultation d'un emplacement (getUnitesEmplacements) : la saisie est le début du code
    public async Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        emplacement = (emplacement ?? "").Trim();
        if (emplacement == "") throw new RefusAtelierException("L'emplacement doit être saisi.");
        if (emplacement.Length > ReglesConsultation.LongueurEmplacement)
            throw new RefusAtelierException($"L'emplacement fait au plus {ReglesConsultation.LongueurEmplacement} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsAtelier.Consultation);
        var unites = await db.UnitesEmplacementAsync(cnx, u.Societe, emplacement, ReglesConsultation.MaximumUnitesEmplacement, ct);
        if (unites.Count == 0) throw new RefusAtelierException("Emplacement vide ou non trouvé.");
        var limite = unites.Count > ReglesConsultation.MaximumUnitesEmplacement;
        return new ContenuEmplacement(emplacement, [.. unites.Take(ReglesConsultation.MaximumUnitesEmplacement)], limite);
    }

    // Réédition de l'étiquette (GRAediteEtiquetteSSCC) : unité existante ; profil d'impression de l'opérateur, sinon de la société
    public async Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        sscc = (sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        if (sscc.Length > ReglesConsultation.LongueurSscc) throw new RefusAtelierException($"Unité {sscc} trop longue pour l'étiquette.", sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.Consultation);
        if (await db.PremierAbsentAsync(cnx, u.Societe, [sscc], ct) is not null)
            throw new RefusAtelierException("Unité inexistante.", sscc);
        var profil = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.ProfilImpression, ct, compte.Login) ?? "";
        if (!await db.ReediterEtiquetteAsync(cnx, u.Societe, sscc, profil, ct))
            throw new RefusAtelierException("Erreur lors de l'appel de l'édition : réessayez ou prévenez le service informatique.", sscc);
        return $"Étiquette de l'unité {sscc} envoyée.";
    }

    private async Task<int> EntierAsync(OdbcConnection cnx, int societe, string cle, CancellationToken ct) =>
        int.TryParse(await db.ParametreAsync(cnx, societe, cle, ct), out var n) ? n : 0;

    // Contrôle PPGcontroleSSCC : existence, puis règles du type ; unités rendues dans l'ordre du scan
    private async Task<List<UniteControlee>> ControlerAsync(OdbcConnection cnx, int societe, List<string> sscc, string type,
        CancellationToken ct)
    {
        if (sscc.Count == 0) throw new RefusAtelierException("Au moins une unité doit être saisie.");
        if (await db.PremierAbsentAsync(cnx, societe, sscc, ct) is { } absent)
            throw new RefusAtelierException($"L'unité {absent} n'existe pas.", absent);
        var unites = await db.UnitesAsync(cnx, societe, sscc, ct);
        foreach (var unite in unites)
            if (ControlesUnites.Refus(type, unite) is { } refus)
                throw new RefusAtelierException(refus, unite.Sscc);
        return [.. unites.OrderBy(x => sscc.IndexOf(x.Sscc)).Select(x => x.Unite)];
    }

    private static List<string> Nettoyer(IReadOnlyList<string>? sscc) =>
        [.. (sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").Distinct(StringComparer.Ordinal)];

    private static string NonParametre(string cle, string libelle) =>
        $"Le {libelle} de la tablette n'est pas paramétré pour la société (paramètre {ParametresAtelier.Domaine} / {cle}).";

    // Compte de la session : il doit encore exister dans USERS_TAB
    private async Task<CompteAtelier> CompteAsync(OdbcConnection cnx, UtilisateurConnecte u, CancellationToken ct) =>
        await db.CompteAsync(cnx, u.Profil, ct)
        ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");

    private static void Exiger(CompteAtelier compte, string droit)
    {
        if (!compte.Droits.Contains(droit))
            throw new AccesAtelierRefuseException(
                $"Cette fonction n'est pas autorisée à {compte.Login} ({AtelierDb2.ColonnesDroits[droit]} de USERS_TAB).");
    }

    // Dépôt de réception de la tablette (dépôt de PPGlogin) : stock non payé, sinon dépôt principal ; 0 si aucun
    internal static async Task<int> DepotReceptionAsync(AtelierDb2 db, OdbcConnection cnx, int societe, CancellationToken ct)
    {
        foreach (var cle in new[] { ParametresAtelier.DepotReceptionNonPaye, ParametresAtelier.DepotPrincipal })
            if (int.TryParse(await db.ParametreAsync(cnx, societe, cle, ct), out var depot) && depot > 0)
                return depot;
        return 0;
    }
}
