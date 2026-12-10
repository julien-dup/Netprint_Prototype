namespace NetPrint.Modules.Atelier.Partage;

// Session de la tablette, vue par la coque (bandeau, menu, choix de l'application) : Login = login USERS_TAB ; Detail =
// texte affiché après le nom dans le bandeau, propre à la version (PPG : nom du dépôt de réception) ; Version = code de la
// version de la session (vide tant qu'aucune n'est choisie) ; Versions = versions ouvertes à l'opérateur (paramètre
// ATELIER / VERSIONS de la société et droits AUTO_*), dans l'ordre du paramètre ; Droits = noms des droits AUTO_* à « O ».
public sealed record SessionAtelier(
    string Login,
    string Nom,
    int Societe,
    string NomSociete,
    string Detail,
    string Version,
    IReadOnlyList<VersionAtelier> Versions,
    IReadOnlyList<string> Droits);

// Service commun de la tablette (session, fonctions communes aux versions), vu par la coque et les écrans des familles. Implémentations : serveur (NetPrint.Modules.Atelier) et tablette
// (appel HTTP à l'API). Session absente ou expirée : SessionAtelierExpireeException.
public interface IAtelier
{
    Task<SessionAtelier> SessionAsync(CancellationToken ct = default);

    // Consultation d'une référence (getEmplacementsArticle) : stock produits finis de l'article par lot (OF), dépôt et
    // emplacement, et ses unités. Droit : consultation. Rien en stock : RefusAtelierException.
    Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default);

    // Dépôts proposés à la tablette (B100F.DTABLET = O, PHP APDepots), gérés en détail (unités) ou en global
    Task<IReadOnlyList<DepotAtelier>> DepotsAsync(CancellationToken ct = default);

    // Articles à fabriquer d'un OF (PHP getofarticles), filtrés sur l'article / l'indice s'ils sont donnés
    Task<ArticlesOf> ArticlesOfAsync(string of, string article = "", string indice = "", CancellationToken ct = default);

    // Emplacement de stock (STO050, PHP emplacement/{code}) : code, libellé, dépôt, code mis en forme (STO005). Vide, trop long
    // ou inexistant : RefusAtelierException.
    Task<EmplacementAtelier> EmplacementAsync(string code, CancellationToken ct = default);
}
