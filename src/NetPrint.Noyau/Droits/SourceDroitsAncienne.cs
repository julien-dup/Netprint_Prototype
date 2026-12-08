using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits;

// Lecture de la portée (représentant imposé) dans l'ancien système
public interface IPorteeAncienne
{
    Task<Portee> LireAsync(int societe, string profil, CancellationToken ct);
}

// Source des droits en position « Ancien » : PRT000P1 (par IDroitsProgrammes) et B000F. Aucun cache : relu à chaque contrôle,
// comme aujourd'hui.
internal sealed class SourceDroitsAncienne(IDroitsProgrammes programmes, IPorteeAncienne portee) : ISourceDroits
{
    public async Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct)
    {
        var profil = utilisateur.Profil;
        switch (droit.Ancien)
        {
            case TraductionAncienne.Option o:
                return !Interdit(await programmes.LireAsync(o.Programme, profil, ct), o.Rang);
            case TraductionAncienne.AucunTotal a:
                foreach (var programme in a.Programmes)
                    if ((await programmes.LireAsync(programme, profil, ct)).Total) return false;
                return true;
            case TraductionAncienne.LigneExigee l:
                return await programmes.LireExplicitesAsync(l.Programme, profil, ct) is { Total: false };
            case TraductionAncienne.ToujoursPermis:
                return true;
            case TraductionAncienne.Atelier:
                throw new NotSupportedException("Les droits AUTO_* des tablettes sont lus avec la conversion du module Atelier.");
            default:
                throw new NotSupportedException($"Traduction de droit inconnue : {droit.Ancien.GetType().Name}.");
        }
    }

    public Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        droit.SensiblePortee ? portee.LireAsync(utilisateur.Societe, utilisateur.Profil, ct) : Task.FromResult(Portee.Tout);

    private static bool Interdit(OptionsProgramme options, int rang) => rang switch
    {
        1 => options.Total,
        2 => options.Creation,
        3 => options.Modification,
        4 => options.Suppression,
        5 => options.Visualisation,
        6 => options.Calcul,
        7 => options.Edition,
        8 => options.Maj,
        _ => throw new ArgumentOutOfRangeException(nameof(rang), rang, "Le rang d'une option PRT000P1 va de 1 à 8."),
    };
}
