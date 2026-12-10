using System.Data.Odbc;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.Services;

// Service commun de la tablette (IAtelier, socle) : session (opérateur, société, versions ouvertes, version de la session,
// droits) et fonctions communes aux versions (consultation d'une référence, image d'un article)
internal sealed class AtelierService(AtelierDb2 db, IUtilisateurCourant utilisateur, ISocietes societes,
    IVersionCourante versionCourante, VersionsDeclarees declarees, IServiceProvider services) : IAtelier
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        CompteAtelier compte;
        await using (var cnx = await db.OuvrirAsync(ct))
        {
            compte = await db.CompteAsync(cnx, u.Profil, ct)
                ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");
        }
        var versions = await versionCourante.AutoriseesAsync(ct);
        var version = await versionCourante.LireAsync(ct);
        var detail = version is not null && services.GetKeyedService<IDetailSessionAtelier>(version.Code) is { } d
            ? await d.DetailAsync(u.Societe, ct)
            : "";
        var nomSociete = u.NomSociete != "" ? u.NomSociete : await societes.LireNomAsync(u.Societe, ct) ?? "";
        return new SessionAtelier(compte.Login, compte.Nom, u.Societe, nomSociete, detail, version?.Code ?? "", versions, compte.Droits);
    }

    // Consultation d'une référence (getEmplacementsArticle) : lignes de stock produits finis, et leurs unités
    public async Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        article = (article ?? "").Trim();
        if (article == "") throw new RefusAtelierException("La référence doit être saisie.");
        if (article.Length > ReglesConsultationCommunes.LongueurArticle)
            throw new RefusAtelierException($"La référence fait au plus {ReglesConsultationCommunes.LongueurArticle} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        await ExigerAsync(cnx, u, DroitsCommuns.Consultation, ct);
        var typeStock = await db.ParametreAsync(cnx, u.Societe, ParametresTablette.TypeStockProduitsFinis, ct)
                        ?? throw new RefusAtelierException(NonParametre(ParametresTablette.TypeStockProduitsFinis, "type de stock des produits finis"));
        var lignes = await db.LignesStockAsync(cnx, u.Societe, typeStock.Trim(), article, ct);
        if (lignes.Count == 0) throw new RefusAtelierException("Article inexistant ou non trouvé en stock.");
        var unites = await db.UnitesStockAsync(cnx, u.Societe, article, ct);
        var principal = await EntierAsync(cnx, u.Societe, ParametresTablette.DepotPrincipal, ct);
        var surplus = await EntierAsync(cnx, u.Societe, ParametresTablette.DepotSurplus, ct);
        var p = lignes[0];
        return new StockReference(article, p.Designation, p.RefImprime, p.Client, principal, surplus,
            [.. lignes.Select(l => new StockEmplacement(l.Depot, l.NomDepot, l.Lot, l.Indice, l.Emplacement, l.Quantite, l.NombreUnites,
                [.. unites[(l.Depot, l.Emplacement, l.NumeroOf, l.CleOf, l.Indice)]]))]);
    }

    // Image d'un article (SPF019) : null si l'article n'a pas d'image ; droit : consultation
    public async Task<byte[]?> ImageArticleAsync(string article, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        article = (article ?? "").Trim();
        if (article == "" || article.Length > ReglesConsultationCommunes.LongueurArticle) return null;
        await using var cnx = await db.OuvrirAsync(ct);
        await ExigerAsync(cnx, u, DroitsCommuns.Consultation, ct);
        return await db.ImageArticleAsync(cnx, u.Societe, article, ct);
    }

    // Dépôts proposés à la tablette (APDepots : B100F.DTABLET = O) ; session d'atelier et compte exigés
    public async Task<IReadOnlyList<DepotAtelier>> DepotsAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteExigeAsync(cnx, u, ct);
        var depots = await db.DepotsAsync(cnx, u.Societe, ct);
        return depots.Count > 0 ? depots : throw new RefusAtelierException("Aucun dépôt n'est proposé aux tablettes (B100F, DTABLET = O).");
    }

    // Articles à fabriquer d'un OF (getofarticles), filtrés sur l'article / l'indice s'ils sont donnés
    public async Task<ArticlesOf> ArticlesOfAsync(string of, string article = "", string indice = "", CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (numero, cle) = ReglesConsultationCommunes.Of(of) ?? throw new RefusAtelierException("Le n° d'OF doit être saisi (n° et clé, ex. 12345A).");
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteExigeAsync(cnx, u, ct);
        return await db.ArticlesOfAsync(cnx, u.Societe, numero, cle, (article ?? "").Trim(), (indice ?? "").Trim(), ct)
               ?? throw new RefusAtelierException((article ?? "").Trim() == "" ? "Dossier non trouvé." : "L'article n'est pas sur cet OF.");
    }

    // Emplacement de stock (emplacement/{code}) ; session d'atelier et compte exigés
    public async Task<EmplacementAtelier> EmplacementAsync(string code, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        code = (code ?? "").Trim();
        if (code == "") throw new RefusAtelierException("L'emplacement doit être saisi.");
        if (code.Length > ReglesConsultationCommunes.LongueurEmplacement)
            throw new RefusAtelierException($"L'emplacement fait au plus {ReglesConsultationCommunes.LongueurEmplacement} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteExigeAsync(cnx, u, ct);
        return await db.EmplacementAsync(cnx, u.Societe, code, ct) ?? throw new RefusAtelierException($"Emplacement {code} inexistant.");
    }

    // Compte de la session : il doit encore exister dans USERS_TAB
    private async Task<CompteAtelier> CompteExigeAsync(OdbcConnection cnx, UtilisateurConnecte u, CancellationToken ct) =>
        await db.CompteAsync(cnx, u.Profil, ct)
        ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");

    // Droit de l'opérateur (relu à chaque appel, comme les familles)
    private async Task ExigerAsync(OdbcConnection cnx, UtilisateurConnecte u, string droit, CancellationToken ct)
    {
        var compte = await db.CompteAsync(cnx, u.Profil, ct)
            ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");
        if (!compte.Droits.Contains(droit))
            throw new AccesAtelierRefuseException(
                $"Cette fonction n'est pas autorisée à {compte.Login} ({declarees.ColonnesDroits.GetValueOrDefault(droit, droit)} de USERS_TAB).");
    }

    private async Task<int> EntierAsync(OdbcConnection cnx, int societe, string cle, CancellationToken ct) =>
        int.TryParse(await db.ParametreAsync(cnx, societe, cle, ct), out var n) ? n : 0;

    private static string NonParametre(string cle, string libelle) =>
        $"Le {libelle} de la tablette n'est pas paramétré pour la société (paramètre {ParametresTablette.Domaine} / {cle}).";
}
