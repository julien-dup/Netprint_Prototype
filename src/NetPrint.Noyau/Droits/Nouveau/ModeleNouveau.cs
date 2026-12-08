namespace NetPrint.Noyau.Droits.Nouveau;

// =====================================================================
// Nouveau modèle de droits (conception : docs/superpowers/specs/2026-12-08-administration-droits-design.md, § 5.1 à 5.5).
// Un utilisateur, commun au serveur ; sur chaque société où il travaille, une présence (son code, son représentant, sa
// portée réglée), des affectations à des services avec un niveau, et des exceptions personnelles en plus ou en moins.
// Un service est commun au serveur : il donne des droits par niveau (membre ⊂ chef de service ⊂ direction).
// Ici le modèle en mémoire, tel que la reprise le construit et que l'évaluation le lit ; les tables viendront avec lui.
// =====================================================================
public enum NiveauService
{
    Membre = 1,
    ChefDeService = 2,
    Direction = 3,
}

// Portée réglée par l'administrateur sur une société : l'emporte sur celle que donnent les niveaux (§ 5.5)
public enum PorteeReglee
{
    ParDefaut = 0,
    MesDossiers = 1,
    TousLesDossiers = 2,
}

public sealed record UtilisateurModele(int Id, string Nom, bool Actif = true);

// L'utilisateur sur une société : Code = celui écrit dans les tables métier (le profil qu'il y utilisait)
public sealed record PresenceSociete(int Utilisateur, int Societe, string Code, int? Representant, PorteeReglee Portee = PorteeReglee.ParDefaut);

// MembresLimites : ses simples membres ne voient par défaut que leurs dossiers (service à portefeuille, ex. Commercial)
public sealed record ServiceModele(int Id, string Nom, bool MembresLimites = false, string Origine = "");

// Le service donne ce droit à partir de ce niveau
public sealed record DroitDeService(int Service, string Droit, NiveauService Niveau = NiveauService.Membre);

public sealed record Affectation(int Utilisateur, int Societe, int Service, NiveauService Niveau = NiveauService.Membre);

// Exception personnelle : EnPlus = droit donné en plus des services ; sinon retiré (le retrait l'emporte sur tout)
public sealed record ExceptionDroit(int Utilisateur, int Societe, string Droit, bool EnPlus);

public sealed class ModeleNouveau
{
    public List<UtilisateurModele> Utilisateurs { get; } = [];
    public List<PresenceSociete> Presences { get; } = [];
    public List<ServiceModele> Services { get; } = [];
    public List<DroitDeService> DroitsDeService { get; } = [];
    public List<Affectation> Affectations { get; } = [];
    public List<ExceptionDroit> Exceptions { get; } = [];
}
