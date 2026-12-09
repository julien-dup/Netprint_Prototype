using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Noyau.Droits;

namespace NetPrint.Modules.Logistique.Services;

// Droits et portée de la logistique, lus par IDroits (ex-lectures directes de PRT000P1 OPR100 et de B000F.ILIMIT).
// Représentant imposé : null = pas de restriction ; sinon le représentant, 0 pour un profil limité sans représentant
// (seulement ce qui n'a pas de représentant, jamais tout).
internal static class DroitsLogistique
{
    private static readonly string[] DroitsDesOpr =
    [
        DroitsLogistiqueCatalogue.AccederOpr, DroitsLogistiqueCatalogue.CreerOpr, DroitsLogistiqueCatalogue.ModifierOpr,
        DroitsLogistiqueCatalogue.SupprimerOpr, DroitsLogistiqueCatalogue.EditerOpr,
    ];

    public static async Task<int?> RepresentantBlAsync(this IDroits droits, CancellationToken ct = default) =>
        RepresentantImpose.Depuis(await droits.PorteeAsync(DroitsLogistiqueCatalogue.AccederBl, ct));

    public static async Task<int?> RepresentantLivraisonsAsync(this IDroits droits, CancellationToken ct = default) =>
        RepresentantImpose.Depuis(await droits.PorteeAsync(DroitsLogistiqueCatalogue.AccederLivraisons, ct));

    // OPR et pré-BL
    public static async Task<int?> RepresentantOprAsync(this IDroits droits, CancellationToken ct = default) =>
        RepresentantImpose.Depuis(await droits.PorteeAsync(DroitsLogistiqueCatalogue.AccederOpr, ct));

    // Les droits des OPR d'un coup (une seule lecture du programme) ; sans l'accès, rien n'est permis
    public static async Task<DroitsOpr> DroitsOprAsync(this IDroits droits, CancellationToken ct = default)
    {
        var permis = await droits.DroitsAsync(DroitsDesOpr, ct);
        if (!permis.Contains(DroitsLogistiqueCatalogue.AccederOpr)) return new DroitsOpr(false, false, false, false, false);
        return new DroitsOpr(true, permis.Contains(DroitsLogistiqueCatalogue.CreerOpr), permis.Contains(DroitsLogistiqueCatalogue.ModifierOpr),
            permis.Contains(DroitsLogistiqueCatalogue.SupprimerOpr), permis.Contains(DroitsLogistiqueCatalogue.EditerOpr));
    }
}
