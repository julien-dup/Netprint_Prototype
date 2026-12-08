using NetPrint.Noyau.Societes;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Nouveau;

// Ligne de la liste des utilisateurs
public sealed record UtilisateurResume(int Id, string Nom, bool Actif, string Codes, int Societes, string Services, int Exceptions);

// Fiche d'un utilisateur : son identité et, société par société, ce qu'il y est et ce qu'il y peut
public sealed record FicheUtilisateur(UtilisateurModele Utilisateur, IReadOnlyList<PresenceFiche> Societes);

public sealed record PresenceFiche(int Societe, string NomSociete, string Code, int? Representant, PorteeReglee PorteeReglee, Portee Portee,
    string OriginePortee, IReadOnlyList<AffectationFiche> Services, IReadOnlyList<ExceptionFiche> Exceptions, IReadOnlyList<DroitResultant> Droits);

public sealed record AffectationFiche(int Service, string Nom, NiveauService Niveau);

public sealed record ExceptionFiche(string Droit, string Libelle, bool EnPlus);

// Réponse du nouveau modèle pour un droit du catalogue, et d'où elle vient
public sealed record DroitResultant(string Code, string Libelle, string Groupe, bool Permis, string Origine);

// =====================================================================
// Espace Administration, utilisateurs (conception § 5.8) : pour l'instant en LECTURE SEULE, sur le modèle écrit par la
// reprise (tables DRT*). Les droits affichés sont ceux que donnerait le nouveau modèle ; ceux qui s'appliquent restent
// ceux de l'ancien système tant que Droits:Modele vaut Ancien.
// Accès : droit « administration.utilisateurs », contrôlé à chaque appel (l'écran ne fait que masquer).
// =====================================================================
public sealed class AdministrationDroitsService
{
    public const string MessageRefus = "Accès refusé : l'administration des utilisateurs et des droits demande le droit d'administration.";

    private readonly ModeleNouveauDb2 _tables;
    private readonly CatalogueDroits _catalogue;
    private readonly ISocietes _societes;
    private readonly IDroits _droits;
    private readonly IUtilisateurCourant _courant;

    internal AdministrationDroitsService(ModeleNouveauDb2 tables, CatalogueDroits catalogue, ISocietes societes, IDroits droits, IUtilisateurCourant courant)
    {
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

    // Utilisateurs dont le nom ou un code contient le texte (vide = tous) ; les désactivés seulement si demandé
    public async Task<IReadOnlyList<UtilisateurResume>> RechercherAsync(string? texte, bool avecInactifs, CancellationToken ct = default)
    {
        await ExigerAsync(ct);
        var m = await _tables.LireAsync(ct);
        return Rechercher(m, texte, avecInactifs);
    }

    internal static IReadOnlyList<UtilisateurResume> Rechercher(ModeleNouveau m, string? texte, bool avecInactifs)
    {
        var cherche = (texte ?? "").Trim();
        var presences = m.Presences.ToLookup(p => p.Utilisateur);
        var affectations = m.Affectations.ToLookup(a => a.Utilisateur);
        var exceptions = m.Exceptions.ToLookup(e => e.Utilisateur);
        var services = m.Services.ToDictionary(s => s.Id, s => s.Nom);
        return [.. m.Utilisateurs
            .Where(u => avecInactifs || u.Actif)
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
        await ExigerAsync(ct);
        var m = await _tables.LireAsync(ct);
        var noms = (await _societes.ListerAsync(ct)).ToDictionary(s => s.Societe, s => s.Nom);
        return Fiche(m, utilisateur, _catalogue.Tous, noms);
    }

    internal static FicheUtilisateur? Fiche(ModeleNouveau m, int utilisateur, IReadOnlyList<Droit> catalogue, IReadOnlyDictionary<int, string> nomsSocietes)
    {
        if (m.Utilisateurs.FirstOrDefault(u => u.Id == utilisateur) is not { } u) return null;
        // Un utilisateur désactivé n'a plus aucun droit : la fiche montre ce qu'il aurait s'il était actif
        var actif = new ModeleNouveau();
        actif.Utilisateurs.AddRange(m.Utilisateurs.Select(x => x.Id == utilisateur ? x with { Actif = true } : x));
        actif.Presences.AddRange(m.Presences);
        actif.Services.AddRange(m.Services);
        actif.DroitsDeService.AddRange(m.DroitsDeService);
        actif.Affectations.AddRange(m.Affectations);
        actif.Exceptions.AddRange(m.Exceptions);
        var source = new SourceDroitsNouvelle(actif);
        var services = m.Services.ToDictionary(s => s.Id, s => s.Nom);
        var libelles = catalogue.ToDictionary(d => d.Code, d => d.Libelle);
        var droits = catalogue.OrderBy(d => d.Groupe, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Libelle, StringComparer.CurrentCultureIgnoreCase).ToList();

        var societes = m.Presences.Where(p => p.Utilisateur == utilisateur).OrderBy(p => p.Societe).Select(p =>
        {
            var (portee, originePortee) = source.ExpliquerPortee(p.Societe, p.Code);
            return new PresenceFiche(p.Societe, nomsSocietes.GetValueOrDefault(p.Societe, ""), p.Code, p.Representant, p.Portee, portee, originePortee,
                [.. m.Affectations.Where(a => a.Utilisateur == utilisateur && a.Societe == p.Societe)
                    .Select(a => new AffectationFiche(a.Service, services.GetValueOrDefault(a.Service, a.Service.ToString()), a.Niveau))
                    .OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase)],
                [.. m.Exceptions.Where(e => e.Utilisateur == utilisateur && e.Societe == p.Societe)
                    .Select(e => new ExceptionFiche(e.Droit, libelles.GetValueOrDefault(e.Droit, e.Droit), e.EnPlus))
                    .OrderBy(e => e.Libelle, StringComparer.CurrentCultureIgnoreCase)],
                [.. droits.Select(d =>
                {
                    var (permis, origine) = source.Expliquer(p.Societe, p.Code, d.Code);
                    return new DroitResultant(d.Code, d.Libelle, d.Groupe, permis, origine);
                })]);
        }).ToList();
        return new FicheUtilisateur(u, societes);
    }
}
