using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Droits;

namespace NetPrint.Modules.Ventes.Services;

// Lectures communes des droits des commandes par le service unique IDroits (commandes, EDI, disponibilité des articles).
internal static class LectureDroitsCommandes
{
    // Représentant imposé (« mes dossiers ») : portée du droit d'accès aux commandes ; null = pas de restriction
    // (conversion commune aux devis : PorteeRepresentant)
    public static async Task<int?> RepresentantImposeAsync(this IDroits droits, CancellationToken ct) =>
        PorteeRepresentant.RepresentantImpose(await droits.PorteeAsync(DroitsCommandesCatalogue.Acceder, ct));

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
