using System.Collections.Concurrent;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// Verrou de modification d'un dossier (PRTLCK 'DOSSIER'), pris à l'ouverture de la fiche et rendu en la quittant, comme DOS510 /
// DOS500S (revue du 16/11) : un dossier ouvert en 5250 s'ouvre ici en consultation, et inversement.
public interface IVerrouDossier
{
    // Detenteur null : verrou détenu par cette fiche ; sinon profil (ou « vous, dans une autre fenêtre ») qui le détient
    Task<VerrouPris> PrendreAsync(int numero, string cle, CancellationToken ct = default);
    Task RendreAsync(VerrouPris verrou);
}

public sealed record VerrouPris(int Societe, int Numero, string Cle, string Profil, string? Detenteur, object Jeton)
{
    public bool Detenu => Detenteur is null;
}

// Fiches ouvertes dans l'application qui détiennent un verrou (par clé). PRTLCK ne connaît que le profil : sans ce registre,
// deux onglets du même profil se croiraient tous deux détenteurs, et fermer l'un libérerait le verrou de l'autre
internal sealed class DossiersOuverts
{
    private readonly ConcurrentDictionary<string, object> detentrices = new();
    public bool Prendre(string cle, object jeton) => detentrices.TryAdd(cle, jeton);
    public void Rendre(string cle, object jeton) => detentrices.TryRemove(new KeyValuePair<string, object>(cle, jeton));
}

internal sealed class VerrouDossierService(VerrouPrtlckDossierDb2 donnees, DossiersOuverts ouverts, IUtilisateurCourant utilisateur) : IVerrouDossier
{
    public async Task<VerrouPris> PrendreAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = UrlsProduction.CleLue(cle);
        var jeton = new object();
        var detenteur = await donnees.PoserAsync(u.Societe, numero, c, u.Profil, ct);
        if (detenteur is null && !ouverts.Prendre(VerrouPrtlckDossierDb2.Cle(u.Societe, numero, c), jeton))
            detenteur = $"{u.Profil.Trim()} (vous, dans une autre fenêtre)";
        return new VerrouPris(u.Societe, numero, c, u.Profil, detenteur, jeton);
    }

    public async Task RendreAsync(VerrouPris verrou)
    {
        if (!verrou.Detenu) return;
        // La ligne PRTLCK d'abord, la place dans le registre ensuite (un autre onglet ne reprend qu'un verrou libéré)
        try { await donnees.LeverAsync(verrou.Societe, verrou.Numero, verrou.Cle, verrou.Profil, CancellationToken.None); }
        finally { ouverts.Rendre(VerrouPrtlckDossierDb2.Cle(verrou.Societe, verrou.Numero, verrou.Cle), verrou.Jeton); }
    }
}
