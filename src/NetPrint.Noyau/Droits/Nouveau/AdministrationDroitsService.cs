using NetPrint.Noyau.Societes;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Nouveau;

// Ligne de la liste des utilisateurs
public sealed record UtilisateurResume(int Id, string Nom, bool Actif, string Codes, int Societes, string Services, int Exceptions);

// Fiche d'un utilisateur : son identité et, société par société, ce qu'il y est et ce qu'il y peut
// Services : tous ceux du serveur, pour en ajouter un à l'utilisateur
// IdentiteModifiable : l'administrateur administre tout le serveur (identité, activation : communes au serveur).
// SocietesAjoutables : celles qu'il administre et où l'utilisateur n'est pas encore.
public sealed record FicheUtilisateur(UtilisateurModele Utilisateur, IReadOnlyList<PresenceFiche> Societes, IReadOnlyList<ServiceChoix> Services,
    bool IdentiteModifiable = false, IReadOnlyList<SocieteChoix>? SocietesAjoutables = null, IReadOnlyList<UtilisateurResume>? SourcesCopie = null);

public sealed record SocieteChoix(int Societe, string Nom);

public sealed record ServiceChoix(int Id, string Nom);

public sealed record PresenceFiche(int Societe, string NomSociete, string Code, int? Representant, PorteeReglee PorteeReglee, Portee Portee,
    string OriginePortee, IReadOnlyList<AffectationFiche> Services, IReadOnlyList<ExceptionFiche> Exceptions, IReadOnlyList<DroitResultant> Droits);

public sealed record AffectationFiche(int Service, string Nom, NiveauService Niveau);

public sealed record ExceptionFiche(string Droit, string Libelle, bool EnPlus);

// Réponse du nouveau modèle pour un droit du catalogue, et d'où elle vient
public sealed record DroitResultant(string Code, string Libelle, string Groupe, bool Permis, string Origine);

// Résultat d'une recherche, avec le périmètre de l'administrateur à annoncer (calculé une seule fois par recherche)
// ToutLeServeur : il administre toutes les sociétés (il peut donc créer et modifier les services)
// Societes : celles qu'il administre (pour y placer un utilisateur qu'il crée)
public sealed record ResultatAdministration<T>(IReadOnlyList<T> Lignes, string Perimetre, bool ToutLeServeur = false, IReadOnlyList<SocieteChoix>? Societes = null);

// Ligne de la liste des services ; Membres = utilisateurs distincts affectés, sur les sociétés administrées
public sealed record ServiceResume(int Id, string Nom, int Droits, int Membres, bool MembresLimites, string Origine);

// Fiche d'un service : ses droits par niveau (tout le catalogue, donné ou non) et ses membres.
// DroitsInconnus : codes donnés par le service qui ne sont plus au catalogue (ils ne donnent plus rien).
// Modifiable : l'administrateur administre toutes les sociétés du serveur (un service leur est commun)
// Affectations : les affectations (utilisateur, société, niveau) au service, sur les sociétés administrées
public sealed record FicheService(ServiceModele Service, IReadOnlyList<DroitDuService> Droits, IReadOnlyList<MembreService> Membres,
    IReadOnlyList<string> DroitsInconnus, bool Modifiable = false, IReadOnlyList<Affectation>? Affectations = null)
{
    public IReadOnlyList<Affectation> Affectations { get; init; } = Affectations ?? [];
}

// Niveau : celui à partir duquel le service donne le droit (les niveaux au-dessus en héritent) ; null = pas donné
public sealed record DroitDuService(string Code, string Libelle, string Groupe, NiveauService? Niveau)
{
    public bool DonneA(NiveauService niveau) => Niveau == niveau;
    public bool HeriteA(NiveauService niveau) => Niveau is { } n && n < niveau;
}

// Un membre à un niveau, avec les sociétés où il l'a ; EnPlus / EnMoins : ses exceptions personnelles sur ces sociétés
public sealed record MembreService(int Utilisateur, string Nom, bool Actif, NiveauService Niveau, string Societes, string Codes, int EnPlus, int EnMoins);

