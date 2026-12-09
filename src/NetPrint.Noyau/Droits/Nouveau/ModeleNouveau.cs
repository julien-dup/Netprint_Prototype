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

public static class Niveaux
{
    // Libellé d'un niveau dans une phrase (« membre », « chef de service », « direction »)
    public static string Libelle(this NiveauService niveau) => niveau switch
    {
        NiveauService.Membre => "membre",
        NiveauService.ChefDeService => "chef de service",
        _ => "direction",
    };
}

// Portée réglée par l'administrateur sur une société : l'emporte sur celle que donnent les niveaux (§ 5.5)
public enum PorteeReglee
{
    ParDefaut = 0,
    MesDossiers = 1,
    TousLesDossiers = 2,
}

// Origine : d'où il vient (« AI00F:DUPONT » pour un profil repris), clé de la reprise rejouée ; vide = créé dans le web
public sealed record UtilisateurModele(int Id, string Nom, bool Actif = true, string Origine = "", string Initiales = "",
    bool Fabricant = false, string Mel = "", string MelExterne = "");

// L'utilisateur sur une société : Code = celui écrit dans les tables métier (le profil qu'il y utilisait)
public sealed record PresenceSociete(int Utilisateur, int Societe, string Code, int? Representant, PorteeReglee Portee = PorteeReglee.ParDefaut);

// MembresLimites : ses simples membres ne voient par défaut que leurs dossiers (service à portefeuille, ex. Commercial)
// Origine : « AI00F:groupe » pour un service repris d'un groupe, clé de la reprise rejouée ; vide = créé dans le web
public sealed record ServiceModele(int Id, string Nom, bool MembresLimites = false, string Origine = "");

// Le service donne ce droit à partir de ce niveau
public sealed record DroitDeService(int Service, string Droit, NiveauService Niveau = NiveauService.Membre);

public sealed record Affectation(int Utilisateur, int Societe, int Service, NiveauService Niveau = NiveauService.Membre);

// Exception personnelle : EnPlus = droit donné en plus des services ; sinon retiré (le retrait l'emporte sur tout)
public sealed record ExceptionDroit(int Utilisateur, int Societe, string Droit, bool EnPlus);

// Ce qu'un utilisateur est sur une société, tel que l'administrateur le règle d'un bloc : portée, services et niveaux,
// exceptions personnelles (l'état voulu, pas une liste de changements) ; Code et Representant null = inchangés
public sealed record ReglageSociete(PorteeReglee Portee, IReadOnlyList<ServiceRegle> Services, IReadOnlyList<ExceptionReglee> Exceptions,
    string? Code = null, ReglageRepresentant? Representant = null);

// Représentant réglé sur une société : Numero null = aucun
public sealed record ReglageRepresentant(int? Numero);

// Identité d'un utilisateur, commune au serveur, telle que l'administrateur la règle
public sealed record IdentiteUtilisateur(string Nom, string Initiales, bool Fabricant, string Mel, string MelExterne, bool Actif = true);

public sealed record ServiceRegle(int Service, NiveauService Niveau);

public sealed record ExceptionReglee(string Droit, bool EnPlus);

// Un service tel que l'administrateur le règle d'un bloc : son nom, s'il limite ses membres à leurs dossiers, et les
// droits du catalogue qu'il donne, chacun à partir d'un niveau
public sealed record ReglageService(string Nom, bool MembresLimites, IReadOnlyList<DroitRegle> Droits);

public sealed record DroitRegle(string Droit, NiveauService Niveau);

// Sort d'une affectation au service qu'on supprime. Sans réaffectation : Final null, elle est retirée. Avec : le membre
// passe au service cible au niveau Final ; Existant = le niveau qu'il y avait déjà sur cette société (null = il n'y était pas)
public sealed record AffectationDeplacee(Affectation Ancienne, NiveauService? Existant, NiveauService? Final);

// Service à créer d'un bloc (création, copie) ; Trace : ce qu'en garde l'historique
public sealed record ServiceACreer(string Nom, bool MembresLimites, IReadOnlyList<DroitRegle> Droits, string Trace);

