using NetPrint.Noyau.Droits;

namespace NetPrint.Noyau.Societes;

// =====================================================================
// Droit d'un profil sur une société, contrôlé à la connexion et au changement de société (EndpointsCompte), décision de
// Julien du 27/11. La réponse vient de la source des droits (ISourceDroits.SocieteAutoriseeAsync) : en position « Ancien »,
// la ligne « STEssss » de l'ancien système (SourceDroitsAncienne) ; en position « Nouveau », la présence de l'utilisateur
// sur la société.
// =====================================================================
public interface IDroitsSocietes
{
    Task<bool> ProfilAutoriseAsync(int societe, string profil, CancellationToken ct = default);
}

internal sealed class DroitsSocietesParSource(ISourceDroits source) : IDroitsSocietes
{
    public Task<bool> ProfilAutoriseAsync(int societe, string profil, CancellationToken ct = default) =>
        source.SocieteAutoriseeAsync(profil, societe, ct);
}
