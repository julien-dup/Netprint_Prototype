using NetPrint.Socle;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits;

// Service unique des droits : tous les contrôles d'accès des modules passent ici (un droit = un code déclaré par son
// module, voir CatalogueDroits). L'utilisateur est celui de la session (IUtilisateurCourant), jamais un paramètre.
public interface IDroits
{
    Task<bool> PeutAsync(string droit, CancellationToken ct = default);

    // AccesRefuseException(message ?? « Vous n'êtes pas autorisé : {libellé du droit}. »)
    Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default);

    Task<Portee> PorteeAsync(string droit, CancellationToken ct = default);

    // Parmi les droits demandés, ceux que l'utilisateur a (pour griser les boutons d'un écran)
    Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default);
}

// Où se lisent les droits : l'utilisateur est un paramètre, pour tester profil par profil
public interface ISourceDroits
{
    Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct);

    Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct);

    // Le profil a-t-il accès à la société ? Demandé à la connexion et au changement de société, avant toute session sur
    // cette société : le profil et la société sont donc des paramètres.
    Task<bool> SocieteAutoriseeAsync(string profil, int societe, CancellationToken ct);
}

// Source qui répond pour plusieurs droits d'un coup (écran qui grise ses boutons), sans relire deux fois la même donnée.
// Ce n'est pas un cache : rien n'est gardé d'un appel à l'autre.
public interface ISourceDroitsGroupee
{
    Task<IReadOnlySet<string>> PermisAsync(UtilisateurConnecte utilisateur, IReadOnlyList<Droit> droits, CancellationToken ct);
}

// Implémentation de IDroits (une instance par circuit ou requête)
internal sealed class ServiceDroits(IUtilisateurCourant courant, CatalogueDroits catalogue, ISourceDroits source) : IDroits
{
    public async Task<bool> PeutAsync(string droit, CancellationToken ct = default) =>
        await source.PeutAsync(await courant.ExigerAsync(), catalogue.Lire(droit), ct);

    public async Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default)
    {
        var utilisateur = await courant.ExigerAsync();
        var d = catalogue.Lire(droit);
        if (!await source.PeutAsync(utilisateur, d, ct))
            throw new AccesRefuseException(message ?? $"Vous n'êtes pas autorisé : {d.Libelle}.");
    }

    public async Task<Portee> PorteeAsync(string droit, CancellationToken ct = default) =>
        await source.PorteeAsync(await courant.ExigerAsync(), catalogue.Lire(droit), ct);

    public async Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default)
    {
        var utilisateur = await courant.ExigerAsync();
        var demandes = droits.Distinct().Select(catalogue.Lire).ToList();
        // Source qui sait répondre en une fois : chaque programme PRT000P1 n'est lu qu'une fois pour tous les droits demandés
        if (source is ISourceDroitsGroupee groupee) return await groupee.PermisAsync(utilisateur, demandes, ct);
        var permis = new HashSet<string>();
        foreach (var d in demandes)
            if (await source.PeutAsync(utilisateur, d, ct)) permis.Add(d.Code);
        return permis;
    }
}
