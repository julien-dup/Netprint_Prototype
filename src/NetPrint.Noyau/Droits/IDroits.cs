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
        var permis = new HashSet<string>();
        foreach (var code in droits.Distinct())
            if (await source.PeutAsync(utilisateur, catalogue.Lire(code), ct)) permis.Add(code);
        return permis;
    }
}