// Un changement d'administration, sur (utilisateur, société) ou sur un service, tel qu'il est écrit et tracé dans l'historique
public abstract record ChangementDroits(string Sujet, string Avant, string Apres)
{
    // Société du changement quand l'écriture en touche plusieurs (copie des droits) ; sinon celle de l'écriture
    public int? SurSociete { get; init; }

    public sealed record PorteeChangee(PorteeReglee Portee, string Avant, string Apres) : ChangementDroits("Portée des données", Avant, Apres);
    public sealed record ServiceAjoute(int Service, NiveauService Niveau, string Nom) : ChangementDroits($"Service {Nom}", "", Niveau.Libelle());
    public sealed record ServiceRetire(int Service, string Nom, NiveauService Niveau) : ChangementDroits($"Service {Nom}", Niveau.Libelle(), "");
    public sealed record NiveauChange(int Service, NiveauService Niveau, string Nom, NiveauService Ancien) : ChangementDroits($"Service {Nom}", Ancien.Libelle(), Niveau.Libelle());
    public sealed record ExceptionAjoutee(string Droit, bool EnPlus) : ChangementDroits($"Exception {Droit}", "", EnPlus ? "en plus" : "en moins");
    public sealed record ExceptionRetiree(string Droit, bool EnPlus) : ChangementDroits($"Exception {Droit}", EnPlus ? "en plus" : "en moins", "");
    public sealed record SensChange(string Droit, bool EnPlus) : ChangementDroits($"Exception {Droit}", EnPlus ? "en moins" : "en plus", EnPlus ? "en plus" : "en moins");

    // ---- Sur l'utilisateur (commun au serveur) et sa présence sur une société ----
    // Colonne : celle de DRTUTI (UNOM, UINI, UFAB, UMEL, UMELE, UACTIF), choisie par le code, jamais par l'écran
    public sealed record IdentiteChangee(string Colonne, string Valeur, string Champ, string Ancien, string Nouveau) : ChangementDroits(Champ, Ancien, Nouveau);
    public sealed record SocieteAjoutee(string Code, int? Representant)
        : ChangementDroits("Société ajoutée", "", $"code {Code}" + (Representant is { } r ? $", représentant {r}" : ""));
    public sealed record SocieteRetiree(string Code) : ChangementDroits("Société retirée", $"code {Code}", "");
    public sealed record CodeChange(string Code, string Ancien) : ChangementDroits("Code sur la société", Ancien, Code);
    public sealed record RepresentantChange(int? Representant, int? Ancien)
        : ChangementDroits("Représentant", Ancien?.ToString() ?? "aucun", Representant?.ToString() ?? "aucun");

    // ---- Sur un service ----
    public sealed record ServiceRenomme(string Nom, string Ancien) : ChangementDroits("Nom du service", Ancien, Nom);
    public sealed record LimiteChangee(bool MembresLimites)
        : ChangementDroits("Membres limités à leurs dossiers", MembresLimites ? "non" : "oui", MembresLimites ? "oui" : "non");
    public sealed record DroitDonne(string Droit, NiveauService Niveau) : ChangementDroits($"Droit {Droit}", "", $"à partir de {Niveau.Libelle()}");
    public sealed record DroitRetire(string Droit, NiveauService Niveau) : ChangementDroits($"Droit {Droit}", $"à partir de {Niveau.Libelle()}", "");
    public sealed record SeuilChange(string Droit, NiveauService Niveau, NiveauService Ancien)
        : ChangementDroits($"Droit {Droit}", $"à partir de {Ancien.Libelle()}", $"à partir de {Niveau.Libelle()}");
}

public sealed class ModeleNouveau
{
    // Copie indépendante (les lignes sont immuables) : pour essayer un changement sans toucher au modèle lu
    public ModeleNouveau Copier()
    {
        var c = new ModeleNouveau();
        c.Utilisateurs.AddRange(Utilisateurs);
        c.Presences.AddRange(Presences);
        c.Services.AddRange(Services);
        c.DroitsDeService.AddRange(DroitsDeService);
        c.Affectations.AddRange(Affectations);
        c.Exceptions.AddRange(Exceptions);
        return c;
    }

