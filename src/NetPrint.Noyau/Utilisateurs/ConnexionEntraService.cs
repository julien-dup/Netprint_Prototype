using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Utilisateurs;

// Résultat du retour de Microsoft : refus (message à afficher) ou sociétés accessibles, la dernière utilisée proposée
public abstract record PreparationConnexionEntra
{
    public sealed record Refus(string Message) : PreparationConnexionEntra;
    public sealed record ChoixSociete(IReadOnlyList<(int Societe, string Nom)> Societes, int? Proposee) : PreparationConnexionEntra;
}

// =====================================================================
// Ouverture de session par Microsoft Entra ID (spec 2026-12-04-connexion-entra-id-design, § 5.1 et § 5.3).
// L'identité (organisation « tid », utilisateur « oid ») est déjà prouvée par Microsoft ; on vérifie ici :
//   1. l'organisation est déclarée et active (PRTENTT) ;
//   2. l'utilisateur a au moins une correspondance (PRTENTU) ;
//   3. pour chaque société : profil de la ligne de la société, sinon de la ligne « toutes » (société 0), puis les contrôles
//      communs (ControleAcces : AI00F, AA0007, PRT000P1 « STEssss »), comme une connexion IBM i sans le mot de passe.
// La société choisie (formulaire) est toujours recontrôlée par OuvrirAsync : elle ne fait jamais foi par elle-même.
// =====================================================================
public sealed class ConnexionEntraService(ICorrespondancesEntra correspondances, ControleAcces controle, ISocietes societes,
    IDroitsSocietes droits, ReglagesEntra reglages)
{
    public async Task<PreparationConnexionEntra> PreparerAsync(IdentiteEntra id, int? derniereSociete, CancellationToken ct = default)
    {
        var (refus, lignes) = await LireAsync(id, ct);
        if (refus is not null) return new PreparationConnexionEntra.Refus(refus);

        // Sociétés des lignes explicites, plus, pour une ligne « toutes », celles où son profil est autorisé (STEssss)
        var candidates = new SortedSet<int>(lignes.Where(l => l.Societe != ResolutionProfil.ToutesSocietes).Select(l => l.Societe));
        if (lignes.FirstOrDefault(l => l.Societe == ResolutionProfil.ToutesSocietes) is { } toutes)
            foreach (var (societe, _) in await societes.ListerAsync(ct))
                if (!candidates.Contains(societe) && await droits.ProfilAutoriseAsync(societe, toutes.Profil, ct))
                    candidates.Add(societe);

        // Ne garder que les sociétés où la connexion passerait (profil déclaré, société existante et autorisée)
        var accessibles = new List<(int Societe, string Nom)>();
        string? premiereErreur = null;
        foreach (var societe in candidates)
        {
            var (erreur, nom) = await controle.VerifierProfilEtSocieteAsync(ResolutionProfil.Profil(lignes, societe)!, societe, ct);
            if (erreur is null && nom is not null) accessibles.Add((societe, nom));
            else premiereErreur ??= erreur;
        }
        if (accessibles.Count == 0)
            return new PreparationConnexionEntra.Refus(premiereErreur
                ?? "Aucune société n'est accessible à votre compte Microsoft. Adressez-vous à votre administrateur NetPrint.");

        var proposee = derniereSociete is { } d && accessibles.Any(s => s.Societe == d) ? d : (int?)null;
        return new PreparationConnexionEntra.ChoixSociete(accessibles, proposee);
    }

    // Recontrôle complet pour la société choisie (ou la nouvelle société des Paramètres) : le profil peut changer avec elle
    public async Task<(string? Erreur, UtilisateurConnecte? Utilisateur)> OuvrirAsync(IdentiteEntra id, int societe,
        CancellationToken ct = default)
    {
        var (refus, lignes) = await LireAsync(id, ct);
        if (refus is not null) return (refus, null);

        var profil = ResolutionProfil.Profil(lignes, societe);
        if (profil is null) return ($"Votre compte Microsoft n'a pas accès à la société {societe}.", null);

        var (erreur, nomSociete) = await controle.VerifierProfilEtSocieteAsync(profil, societe, ct);
        if (erreur is not null || nomSociete is null) return (erreur ?? "Connexion impossible.", null);
        return (null, new UtilisateurConnecte(profil, societe, nomSociete, 0));
    }

    // Session NetPrint déjà ouverte par la MÊME identité Microsoft (aller-retour du consentement de l'annuaire, nouveau clic
    // « Se connecter avec Microsoft ») : vrai si sa société est toujours parmi les accessibles et mène toujours au même profil,
    // recontrôlé ici (jamais sur la foi du seul cookie). Le choix de société est alors inutile.
    public async Task<bool> SessionEnCoursValableAsync(IdentiteEntra id, IdentiteEntra? identiteSession, UtilisateurConnecte session,
        PreparationConnexionEntra.ChoixSociete choix, CancellationToken ct = default)
    {
        if (identiteSession is null || !session.EstConnecte) return false;
        if (!string.Equals(identiteSession.Tenant, id.Tenant, StringComparison.Ordinal)
            || !string.Equals(identiteSession.Objet, id.Objet, StringComparison.Ordinal)) return false;
        if (!choix.Societes.Any(s => s.Societe == session.Societe)) return false;
        var (erreur, u) = await OuvrirAsync(id, session.Societe, ct);
        return erreur is null && u is not null && string.Equals(u.Profil, session.Profil, StringComparison.OrdinalIgnoreCase);
    }

    // Date de dernière utilisation (PRTENTU.EUTIL) de la ligne employée pour la société : la sienne, sinon la ligne « toutes »
    public async Task MarquerUtilisationAsync(IdentiteEntra id, int societe, CancellationToken ct = default)
    {
        var lignes = await correspondances.LignesAsync(id.Tenant, id.Objet, ct);
        var ligne = lignes.FirstOrDefault(l => l.Societe == societe)
            ?? lignes.FirstOrDefault(l => l.Societe == ResolutionProfil.ToutesSocietes);
        if (ligne is not null) await correspondances.MarquerUtilisationAsync(id.Tenant, id.Objet, ligne.Societe, ct);
    }

    // Organisation déclarée et active, puis correspondances de l'utilisateur ; message de refus sinon
    private async Task<(string? Refus, IReadOnlyList<CorrespondanceEntra> Lignes)> LireAsync(IdentiteEntra id, CancellationToken ct)
    {
        if (!reglages.EntraActif) return ("La connexion Microsoft n'est pas activée sur ce serveur NetPrint.", []);

        var organisation = await correspondances.OrganisationAsync(id.Tenant, ct);
        if (organisation is null)
            return ($"Votre organisation Microsoft n'est pas autorisée sur ce serveur NetPrint (identifiant de l'organisation : {id.Tenant}). " +
                "Adressez-vous à votre administrateur NetPrint.", []);
        if (!organisation.Active)
            return ("L'accès de votre organisation Microsoft à NetPrint est suspendu. Adressez-vous à votre administrateur NetPrint.", []);

        var lignes = await correspondances.LignesAsync(id.Tenant, id.Objet, ct);
        if (lignes.Count == 0)
        {
            var nom = string.IsNullOrWhiteSpace(id.Nom) ? "" : $"votre nom ({id.Nom}) et ";
            return ("Votre compte Microsoft n'est rattaché à aucun profil NetPrint : demandez-le à votre administrateur en lui " +
                $"transmettant {nom}votre identifiant Microsoft (objectId) {id.Objet}.", []);
        }
        return (null, lignes);
    }
}
