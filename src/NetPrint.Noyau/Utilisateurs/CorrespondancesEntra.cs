namespace NetPrint.Noyau.Utilisateurs;

// =====================================================================
// Connexion Entra ID : organisations Microsoft autorisées (PRTENTT) et correspondance
// (organisation, utilisateur Microsoft, société) -> profil NetPrint (PRTENTU).
// Conception : docs/superpowers/specs/2026-12-04-connexion-entra-id-design.md (§ 5.1).
// =====================================================================
public sealed record OrganisationEntra(string Tenant, string Nom, bool Active);

public sealed record CorrespondanceEntra(string Tenant, string Objet, int Societe, string Profil,
    string NomUtilisateur, DateTime CreeLe, string CreePar, DateTime? UtiliseLe);

// Critères de recherche de l'écran d'administration ; une zone vide ou nulle ne filtre pas
public sealed record CriteresCorrespondances(string? Tenant, string? Profil, string? Nom, int? Societe);

public static class ResolutionProfil
{
    // Société 0 = « toutes les autres sociétés »
    public const int ToutesSocietes = 0;

    // Profil à utiliser pour la société : la ligne de la société, sinon la ligne « toutes », sinon null (pas d'accès)
    public static string? Profil(IEnumerable<CorrespondanceEntra> lignes, int societe)
    {
        CorrespondanceEntra? toutes = null;
        foreach (var l in lignes)
        {
            if (l.Societe == societe) return l.Profil;
            if (l.Societe == ToutesSocietes) toutes = l;
        }
        return toutes?.Profil;
    }
}

public static class ControleCorrespondance
{
    // GUID saisi (espaces, majuscules tolérés) au format « D » en minuscules ; null si invalide
    public static string? NormaliserGuid(string? saisie) =>
        Guid.TryParseExact(saisie?.Trim(), "D", out var guid) ? guid.ToString("D") : null;

    // Un message par zone invalide ; liste vide si la saisie est correcte
    public static IReadOnlyList<string> Erreurs(string? tenant, string? objet, int societe, string? profil)
    {
        var erreurs = new List<string>();
        if (NormaliserGuid(tenant) is null)
            erreurs.Add("L'identifiant de l'organisation doit être un GUID (ex. 3f2504e0-4f89-11d3-9a0c-0305e82c3301).");
        if (NormaliserGuid(objet) is null)
            erreurs.Add("L'identifiant de l'utilisateur Microsoft (objectId) doit être un GUID.");
        if (societe is < 0 or > 9999)
            erreurs.Add("La société doit être comprise entre 0 (toutes les autres) et 9999.");
        var p = profil?.Trim() ?? "";
        if (p.Length == 0) erreurs.Add("Le profil NetPrint est obligatoire.");
        else if (p.Length > 10) erreurs.Add("Le profil NetPrint ne peut pas dépasser 10 caractères.");
        return erreurs;
    }
}

public interface ICorrespondancesEntra
{
    Task<OrganisationEntra?> OrganisationAsync(string tenant, CancellationToken ct = default);
    Task<IReadOnlyList<OrganisationEntra>> OrganisationsAsync(CancellationToken ct = default);
    Task EnregistrerOrganisationAsync(OrganisationEntra o, string auteur, CancellationToken ct = default);
    Task<IReadOnlyList<CorrespondanceEntra>> LignesAsync(string tenant, string objet, CancellationToken ct = default);
    // Garde-fou de la charte : au plus 10 001 lignes (l'écran affiche « plus de 10 000 lignes »)
    Task<IReadOnlyList<CorrespondanceEntra>> RechercherAsync(CriteresCorrespondances c, CancellationToken ct = default);
    Task<string?> AjouterAsync(CorrespondanceEntra c, string auteur, CancellationToken ct = default);   // message d'erreur ou null
    Task<string?> ModifierAsync(CorrespondanceEntra avant, int societe, string profil, string auteur, CancellationToken ct = default);
    Task SupprimerAsync(CorrespondanceEntra c, string auteur, CancellationToken ct = default);
    Task MarquerUtilisationAsync(string tenant, string objet, int societe, CancellationToken ct = default);
}