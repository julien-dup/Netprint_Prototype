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
        var sscc = (controle.Sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").Distinct(StringComparer.Ordinal).ToList();
        if (sscc.Count == 0) throw new RefusAtelierException("Au moins une unité doit être saisie.");
        var droit = ControlesUnites.Droit(controle.Type)
                    ?? throw new RefusAtelierException($"Type de contrôle « {controle.Type} » inconnu.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), droit);
        if (await db.PremierAbsentAsync(cnx, u.Societe, sscc, ct) is { } absent)
            throw new RefusAtelierException($"L'unité {absent} n'existe pas.", absent);
        var unites = await db.UnitesAsync(cnx, u.Societe, sscc, ct);
        foreach (var unite in unites)
            if (ControlesUnites.Refus(controle.Type, unite) is { } refus)
                throw new RefusAtelierException(refus, unite.Sscc);
        return [.. unites.Select(x => x.Unite)];
    }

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
