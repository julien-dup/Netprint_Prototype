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
