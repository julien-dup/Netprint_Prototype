using NetPrint.Noyau.Droits.Nouveau;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Reprise;

// Où en est la reprise sur cette base. PeutRejouer : l'administrateur administre toutes les sociétés du serveur.
public sealed record EtatReprise(DateTime? DerniereReprise, string Par, string Bilan, DateTime? AdministreDepuis, int Utilisateurs, int Services,
    int Presences, int Affectations, int Exceptions, bool PeutRejouer)
{
    public bool Faite => DerniereReprise is not null;
    public bool Rejouable => AdministreDepuis is null;
}

// Résultat d'une simulation ou d'un rejeu, pour l'écran : ce qui serait (ou a été) construit, la comparaison avec les réponses
// d'aujourd'hui, les écarts et les constats
public sealed record ApercuReprise(bool Ecrite, int Utilisateurs, int Services, int Presences, int Affectations, int Exceptions,
    int ComparaisonsDroits, int DroitsRefuses, int ComparaisonsSocietes, int SocietesRefusees, int ComparaisonsPortee, int PorteesLimitees,
    IReadOnlyList<EcartReprise> Ecarts, IReadOnlyList<ConstatReprise> Constats, string Bilan);

// =====================================================================
// Espace Administration, reprise de l'ancien système (conception § 5.8 et 5.9) : l'état de la reprise, sa simulation
// (rien n'est écrit) et son rejeu. IRepriseDroits ne contrôle aucun droit et reste interne au Noyau : c'est ici que l'écran passe.
//   - l'état : tout administrateur (droit « administration.utilisateurs ») ;
//   - simuler et rejouer : seulement qui administre TOUTES les sociétés du serveur. La reprise lit et réécrit les droits de
//     tout le serveur, et son rapport cite les profils de toutes les sociétés.
// Le rejeu est refusé par ModeleNouveauDb2 dès qu'un changement a été fait dans l'espace Administration.
// Les fusions de profils et les regroupements proposés par les constats ne se décident pas encore ici.
// =====================================================================
public sealed class AdministrationRepriseService
{
    public const string MessageServeur = "Simuler ou rejouer la reprise demande le droit d'administration sur toutes les sociétés du serveur : elle porte sur tous les profils.";

    private readonly AdministrationDroitsService _administration;
    private readonly IRepriseDroits _reprise;
    private readonly ModeleNouveauDb2 _tables;
    private readonly IUtilisateurCourant _courant;

    internal AdministrationRepriseService(AdministrationDroitsService administration, IRepriseDroits reprise, ModeleNouveauDb2 tables, IUtilisateurCourant courant)
    {
        _administration = administration;
        _reprise = reprise;
        _tables = tables;
        _courant = courant;
    }

    public Task<bool> AutoriseAsync(CancellationToken ct = default) => _administration.AutoriseAsync(ct);

    public async Task<EtatReprise> EtatAsync(CancellationToken ct = default)
    {
        var serveur = await _administration.AdministreLeServeurAsync(ct);   // refuse sans le droit d'administration
        var derniere = await _tables.DerniereRepriseAsync(ct);
        var m = await _tables.LireAsync(ct);
        return new EtatReprise(derniere?.Date, derniere?.Auteur ?? "", derniere?.Apres ?? "", await _tables.AdministreDepuisAsync(ct),
            m.Utilisateurs.Count, m.Services.Count, m.Presences.Count, m.Affectations.Count, m.Exceptions.Count, serveur);
    }

    private async Task ExigerServeurAsync(CancellationToken ct)
    {
        if (!await _administration.AdministreLeServeurAsync(ct)) throw new AccesRefuseException(MessageServeur);
    }

    // Reprise simulée : lit l'ancien système, construit le modèle en mémoire, le compare aux réponses d'aujourd'hui. N'écrit rien.
    public async Task<ApercuReprise> SimulerAsync(CancellationToken ct = default)
    {
        await ExigerServeurAsync(ct);
        return Apercu(await _reprise.SimulerAsync(ct));
    }

    // Reprise écrite dans les tables DRT*, puis relue et comparée ; refusée dès que les droits sont administrés dans NetPrint
    public async Task<ApercuReprise> RejouerAsync(CancellationToken ct = default)
    {
        await ExigerServeurAsync(ct);
        var moi = await _courant.LireAsync();
        return Apercu(await _reprise.ExecuterAsync(moi.Profil, ct));
    }

    internal static ApercuReprise Apercu(RapportReprise r)
    {
        var m = r.Reprise.Modele;
        var b = r.Ecriture;
        return new ApercuReprise(b is not null, m.Utilisateurs.Count, m.Services.Count, m.Presences.Count, m.Affectations.Count, m.Exceptions.Count,
            r.ComparaisonsDroits, r.DroitsRefusesAujourdhui, r.ComparaisonsSocietes, r.SocietesRefuseesAujourdhui, r.ComparaisonsPortee, r.PorteesLimiteesAujourdhui,
            [.. r.Ecarts.OrderBy(e => e.Profil, StringComparer.Ordinal).ThenBy(e => e.Societe).ThenBy(e => e.Sujet, StringComparer.Ordinal)],
            [.. r.Reprise.Constats.OrderBy(c => c.Nature, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Sujet, StringComparer.CurrentCultureIgnoreCase)],
            b is null ? "" : $"utilisateurs : {b.UtilisateursCrees} créés, {b.UtilisateursGardes} gardés, {b.UtilisateursRetires} retirés ; "
                             + $"services : {b.ServicesCrees} créés, {b.ServicesGardes} gardés, {b.ServicesRetires} retirés");
    }
}
