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

// Service commun de la tablette, vu par la coque. Implémentations : serveur (NetPrint.Modules.Atelier) et tablette
// (appel HTTP à l'API). Session absente ou expirée : SessionAtelierExpireeException.
public interface IAtelier
{
    Task<SessionAtelier> SessionAsync(CancellationToken ct = default);
}
