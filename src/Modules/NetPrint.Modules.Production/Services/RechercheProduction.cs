using NetPrint.Modules.Production.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Production.Services;

// Recherche unique de la barre d'application (lot Portail-b) : dossiers de fabrication (types 1 et 2) d'un numéro.
// Avec la recherche des commandes (Ventes, types 3 et 4), un n° de dossier ouvre la bonne fiche quel que soit son type
// (accès direct par n°, décision du 13/11) ; un OF et la commande qu'il sert peuvent avoir le même n° avec deux clés.
internal sealed class RechercheProduction(IConsultationDossiers dossiers) : IRechercheModule
{
    public async Task<IReadOnlyList<Correspondance>> RechercherNumeroAsync(int numero, CancellationToken ct = default)
    {
        try
        {
            return (await dossiers.DossiersDuNumeroAsync(numero, ct)).Select(d => new Correspondance(3, d.LibelleType, d.Libelle,
                Detail(d.NomClient, d.Designation, d.Quantite > 0 ? $"{d.Quantite:N0} ex." : "", d.Solde ? "soldé" : ""),
                UrlsProduction.Dossier(d.Numero, d.Cle), d.DateOuverture)).ToList();
        }
        catch (RegleMetierException)
        {
            return [];
        }
    }

    public IReadOnlyList<LienClient> LiensClient(int compteGeneral, int compteClient) =>
        [new(3, "factory", "Dossiers de fabrication", RechercheGlobale.UrlListeClient("production/dossiers", compteGeneral, compteClient))];

    private static string Detail(params string[] parties) => string.Join(" · ", parties.Select(p => p.Trim()).Where(p => p != ""));
}
