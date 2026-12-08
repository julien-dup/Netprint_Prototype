using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Noyau.Droits;

namespace NetPrint.Modules.Facturation.Services;

// Représentant imposé au profil (« ses factures », ex-B000F lu par la facturation) : portée du droit d'accès à la facturation,
// lue par IDroits. null = pas de restriction ; sinon le représentant, 0 pour un profil limité sans représentant (seulement les
// factures sans représentant, jamais tout). Lu une fois par action de service, puis passé aux lectures (boucles comprises).
internal static class PorteeFactures
{
    public static async Task<int?> RepresentantImposeAsync(this IDroits droits, CancellationToken ct = default) =>
        RepresentantImpose.Depuis(await droits.PorteeAsync(DroitsFacturationCatalogue.Acceder, ct));
}