// =====================================================================
// Espace Administration, utilisateurs et services (conception § 5.8), sur le modèle écrit par la reprise (tables DRT*).
// Consultation ici ; modifications dans AdministrationDroitsService.Modifications.cs. Les droits affichés sont ceux que donnerait le nouveau modèle ; ceux qui s'appliquent restent
// ceux de l'ancien système tant que Droits:Modele vaut Ancien.
// Accès : droit « administration.utilisateurs », contrôlé à chaque appel (l'écran ne fait que masquer).
// Le droit d'administration est donné PAR SOCIÉTÉ (§ 5.8) : un administrateur ne voit, chez un utilisateur, que les
// sociétés qu'il administre (David, 08/12/2026) ; un utilisateur qui n'est présent sur aucune d'elles ne lui est pas
// montré. Les services sont communs au serveur : tout administrateur les voit, avec leurs membres sur ses sociétés.
// =====================================================================
public sealed partial class AdministrationDroitsService
{
    public const string MessageRefus = "Accès refusé : l'administration des utilisateurs et des droits demande le droit d'administration.";

    private readonly ModeleNouveauDb2 _tables;
    private readonly CatalogueDroits _catalogue;
    private readonly ISocietes _societes;
    private readonly IDroits _droits;
    private readonly IUtilisateurCourant _courant;
    private readonly ISourceDroits _source;
    private readonly IDroitsSocietes _acces;

    internal AdministrationDroitsService(ModeleNouveauDb2 tables, CatalogueDroits catalogue, ISocietes societes, IDroits droits, IUtilisateurCourant courant,
        ISourceDroits source, IDroitsSocietes acces)
    {
        _source = source;
        _acces = acces;
        _tables = tables;
        _catalogue = catalogue;
        _societes = societes;
        _droits = droits;
        _courant = courant;
    }

    public async Task<bool> AutoriseAsync(CancellationToken ct = default) =>
        (await _courant.LireAsync()).EstConnecte && await _droits.PeutAsync(DroitsNoyau.Utilisateurs, ct);

    private async Task ExigerAsync(CancellationToken ct)
    {
        if (!await AutoriseAsync(ct)) throw new UnauthorizedAccessException(MessageRefus);
    }

    // Sociétés du serveur que l'utilisateur de la session administre, avec leur nom ; refus s'il n'a pas le droit sur la
    // sienne. Sur une autre société : il doit y avoir accès et y avoir le droit. Relu à chaque appel, jamais gardé.
    // Position Ancien : le profil est le même sur toutes les sociétés et PRT000P1 ne distingue pas les sociétés ; restent
    // donc celles que STEssss ne lui interdit pas. Position Nouveau : la question est posée avec le
    // code de la session, donc refusée là où il porte un autre code ; à revoir avec la lecture par utilisateur.
    internal async Task<Perimetre> PerimetreAsync(CancellationToken ct)
    {
        await ExigerAsync(ct);
        var u = await _courant.LireAsync();   // connecté : ExigerAsync vient de le contrôler
        var droit = _catalogue.Lire(DroitsNoyau.Utilisateurs);
        var toutes = await _societes.ListerAsync(ct);
        var noms = toutes.ToDictionary(s => s.Societe, s => s.Nom);
        var administrees = new HashSet<int> { u.Societe };
        foreach (var (societe, _) in toutes)
            if (societe != u.Societe && await _acces.ProfilAutoriseAsync(societe, u.Profil, ct) && await _source.PeutAsync(u with { Societe = societe }, droit, ct))
                administrees.Add(societe);
        // Administrateur de toutes les sociétés du serveur : aucune restriction (il voit aussi qui n'a aucune société)
        // Liste des sociétés vide (mode démo sans base) : jamais « tout le serveur » par défaut
        return new Perimetre(toutes.Count > 0 && toutes.All(s => administrees.Contains(s.Societe)) ? null : administrees, noms);
    }

    // Societes : celles qu'il administre ; null = tout le serveur
    internal sealed record Perimetre(IReadOnlySet<int>? Societes, IReadOnlyDictionary<int, string> Noms);