    public List<UtilisateurModele> Utilisateurs { get; } = [];
    public List<PresenceSociete> Presences { get; } = [];
    public List<ServiceModele> Services { get; } = [];
    public List<DroitDeService> DroitsDeService { get; } = [];
    public List<Affectation> Affectations { get; } = [];
    public List<ExceptionDroit> Exceptions { get; } = [];

    // Incohérences du modèle : doublons et références vers ce qui n'existe pas. Un modèle incohérent n'est jamais lu
    // (SourceDroitsNouvelle le refuse) : une référence perdue ne doit ni donner un droit ni élargir une portée.
    public IReadOnlyList<string> Erreurs()
    {
        var erreurs = new List<string>();
        void Doublons<T>(IEnumerable<T> cles, string quoi) where T : notnull =>
            erreurs.AddRange(cles.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => $"{quoi} en double : {g.Key}."));

        var utilisateurs = Utilisateurs.Select(u => u.Id).ToHashSet();
        var services = Services.Select(s => s.Id).ToHashSet();
        var presences = Presences.Select(p => (p.Utilisateur, p.Societe)).ToHashSet();
        Doublons(Utilisateurs.Select(u => u.Id), "Utilisateur");
        Doublons(Services.Select(s => s.Id), "Service");
        Doublons(Presences.Select(p => (p.Societe, Code: p.Code.Trim().ToUpperInvariant())), "Code sur une société");
        Doublons(Presences.Select(p => (p.Utilisateur, p.Societe)), "Présence d'un utilisateur sur une société");
        Doublons(Affectations.Select(a => (a.Utilisateur, a.Societe, a.Service)), "Affectation");
        Doublons(DroitsDeService.Select(d => (d.Service, d.Droit)), "Droit d'un service");
        Doublons(Exceptions.Select(e => (e.Utilisateur, e.Societe, e.Droit)), "Exception");

        erreurs.AddRange(Presences.Where(p => !utilisateurs.Contains(p.Utilisateur)).Select(p => $"Présence d'un utilisateur inconnu : {p.Utilisateur}, société {p.Societe}."));
        erreurs.AddRange(Presences.Where(p => p.Code.Trim() == "").Select(p => $"Présence sans code : utilisateur {p.Utilisateur}, société {p.Societe}."));
        erreurs.AddRange(DroitsDeService.Where(d => !services.Contains(d.Service)).Select(d => $"Droit d'un service inconnu : {d.Droit}, service {d.Service}."));
        erreurs.AddRange(Affectations.Where(a => !services.Contains(a.Service)).Select(a => $"Affectation à un service inconnu : utilisateur {a.Utilisateur}, service {a.Service}."));
        erreurs.AddRange(Affectations.Where(a => !presences.Contains((a.Utilisateur, a.Societe)))
            .Select(a => $"Affectation sans présence sur la société : utilisateur {a.Utilisateur}, société {a.Societe}."));
        erreurs.AddRange(Exceptions.Where(e => !presences.Contains((e.Utilisateur, e.Societe)))
            .Select(e => $"Exception sans présence sur la société : utilisateur {e.Utilisateur}, société {e.Societe}, {e.Droit}."));
        // Un niveau hors de l'énumération (donnée abîmée) ne doit pas valoir « direction »
        erreurs.AddRange(DroitsDeService.Where(d => !Enum.IsDefined(d.Niveau)).Select(d => $"Niveau inconnu ({(int)d.Niveau}) pour le droit {d.Droit} du service {d.Service}."));
        erreurs.AddRange(Affectations.Where(a => !Enum.IsDefined(a.Niveau))
            .Select(a => $"Niveau inconnu ({(int)a.Niveau}) pour l'affectation de l'utilisateur {a.Utilisateur}, société {a.Societe}, service {a.Service}."));
        return erreurs;
    }
}
