using Microsoft.Extensions.Logging;
using NetPrint.Noyau.Societes;

namespace NetPrint.Noyau.Utilisateurs;

// Contrôles d'accès communs à toutes les connexions, une fois l'identité prouvée (mot de passe IBM i ou Microsoft Entra ID) :
// le profil doit être déclaré dans NetPrint, la société exister (AA0007) et le profil y avoir droit. « Déclaré » et « y avoir
// droit » suivent Droits:Modele : AI00F et ligne « STEssss » en position Ancien, nouveau modèle de droits en position Nouveau. Message d'erreur, sinon le nom de la société.
public sealed class ControleAcces(IUtilisateurs utilisateurs, ISocietes societes, IDroitsSocietes droits, ILogger<ControleAcces> log)
{
    public const string ErreurLectureProfil = "Lecture du profil impossible. Réessayez dans quelques instants.";
    public const string ErreurLectureSociete = "Lecture de la société impossible. Réessayez dans quelques instants.";

    // Panne de lecture (DB2) et non refus : la revérification d'une session en cours laisse alors la session
    public static bool EstErreurDeLecture(string? erreur) => erreur is ErreurLectureProfil or ErreurLectureSociete;

    public async Task<(string? Erreur, string? NomSociete)> VerifierProfilEtSocieteAsync(string profil, int societe,
        CancellationToken ct = default)
    {
        // Le profil doit être déclaré dans NetPrint (AI00F, ou nouveau modèle en position Nouveau), comme dans MenuNetprint
        try
        {
            if (!await utilisateurs.ExisteAsync(profil, ct))
            {
                log.LogWarning("Profil {Profil} refusé : il n'est pas déclaré dans NetPrint", profil);
                return ("Votre profil n'est pas déclaré dans NetPrint. Demandez sa création à votre administrateur.", null);
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Lecture du profil {Profil} impossible", profil);
            return (ErreurLectureProfil, null);
        }

        // La société doit exister (AA0007) et le profil y avoir droit (PRT000P1 « STEssss »)
        string? nomSociete;
        bool autorise;
        try
        {
            nomSociete = await societes.LireNomAsync(societe, ct);
            autorise = nomSociete is not null && await droits.ProfilAutoriseAsync(societe, profil, ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Lecture de la société {Societe} impossible", societe);
            return (ErreurLectureSociete, null);
        }
        if (nomSociete is null) return ($"La société {societe} n'existe pas.", null);
        if (!autorise)
        {
            log.LogWarning("Société {Societe} refusée au profil {Profil}", societe, profil);
            return ($"Votre profil n'est pas autorisé sur la société {societe}.", null);
        }
        return (null, nomSociete);
    }
}
