using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Nouveau;

// =====================================================================
// Lecture des droits dans le nouveau modèle (position « Nouveau » de Droits:Modele, pas encore branchée : elle sert pour
// l'instant à la reprise et à son rapport d'écarts). Refus par défaut : ce qui n'est pas donné est refusé.
//   - l'utilisateur est retrouvé par sa présence sur la société de la session (son code = le profil de la session) ;
//   - sans présence sur la société, ou désactivé : rien n'est permis ;
//   - une exception personnelle décide seule (une par droit : en moins = refusé quoi que donnent ses services, en plus =
//     permis) ; sinon l'un de ses services doit donner le droit à son niveau ou en dessous ;
//   - un modèle incohérent (doublon, référence perdue) n'est pas lu : le constructeur le refuse ;
//   - portée d'un droit sensible : le réglage de la présence, sinon celle des niveaux (chef de service, direction, ou
//     membre d'un service qui ne limite pas ses membres : tout ; sinon ses dossiers ; plusieurs services : la plus large).
// =====================================================================
internal sealed class SourceDroitsNouvelle : ISourceDroits, ISourceDroitsGroupee
{
    private readonly Dictionary<(int Societe, string Code), PresenceSociete> _presences;
    private readonly Dictionary<int, UtilisateurModele> _utilisateurs;
    private readonly ILookup<(int Utilisateur, int Societe), Affectation> _affectations;
    private readonly Dictionary<(int Utilisateur, int Societe, string Droit), ExceptionDroit> _exceptions;
    private readonly Dictionary<(int Service, string Droit), NiveauService> _droitsDeService;
    private readonly Dictionary<int, ServiceModele> _services;

    public SourceDroitsNouvelle(ModeleNouveau modele)
    {
        if (modele.Erreurs() is { Count: > 0 } erreurs)
            throw new InvalidOperationException("Modèle de droits incohérent : " + string.Join(" ", erreurs.Take(10))
                                                + (erreurs.Count > 10 ? $" (et {erreurs.Count - 10} autres)" : ""));
        _presences = modele.Presences.ToDictionary(p => (p.Societe, Normaliser(p.Code)));
        _utilisateurs = modele.Utilisateurs.ToDictionary(u => u.Id);
        _affectations = modele.Affectations.ToLookup(a => (a.Utilisateur, a.Societe));
        _exceptions = modele.Exceptions.ToDictionary(e => (e.Utilisateur, e.Societe, e.Droit));
        _services = modele.Services.ToDictionary(s => s.Id);
        _droitsDeService = modele.DroitsDeService.ToDictionary(d => (d.Service, d.Droit), d => d.Niveau);
    }

    private static string Normaliser(string code) => code.Trim().ToUpperInvariant();

    // Présence d'un utilisateur actif sur la société ; null = aucun accès à cette société
    public PresenceSociete? Presence(int societe, string code) =>
        _presences.TryGetValue((societe, Normaliser(code)), out var p) && _utilisateurs.TryGetValue(p.Utilisateur, out var u) && u.Actif ? p : null;

    public bool Peut(int societe, string code, string droit)
    {
        if (Presence(societe, code) is not { } p) return false;
        if (_exceptions.TryGetValue((p.Utilisateur, societe, droit), out var exception)) return exception.EnPlus;
        return _affectations[(p.Utilisateur, societe)].Any(a => _droitsDeService.TryGetValue((a.Service, droit), out var niveau) && niveau <= a.Niveau);
    }

    public Portee Portee(int societe, string code)
    {
        if (Presence(societe, code) is not { } p) return new Portee(true, 0);   // sans accès : ne voit rien
        var limitee = new Portee(true, p.Representant ?? 0);                    // sans représentant : 0, comme l'ancien système
        switch (p.Portee)
        {
            case PorteeReglee.MesDossiers: return limitee;
            case PorteeReglee.TousLesDossiers: return Socle.Droits.Portee.Tout;
        }
        var affectations = _affectations[(p.Utilisateur, societe)].ToList();
        // Accès restreint (aucun service) : ses dossiers s'il a un représentant, sinon tout
        if (affectations.Count == 0) return p.Representant is null ? Socle.Droits.Portee.Tout : limitee;
        var tout = affectations.Any(a => a.Niveau >= NiveauService.ChefDeService || !(_services.TryGetValue(a.Service, out var s) && s.MembresLimites));
        return tout ? Socle.Droits.Portee.Tout : limitee;
    }

    public Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        Task.FromResult(Peut(utilisateur.Societe, utilisateur.Profil, droit.Code));

    public Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        Task.FromResult(droit.SensiblePortee ? Portee(utilisateur.Societe, utilisateur.Profil) : Socle.Droits.Portee.Tout);

    public Task<IReadOnlySet<string>> PermisAsync(UtilisateurConnecte utilisateur, IReadOnlyList<Droit> droits, CancellationToken ct) =>
        Task.FromResult<IReadOnlySet<string>>(droits.Where(d => Peut(utilisateur.Societe, utilisateur.Profil, d.Code)).Select(d => d.Code).ToHashSet());
}
