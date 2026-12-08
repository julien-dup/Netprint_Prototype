using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Droits;
using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Services;

// Lectures communes des droits des commandes par le service unique IDroits (commandes, EDI, disponibilité des articles).
internal static class LectureDroitsCommandes
{
    // Représentant imposé (« mes dossiers ») : portée du droit d'accès aux commandes ; null = pas de restriction.
    // Comportement d'origine (ConsultationCommandesDb2.RepresentantImposeAsync, B000F) : profil limité (ILIMIT = 'O') sans
    // représentant (RREPR vide) => 0, le profil restait limité (il ne voyait que les commandes sans représentant). Une
    // portée limitée sans représentant garde ce comportement : 0, jamais « tout ».
    public static async Task<int?> RepresentantImposeAsync(this IDroits droits, CancellationToken ct) =>
        RepresentantImpose(await droits.PorteeAsync(DroitsCommandesCatalogue.Acceder, ct));

    internal static int? RepresentantImpose(Portee portee) => portee.Limitee ? portee.Representant ?? 0 : null;

    // Droits de l'utilisateur sur les commandes, pour griser les boutons des écrans
    public static async Task<DroitsCommandes> DroitsCommandesAsync(this IDroits droits, CancellationToken ct)
    {
        var permis = await droits.DroitsAsync(
            [DroitsCommandesCatalogue.Creer, DroitsCommandesCatalogue.Modifier, DroitsCommandesCatalogue.Supprimer,
             DroitsCommandesCatalogue.Editer, DroitsCommandesCatalogue.Solder], ct);
        return new DroitsCommandes(
            Creer: permis.Contains(DroitsCommandesCatalogue.Creer),
            Modifier: permis.Contains(DroitsCommandesCatalogue.Modifier),
            Supprimer: permis.Contains(DroitsCommandesCatalogue.Supprimer),
            Editer: permis.Contains(DroitsCommandesCatalogue.Editer),
            Solder: permis.Contains(DroitsCommandesCatalogue.Solder));
    }
}
