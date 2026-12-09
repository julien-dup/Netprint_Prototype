using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Utilisateurs;

// Droits résultants d'une correspondance (lecture seule) : sociétés où elle ouvre une session, familles MCP de son profil
// (Options null = aucune ligne PRT000P1, donc refusé ; options à « ** » = interdites).
// Refus : organisation absente ou désactivée, qui coupe tout accès quelle que soit la ligne (aucune société alors).
public sealed record DroitsResultants(IReadOnlyList<(int Societe, string Nom)> Societes,
    IReadOnlyList<(string Programme, string Libelle, OptionsProgramme? Options)> FamillesMcp, string? Refus = null);

// =====================================================================
// Administration des connexions Microsoft (spec 2026-12-04-connexion-entra-id-design, § 5.5) : organisations (PRTENTT) et
// correspondances (PRTENTU), historique PRTENTH tenu par ICorrespondancesEntra.
// Accès : droit « administration.connexions » (IDroits), traduit vers PRT000P1 PRTENTRA, à refus par défaut (une ligne explicite du profil ou de son groupe, Total ≠ « ** »).
// Contrôlé ici à chaque appel, pas seulement à l'écran ; l'auteur des modifications est le profil de la session.
// Toute saisie est contrôlée avant l'écriture : un message, jamais une erreur DB2.
// =====================================================================
public sealed class AdministrationEntraService(ICorrespondancesEntra correspondances, IDroitsProgrammes droitsProgrammes,
    IDroits droits, IUtilisateurs utilisateurs, IUtilisateurCourant utilisateurCourant, ISocietes societes, ControleAcces controle)
{
    private const int LongueurNomOrganisation = 80;   // PRTENTT.ENOM
    private const int LongueurNomUtilisateur = 120;   // PRTENTU.ENOMU

    public async Task<bool> AutoriseAsync(CancellationToken ct = default)
    {
        var u = await utilisateurCourant.LireAsync();
        if (!u.EstConnecte) return false;
        // Droit à refus par défaut (ligne PRTENTRA explicite, Total ≠ « ** ») : lu par le service unique de droits
        return await droits.PeutAsync(DroitsNoyau.ConnexionsMicrosoft, ct);
    }

    public async Task<IReadOnlyList<CorrespondanceEntra>> RechercherAsync(CriteresCorrespondances c, CancellationToken ct = default)
    {
        await ExigerAsync(ct);
        return await correspondances.RechercherAsync(c, ct);
    }

    // Le super-administrateur ne se donne pas : rattacher un compte Microsoft au profil NP11 ferait de ce compte un
    // administrateur de tout le serveur, impossible à retirer. Seul NP11 lui-même peut le faire.
    public const string MessageProfilReserve = "Le profil NP11 est le super-administrateur : seul NP11 peut lui rattacher un compte Microsoft.";

    internal static string? ProfilReserve(string profil, string auteur) =>
        NetPrint.Noyau.Droits.Nouveau.SourceDroitsNouvelle.EstSuperAdministrateur(profil)
        && !NetPrint.Noyau.Droits.Nouveau.SourceDroitsNouvelle.EstSuperAdministrateur(auteur) ? MessageProfilReserve : null;

    public async Task<string?> AjouterAsync(string tenant, string objet, string nom, int societe, string profil, CancellationToken ct = default)
    {
        var auteur = await ExigerAsync(ct);
        if (ControleCorrespondance.Erreurs(tenant, objet, societe, profil) is { Count: > 0 } erreurs) return string.Join(" ", erreurs);
        var t = ControleCorrespondance.NormaliserGuid(tenant)!;
        var o = ControleCorrespondance.NormaliserGuid(objet)!;
        var p = profil.Trim().ToUpperInvariant();

        if (await correspondances.OrganisationAsync(t, ct) is null)
            return "Organisation inconnue : ajoutez-la d'abord dans l'onglet Organisations.";
        if (ProfilReserve(p, auteur) is { } reserve) return reserve;
        if (await ProfilInconnuAsync(p, ct) is { } inconnu) return inconnu;

        var n = (nom ?? "").Trim();
        if (n.Length > LongueurNomUtilisateur) n = n[..LongueurNomUtilisateur];
        return await correspondances.AjouterAsync(new CorrespondanceEntra(t, o, societe, p, n, DateTime.Now, auteur, null), auteur, ct);
    }

    public async Task<string?> ModifierAsync(CorrespondanceEntra avant, int societe, string profil, CancellationToken ct = default)
    {
        var auteur = await ExigerAsync(ct);
        if (ControleCorrespondance.Erreurs(avant.Tenant, avant.Objet, societe, profil) is { Count: > 0 } erreurs) return string.Join(" ", erreurs);
        var p = profil.Trim().ToUpperInvariant();
        if (ProfilReserve(p, auteur) is { } reserve) return reserve;
        if (await ProfilInconnuAsync(p, ct) is { } inconnu) return inconnu;
        return await correspondances.ModifierAsync(avant, societe, p, auteur, ct);
    }

    public async Task SupprimerAsync(CorrespondanceEntra c, CancellationToken ct = default)
    {
        var auteur = await ExigerAsync(ct);
        await correspondances.SupprimerAsync(c, auteur, ct);
    }

    public async Task<IReadOnlyList<OrganisationEntra>> OrganisationsAsync(CancellationToken ct = default)
    {
        await ExigerAsync(ct);
        return await correspondances.OrganisationsAsync(ct);
    }

    // Ajout, renommage, activation / désactivation ; message d'erreur ou null
    public async Task<string?> EnregistrerOrganisationAsync(OrganisationEntra o, CancellationToken ct = default)
    {
        var auteur = await ExigerAsync(ct);
        var erreurs = new List<string>();
        var tenant = ControleCorrespondance.NormaliserGuid(o.Tenant);
        if (tenant is null) erreurs.Add("L'identifiant de l'organisation doit être un GUID (ex. 3f2504e0-4f89-11d3-9a0c-0305e82c3301).");
        var nom = (o.Nom ?? "").Trim();
        if (nom.Length == 0) erreurs.Add("Le nom de l'organisation est obligatoire.");
        else if (nom.Length > LongueurNomOrganisation) erreurs.Add($"Le nom de l'organisation ne peut pas dépasser {LongueurNomOrganisation} caractères.");
        if (erreurs.Count > 0) return string.Join(" ", erreurs);

        await correspondances.EnregistrerOrganisationAsync(new OrganisationEntra(tenant!, nom, o.Active), auteur, ct);
        return null;
    }

    // Mêmes règles que la connexion (ConnexionEntraService) pour la ligne seule : une société précise, ou pour la ligne
    // « toutes » chaque société sans ligne propre de l'utilisateur ; puis AI00F, société et STEssss (ControleAcces).
    // Organisation absente ou désactivée : aucune société, avec le motif.
    public async Task<DroitsResultants> DroitsAsync(CorrespondanceEntra c, CancellationToken ct = default)
    {
        await ExigerAsync(ct);

        // Familles MCP : lues pour le profil de la ligne, à refus par défaut
        var familles = new List<(string Programme, string Libelle, OptionsProgramme? Options)>();
        foreach (var (programme, libelle) in FamillesMcp.Toutes)
            familles.Add((programme, libelle, await droitsProgrammes.LireExplicitesAsync(programme, c.Profil, ct)));

        // L'organisation passe avant tout, comme à la connexion (web et MCP)
        var organisation = await correspondances.OrganisationAsync(c.Tenant, ct);
        if (organisation is null)
            return new DroitsResultants([], familles, "Organisation non déclarée : aucun accès, web et MCP.");
        if (!organisation.Active)
            return new DroitsResultants([], familles, "Organisation désactivée : aucun accès, web et MCP.");

        IEnumerable<int> candidates;
        if (c.Societe != ResolutionProfil.ToutesSocietes) candidates = [c.Societe];
        else
        {
            var propres = (await correspondances.LignesAsync(c.Tenant, c.Objet, ct))
                .Where(l => l.Societe != ResolutionProfil.ToutesSocietes).Select(l => l.Societe).ToHashSet();
            candidates = (await societes.ListerAsync(ct)).Select(s => s.Societe).Where(s => !propres.Contains(s)).ToList();
        }

        var accessibles = new List<(int Societe, string Nom)>();
        foreach (var societe in candidates)
            if (await controle.VerifierProfilEtSocieteAsync(c.Profil, societe, ct) is (null, { } nomSociete))
                accessibles.Add((societe, nomSociete));
        return new DroitsResultants(accessibles, familles);
    }

    // ---------- Aides ----------

    // Profil de l'administrateur (auteur des modifications) ; refus si PRTENTRA ne l'autorise pas
    private async Task<string> ExigerAsync(CancellationToken ct)
    {
        if (!await AutoriseAsync(ct))
            throw new UnauthorizedAccessException("Accès refusé : l'administration des connexions Microsoft demande le droit « Administrer les connexions Microsoft ».");
        return (await utilisateurCourant.LireAsync()).Profil;
    }

    private async Task<string?> ProfilInconnuAsync(string profil, CancellationToken ct) =>
        await utilisateurs.ExisteAsync(profil, ct) ? null : $"Profil inconnu : {profil} n'est pas déclaré dans NetPrint (AI00F).";
}