    // Ce que l'écran annonce sous sa recherche : « tout le serveur », ou les sociétés que l'administrateur administre
    internal static string Lisible(Perimetre p) =>
        p.Societes is null
            ? "Vous administrez toutes les sociétés du serveur."
            : "Vous administrez " + (p.Societes.Count == 1 ? "la société " : "les sociétés ")
              + string.Join(", ", p.Societes.Order().Select(s => $"{s} · {p.Noms.GetValueOrDefault(s, "")}".TrimEnd(' ', '·'))) + ".";

    private static bool Dans(IReadOnlySet<int>? societes, int societe) => societes is null || societes.Contains(societe);

    // Utilisateurs dont le nom ou un code contient le texte (vide = tous) ; les désactivés seulement si demandé
    public async Task<ResultatAdministration<UtilisateurResume>> RechercherAsync(string? texte, bool avecInactifs, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        var m = await _tables.LireAsync(ct);
        return new(Rechercher(m, texte, avecInactifs, perimetre.Societes),
            Lisible(perimetre) + (perimetre.Societes is null ? "" : " Les autres sociétés ne vous sont pas montrées."), perimetre.Societes is null,
            [.. perimetre.Noms.Where(s => Dans(perimetre.Societes, s.Key)).OrderBy(s => s.Key).Select(s => new SocieteChoix(s.Key, s.Value))]);
    }

