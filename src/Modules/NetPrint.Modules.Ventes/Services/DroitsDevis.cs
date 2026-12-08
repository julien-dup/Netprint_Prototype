using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Droits;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Droits des devis pour l'utilisateur de la session, lus par le service unique IDroits (DroitsDevisCatalogue ; traduction
// vers l'ancien système : programme DEV100, recette du 27/11, profil DENNIS). Dans le 5250, le menu les contrôle avant
// d'appeler DEV100 ; ici, chaque service des devis :
//   - Acces : tout le module (liste, fiche, saisie, éditions, documents, menu) ;
//   - Creation : nouveau devis, copie, nouvelle version, hypothèse, renouvellement ;
//   - Modification : saisie d'un devis existant ;
//   - Visualisation : fiche du devis ;
//   - Edition : récapitulatif et offre de prix.
// =====================================================================
internal sealed class DroitsDevis(IDroits droits)
{
    // profil : gardé pour les appelants ; les droits sont toujours ceux de l'utilisateur de la session (IDroits)
    public async Task<DroitsEcranDevis> LireAsync(string profil, CancellationToken ct = default)
    {
        // Une seule lecture par programme pour les cinq droits
        var permis = await droits.DroitsAsync(
            [DroitsDevisCatalogue.Acceder, DroitsDevisCatalogue.Creer, DroitsDevisCatalogue.Modifier,
             DroitsDevisCatalogue.Detail, DroitsDevisCatalogue.Editer], ct);
        return new DroitsEcranDevis(
            Acces: permis.Contains(DroitsDevisCatalogue.Acceder),
            Creation: permis.Contains(DroitsDevisCatalogue.Creer),
            Modification: permis.Contains(DroitsDevisCatalogue.Modifier),
            Visualisation: permis.Contains(DroitsDevisCatalogue.Detail),
            Edition: permis.Contains(DroitsDevisCatalogue.Editer));
    }

    // Représentant imposé (« mes devis ») : portée du droit d'accès aux devis ; null = pas de restriction
    public async Task<int?> RepresentantImposeAsync(CancellationToken ct = default) =>
        PorteeRepresentant.RepresentantImpose(await droits.PorteeAsync(DroitsDevisCatalogue.Acceder, ct));

    public static string Message(string action) => $"Votre profil n'a pas le droit {action}.";
}
