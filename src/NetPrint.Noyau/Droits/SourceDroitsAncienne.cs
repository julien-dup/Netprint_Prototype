using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits;

// Lecture de la portée (représentant imposé) dans l'ancien système
public interface IPorteeAncienne
{
    Task<Portee> LireAsync(int societe, string profil, CancellationToken ct);
}

// Lecture du droit d'un profil sur une société (ligne « STEssss ») dans l'ancien système
public interface ISocietesAnciennes
{
    Task<bool> AutoriseeAsync(int societe, string profil, CancellationToken ct);
}

// Source des droits en position « Ancien » : PRT000P1 (par IDroitsProgrammes), B000F et les lignes de société « STEssss ».
// Aucun cache : relu à chaque contrôle, comme aujourd'hui. Le lecteur des sociétés est facultatif pour les usages qui ne
// contrôlent aucune société (tests des droits d'un module) : sans lui, la question est une erreur, jamais un « autorisé ».
internal sealed class SourceDroitsAncienne(IDroitsProgrammes programmes, IPorteeAncienne portee, ISocietesAnciennes? societes = null)
    : ISourceDroits, ISourceDroitsGroupee
{
    public Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        PeutAsync(utilisateur.Profil, droit, programmes, ct);

    // Plusieurs droits d'un coup : chaque lecture de PRT000P1 (programme, avec ou sans ligne exigée) n'est faite qu'une fois
    // pour cet appel ; rien n'est gardé ensuite.
    public async Task<IReadOnlySet<string>> PermisAsync(UtilisateurConnecte utilisateur, IReadOnlyList<Droit> droits, CancellationToken ct)
    {
        var lectures = new LecturesUneFois(programmes);
        var permis = new HashSet<string>();
        foreach (var droit in droits)
            if (await PeutAsync(utilisateur.Profil, droit, lectures, ct)) permis.Add(droit.Code);
        return permis;
    }

    // Lectures de PRT000P1 retenues le temps d'un appel
    private sealed class LecturesUneFois(IDroitsProgrammes source) : IDroitsProgrammes
    {
        private readonly Dictionary<string, OptionsProgramme> _lues = [];
        private readonly Dictionary<string, OptionsProgramme?> _explicites = [];

        public async Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default) =>
            _lues.TryGetValue(programme, out var o) ? o : _lues[programme] = await source.LireAsync(programme, profil, ct);

        public async Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default) =>
            _explicites.TryGetValue(programme, out var o) ? o : _explicites[programme] = await source.LireExplicitesAsync(programme, profil, ct);
    }

    private static async Task<bool> PeutAsync(string profil, Droit droit, IDroitsProgrammes programmes, CancellationToken ct)
    {
        switch (droit.Ancien)
        {
            case TraductionAncienne.Option o:
                return !Interdit(await programmes.LireAsync(o.Programme, profil, ct), o.Rang);
            case TraductionAncienne.OptionEtTotal ot:
            {
                var options = await programmes.LireAsync(ot.Programme, profil, ct);
                return !Interdit(options, 1) && !Interdit(options, ot.Rang);
            }
            case TraductionAncienne.AucunTotal a:
                foreach (var programme in a.Programmes)
                    if ((await programmes.LireAsync(programme, profil, ct)).Total) return false;
                return true;
            case TraductionAncienne.LigneExigee l:
                return await programmes.LireExplicitesAsync(l.Programme, profil, ct) is { Total: false };
            case TraductionAncienne.ToujoursPermis:
                return true;
            case TraductionAncienne.SeulementNouveau:
                return false;
            case TraductionAncienne.Atelier:
                throw new NotSupportedException("Les droits AUTO_* des tablettes sont lus avec la conversion du module Atelier.");
            default:
                throw new NotSupportedException($"Traduction de droit inconnue : {droit.Ancien.GetType().Name}.");
        }
    }

    // Programme de l'interdiction d'une société : « STE » + n° sur 4 chiffres (STE0008 ; MOVE RSOC 4,0 dans PGM de PRT810)
    public static string ProgrammeSociete(int societe) => $"STE{societe:0000}";

    // Règle propre aux sociétés (SocietesAnciennesDb2), pas la règle standard des programmes
    public Task<bool> SocieteAutoriseeAsync(string profil, int societe, CancellationToken ct) =>
        societes is null
            ? throw new InvalidOperationException("Source des droits construite sans lecteur des sociétés : le droit sur une société ne peut pas être lu.")
            : societes.AutoriseeAsync(societe, profil, ct);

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