    // societes : celles que l'administrateur administre (null = tout le serveur). Hors de ces sociétés, rien n'est compté
    // ni cherché, et un utilisateur qui n'est présent sur aucune d'elles n'est pas listé.
    internal static IReadOnlyList<UtilisateurResume> Rechercher(ModeleNouveau m, string? texte, bool avecInactifs, IReadOnlySet<int>? societes = null)
    {
        var cherche = (texte ?? "").Trim();
        var presences = m.Presences.Where(p => Dans(societes, p.Societe)).ToLookup(p => p.Utilisateur);
        var affectations = m.Affectations.Where(a => Dans(societes, a.Societe)).ToLookup(a => a.Utilisateur);
        var exceptions = m.Exceptions.Where(e => Dans(societes, e.Societe)).ToLookup(e => e.Utilisateur);
        var services = m.Services.ToDictionary(s => s.Id, s => s.Nom);
        return [.. m.Utilisateurs
            .Where(u => avecInactifs || u.Actif)
            .Where(u => societes is null || presences[u.Id].Any())
            .Where(u => cherche == "" || u.Nom.Contains(cherche, StringComparison.OrdinalIgnoreCase)
                        || presences[u.Id].Any(p => p.Code.Contains(cherche, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(u => u.Nom, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.Id)
            .Select(u => new UtilisateurResume(u.Id, u.Nom, u.Actif,
                string.Join(", ", presences[u.Id].Select(p => p.Code).Distinct().Order(StringComparer.Ordinal)),
                presences[u.Id].Count(),
                string.Join(", ", affectations[u.Id].Select(a => services.GetValueOrDefault(a.Service, a.Service.ToString())).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)),
                exceptions[u.Id].Select(e => e.Droit).Distinct().Count()))];
    }

    public async Task<FicheUtilisateur?> LireAsync(int utilisateur, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        var m = await _tables.LireAsync(ct);
        if (Fiche(m, utilisateur, _catalogue.Tous, perimetre.Noms, perimetre.Societes) is not { } fiche) return null;
        var presentes = m.Presences.Where(p => p.Utilisateur == utilisateur).Select(p => p.Societe).ToHashSet();
        return fiche with
        {
            IdentiteModifiable = IdentiteOuverte(m, utilisateur, perimetre.Societes),
            SocietesAjoutables = [.. perimetre.Noms.Where(s => Dans(perimetre.Societes, s.Key) && !presentes.Contains(s.Key)).OrderBy(s => s.Key)
                .Select(s => new SocieteChoix(s.Key, s.Value))],
            // Dont on peut copier les droits : les utilisateurs actifs que l'administrateur voit, sur ses sociétés
            SourcesCopie = [.. Rechercher(m, "", avecInactifs: false, perimetre.Societes).Where(u => u.Id != utilisateur && u.Societes > 0)],
        };
    }

    // societes : celles que l'administrateur administre (null = tout le serveur) ; la fiche ne montre que celles-là, et
    // un utilisateur présent sur aucune d'elles est introuvable (même réponse que s'il n'existait pas)
    internal static FicheUtilisateur? Fiche(ModeleNouveau m, int utilisateur, IReadOnlyList<Droit> catalogue, IReadOnlyDictionary<int, string> nomsSocietes,
        IReadOnlySet<int>? societesAdministrees = null)
    {
        if (m.Utilisateurs.FirstOrDefault(u => u.Id == utilisateur) is not { } u) return null;
        if (societesAdministrees is not null && !m.Presences.Any(p => p.Utilisateur == utilisateur && societesAdministrees.Contains(p.Societe))) return null;
        var source = SourceCommeActif(m, utilisateur);
        var societes = m.Presences.Where(p => p.Utilisateur == utilisateur && Dans(societesAdministrees, p.Societe)).OrderBy(p => p.Societe)
            .Select(p => FichePresence(m, source, p, catalogue, nomsSocietes)).ToList();
        return new FicheUtilisateur(u, societes,
            [.. m.Services.OrderBy(s => s.Nom, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id).Select(s => new ServiceChoix(s.Id, s.Nom))]);
    }

    // Un utilisateur désactivé n'a plus aucun droit : la fiche montre ce qu'il aurait s'il était actif
    private static SourceDroitsNouvelle SourceCommeActif(ModeleNouveau m, int utilisateur)
    {
        var actif = m.Copier();
        for (var i = 0; i < actif.Utilisateurs.Count; i++)
            if (actif.Utilisateurs[i].Id == utilisateur) actif.Utilisateurs[i] = actif.Utilisateurs[i] with { Actif = true };
        return new SourceDroitsNouvelle(actif);
    }

    // Ce qu'un utilisateur est et peut sur une société : sa présence, ses services, ses exceptions, ses droits résultants
    private static PresenceFiche FichePresence(ModeleNouveau m, SourceDroitsNouvelle source, PresenceSociete p, IReadOnlyList<Droit> catalogue,
        IReadOnlyDictionary<int, string> nomsSocietes)
    {
        var services = m.Services.ToDictionary(s => s.Id, s => s.Nom);
        var libelles = catalogue.ToDictionary(d => d.Code, d => d.Libelle);
        var (portee, originePortee) = source.ExpliquerPortee(p.Societe, p.Code);
        return new PresenceFiche(p.Societe, nomsSocietes.GetValueOrDefault(p.Societe, ""), p.Code, p.Representant, p.Portee, portee, originePortee,
            [.. m.Affectations.Where(a => a.Utilisateur == p.Utilisateur && a.Societe == p.Societe)
                .Select(a => new AffectationFiche(a.Service, services.GetValueOrDefault(a.Service, a.Service.ToString()), a.Niveau))
                .OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase)],
            [.. m.Exceptions.Where(e => e.Utilisateur == p.Utilisateur && e.Societe == p.Societe)
                .Select(e => new ExceptionFiche(e.Droit, libelles.GetValueOrDefault(e.Droit, e.Droit), e.EnPlus))
                .OrderBy(e => e.Libelle, StringComparer.CurrentCultureIgnoreCase)],
            [.. catalogue.OrderBy(d => d.Groupe, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Libelle, StringComparer.CurrentCultureIgnoreCase)
                .Select(d =>
                {
                    var (permis, origine) = source.Expliquer(p.Societe, p.Code, d.Code);
                    return new DroitResultant(d.Code, d.Libelle, d.Groupe, permis, origine);
                })]);
    }

    // ------------------------------------------------------------------
    // Services (communs au serveur) : liste et fiche, en lecture seule
    // ------------------------------------------------------------------

    // Services dont le nom contient le texte (vide = tous)
    public async Task<ResultatAdministration<ServiceResume>> RechercherServicesAsync(string? texte, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        var m = await _tables.LireAsync(ct);
        return new(Services(m, texte, _catalogue.Tous, perimetre.Societes),
            Lisible(perimetre) + (perimetre.Societes is null ? "" : " Les services sont communs au serveur ; leurs membres sur les autres sociétés ne vous sont pas montrés."),
            perimetre.Societes is null);
    }

    internal static IReadOnlyList<ServiceResume> Services(ModeleNouveau m, string? texte, IReadOnlyList<Droit> catalogue, IReadOnlySet<int>? societes = null)
    {
        var cherche = (texte ?? "").Trim();
        var connus = catalogue.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
        var droits = m.DroitsDeService.Where(d => connus.Contains(d.Droit)).ToLookup(d => d.Service);
        var membres = m.Affectations.Where(a => Dans(societes, a.Societe)).ToLookup(a => a.Service, a => a.Utilisateur);
        return [.. m.Services
            .Where(s => cherche == "" || s.Nom.Contains(cherche, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Nom, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id)
            .Select(s => new ServiceResume(s.Id, s.Nom, droits[s.Id].Count(), membres[s.Id].Distinct().Count(), s.MembresLimites, s.Origine))];
    }

    public async Task<FicheService?> LireServiceAsync(int service, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        var m = await _tables.LireAsync(ct);
        return FicheDuService(m, service, _catalogue.Tous, perimetre.Societes) is { } fiche ? fiche with { Modifiable = perimetre.Societes is null } : null;
    }

    internal static FicheService? FicheDuService(ModeleNouveau m, int service, IReadOnlyList<Droit> catalogue, IReadOnlySet<int>? societes = null)
    {
        if (m.Services.FirstOrDefault(x => x.Id == service) is not { } s) return null;
        var donnes = m.DroitsDeService.Where(d => d.Service == service).ToDictionary(d => d.Droit, d => d.Niveau, StringComparer.Ordinal);
        var droits = catalogue.OrderBy(d => d.Groupe, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Libelle, StringComparer.CurrentCultureIgnoreCase)
            .Select(d => new DroitDuService(d.Code, d.Libelle, d.Groupe, donnes.TryGetValue(d.Code, out var n) ? n : null)).ToList();
        var connus = catalogue.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);

        var utilisateurs = m.Utilisateurs.ToDictionary(u => u.Id);
        var codes = m.Presences.ToDictionary(p => (p.Utilisateur, p.Societe), p => p.Code);
        var exceptions = m.Exceptions.ToLookup(e => (e.Utilisateur, e.Societe));
        // Une ligne par membre et par niveau : la même personne est le plus souvent au même niveau sur toutes ses sociétés
        var membres = m.Affectations.Where(a => a.Service == service && Dans(societes, a.Societe))
            .GroupBy(a => (a.Utilisateur, a.Niveau))
            .Select(g =>
            {
                var ou = g.Select(a => a.Societe).Distinct().Order().ToList();
                var siennes = ou.SelectMany(soc => exceptions[(g.Key.Utilisateur, soc)]).ToList();
                var u = utilisateurs.GetValueOrDefault(g.Key.Utilisateur);
                return new MembreService(g.Key.Utilisateur, u?.Nom ?? g.Key.Utilisateur.ToString(), u?.Actif ?? false, g.Key.Niveau,
                    string.Join(", ", ou),
                    string.Join(", ", ou.Select(soc => codes.GetValueOrDefault((g.Key.Utilisateur, soc), "")).Where(c => c != "").Distinct().Order(StringComparer.Ordinal)),
                    siennes.Where(e => e.EnPlus).Select(e => e.Droit).Distinct().Count(),
                    siennes.Where(e => !e.EnPlus).Select(e => e.Droit).Distinct().Count());
            })
            .OrderBy(x => x.Nom, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Utilisateur).ThenByDescending(x => x.Niveau)
            .ToList();
        return new FicheService(s, droits, membres, [.. donnes.Keys.Where(c => !connus.Contains(c)).Order(StringComparer.Ordinal)],
            Affectations: [.. m.Affectations.Where(a => a.Service == service && Dans(societes, a.Societe))]);
    }
}
