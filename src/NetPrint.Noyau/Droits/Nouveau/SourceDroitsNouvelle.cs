using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Nouveau;

// =====================================================================
// Lecture des droits dans le nouveau modèle : règles pures, en mémoire. Elles décident en position « Nouveau » de Droits:Modele
// (par SourceDroitsNouvelleDb2 et son cache) et servent dans les deux positions à la reprise et à son rapport d'écarts. Refus par défaut : ce qui n'est pas donné est refusé.
//   - l'utilisateur est retrouvé par sa présence sur la société de la session (son code = le profil de la session) ;
//   - sans présence sur la société, ou désactivé : rien n'est permis ;
//   - une exception personnelle décide seule (une par droit : en moins = refusé quoi que donnent ses services, en plus =
//     permis) ; sinon l'un de ses services doit donner le droit à son niveau ou en dessous ;
//   - un modèle incohérent (doublon, référence perdue) n'est pas lu : le constructeur le refuse ;
//   - portée d'un droit sensible : le réglage de la présence, sinon celle des niveaux (chef de service, direction, ou
//     membre d'un service qui ne limite pas ses membres : tout ; sinon ses dossiers ; plusieurs services : la plus large).
//   - super-administrateur (décision de David du 09/12/2026) : le profil NP11, livré avec NetPrint, est le premier
//     utilisateur d'une nouvelle installation. Par règle, et non par des lignes que l'on pourrait retirer, il a accès à
//     toutes les sociétés et y a les droits d'administration (utilisateurs, services, connexions Microsoft), même sur une
//     base vide, même s'il est désactivé ou absent des tables : il ne peut pas être verrouillé dehors. Ses autres droits
//     (métier, serveur MCP) viennent du modèle, comme pour tout le monde ; sans présence sur la société, il voit tout.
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

    public const string SuperAdministrateur = "NP11";
    public const string OrigineSuperAdministrateur = "super-administrateur (profil livré avec NetPrint)";
    private static readonly HashSet<string> DroitsDuSuperAdministrateur = new(StringComparer.Ordinal) { DroitsNoyau.Utilisateurs, DroitsNoyau.ConnexionsMicrosoft };

    public static bool EstSuperAdministrateur(string code) => Normaliser(code) == SuperAdministrateur;
    private static bool DonneAuSuperAdministrateur(string code, string droit) => EstSuperAdministrateur(code) && DroitsDuSuperAdministrateur.Contains(droit);

    // Présence d'un utilisateur actif sur la société ; null = aucun accès à cette société
    public PresenceSociete? Presence(int societe, string code) =>
        _presences.TryGetValue((societe, Normaliser(code)), out var p) && _utilisateurs.TryGetValue(p.Utilisateur, out var u) && u.Actif ? p : null;

    // Le code est-il celui d'un utilisateur qui peut se connecter ? (actif, sur au moins une société ; ou super-administrateur)
    public bool ProfilConnu(string code)
    {
        var cherche = Normaliser(code);
        return EstSuperAdministrateur(cherche)
               || _presences.Values.Any(p => Normaliser(p.Code) == cherche && _utilisateurs.TryGetValue(p.Utilisateur, out var u) && u.Actif);
    }

    // Mail externe de l'utilisateur qui porte ce code ; null si personne ne le porte, ou si deux personnes le portent
    // (le code n'est unique que par société)
    public string? MelExterne(string code)
    {
        var cherche = Normaliser(code);
        var porteurs = _presences.Values.Where(p => Normaliser(p.Code) == cherche).Select(p => p.Utilisateur).Distinct().Take(2).ToList();
        return porteurs.Count == 1 && _utilisateurs.TryGetValue(porteurs[0], out var u) ? u.MelExterne.Trim() : null;
    }

    public bool Peut(int societe, string code, string droit)
    {
        if (DonneAuSuperAdministrateur(code, droit)) return true;
        if (Presence(societe, code) is not { } p) return false;
        if (_exceptions.TryGetValue((p.Utilisateur, societe, droit), out var exception)) return exception.EnPlus;
        return _affectations[(p.Utilisateur, societe)].Any(a => _droitsDeService.TryGetValue((a.Service, droit), out var niveau) && niveau <= a.Niveau);
    }

    public Portee Portee(int societe, string code)
    {
        if (Presence(societe, code) is not { } p)
            return EstSuperAdministrateur(code) ? Socle.Droits.Portee.Tout : new Portee(true, 0);   // sans accès : ne voit rien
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

    // ------------------------------------------------------------------
    // « Droits résultants » : la réponse et d'où elle vient, pour l'écran d'administration (même règle que Peut et Portee)
    // ------------------------------------------------------------------
    public (bool Permis, string Origine) Expliquer(int societe, string code, string droit)
    {
        if (DonneAuSuperAdministrateur(code, droit)) return (true, OrigineSuperAdministrateur);
        if (Presence(societe, code) is not { } p) return (false, "aucun accès à cette société");
        var affectations = _affectations[(p.Utilisateur, societe)].ToList();
        // Service qui donne le droit à son niveau ; à défaut, celui qui le donnerait à un niveau plus élevé
        var donne = affectations.Where(a => _droitsDeService.TryGetValue((a.Service, droit), out var n) && n <= a.Niveau).Select(a => (Affectation?)a).FirstOrDefault();
        // … le service où le seuil est le plus bas : c'est celui qui le lui donnerait le plus tôt
        var plusHaut = affectations.Where(a => _droitsDeService.ContainsKey((a.Service, droit)))
            .OrderBy(a => _droitsDeService[(a.Service, droit)]).Select(a => (Affectation?)a).FirstOrDefault();
        string Nom(int service) => _services.TryGetValue(service, out var s) ? s.Nom : service.ToString();

        if (_exceptions.TryGetValue((p.Utilisateur, societe, droit), out var exception))
            return exception.EnPlus
                ? (true, "exception en plus" + (donne is { } d0 ? $" (le service {Nom(d0.Service)} le donne déjà)" : ""))
                : (false, "retiré par exception" + (donne is { } d1 ? $" (le service {Nom(d1.Service)} le donne)" : ""));
        if (donne is { } d) return (true, $"service {Nom(d.Service)} ({d.Niveau.Libelle()})");
        if (plusHaut is { } h) return (false, $"service {Nom(h.Service)} : à partir de {_droitsDeService[(h.Service, droit)].Libelle()}");
        return (false, affectations.Count == 0 ? "accès restreint : droit non donné" : "aucun de ses services ne le donne");
    }

    public (Portee Portee, string Origine) ExpliquerPortee(int societe, string code)
    {
        var portee = Portee(societe, code);
        if (Presence(societe, code) is not { } p) return (portee, "aucun accès à cette société");
        if (p.Portee != PorteeReglee.ParDefaut) return (portee, "réglée sur cette société");
        var affectations = _affectations[(p.Utilisateur, societe)].ToList();
        if (affectations.Count == 0) return (portee, p.Representant is null ? "accès restreint, sans représentant" : "accès restreint, avec un représentant");
        string NomService(int service) => _services.TryGetValue(service, out var s) ? s.Nom : service.ToString();
        if (affectations.Where(a => a.Niveau >= NiveauService.ChefDeService).Select(a => (Affectation?)a).FirstOrDefault() is { } chef)
            return (portee, $"{chef.Niveau.Libelle()} du service {NomService(chef.Service)}");
        var libre = affectations.Where(a => !(_services.TryGetValue(a.Service, out var s) && s.MembresLimites)).ToList();
        return libre.Count > 0
            ? (portee, $"membre du service {NomService(libre[0].Service)}, qui ne limite pas ses membres")
            : (portee, $"membre du service {NomService(affectations[0].Service)}, service à portefeuille");
    }

    // Droits résultants des codes demandés, pour chaque utilisateur actif sur chacune de ses sociétés (même règle que Peut) :
    // c'est le contenu attendu de la table DRTRES, lue par le serveur MCP
    public IReadOnlySet<(int Utilisateur, int Societe, string Droit)> Resultants(IEnumerable<string> codes)
    {
        var demandes = codes.ToList();
        var resultants = new HashSet<(int, int, string)>();
        foreach (var p in _presences.Values)
            foreach (var code in demandes)
                if (Peut(p.Societe, p.Code, code)) resultants.Add((p.Utilisateur, p.Societe, code));
        return resultants;
    }

    public Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        Task.FromResult(Peut(utilisateur.Societe, utilisateur.Profil, droit.Code));

    // Société ouverte : l'utilisateur est actif et présent sur la société ; le super-administrateur, sur toutes
    public Task<bool> SocieteAutoriseeAsync(string profil, int societe, CancellationToken ct) =>
        Task.FromResult(EstSuperAdministrateur(profil) || Presence(societe, profil) is not null);

    public Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        Task.FromResult(droit.SensiblePortee ? Portee(utilisateur.Societe, utilisateur.Profil) : Socle.Droits.Portee.Tout);

    public Task<IReadOnlySet<string>> PermisAsync(UtilisateurConnecte utilisateur, IReadOnlyList<Droit> droits, CancellationToken ct) =>
        Task.FromResult<IReadOnlySet<string>>(droits.Where(d => Peut(utilisateur.Societe, utilisateur.Profil, d.Code)).Select(d => d.Code).ToHashSet());
}
