using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Facturation.Services;

// Recherche unique de la barre d'application (lot Portail-b) : factures et avoirs d'un numéro (un même numéro peut
// revenir à des dates différentes : une ligne par facture).
internal sealed class RechercheFacturation(IConsultationFactures factures) : IRechercheModule
{
    public async Task<IReadOnlyList<Correspondance>> RechercherNumeroAsync(int numero, CancellationToken ct = default)
    {
        try
        {
            var trouvees = await factures.RechercherAsync(new CriteresFactures { Numero = numero }, ct);
            return trouvees.Lignes.Select(f => new Correspondance(8, f.Avoir ? "Avoir" : "Facture",
                $"{f.Numero} du {f.Date:dd/MM/yyyy}",
                string.Join(" · ", new[] { f.NomFacture.Trim(), $"{f.Ttc:N2} € TTC", f.Statut }.Where(p => p != "")),
                $"facturation/factures/{f.Numero}/{f.Date:yyyyMMdd}", f.Date)).ToList();
        }
        catch (RegleMetierException)
        {
            return [];
        }
    }

    // Factures du client facturé (le donneur d'ordre se cherche dans la liste des factures)
    public IReadOnlyList<LienClient> LiensClient(int compteGeneral, int compteClient) =>
        [new(8, "receipt", "Factures", RechercheGlobale.UrlListeClient("facturation/factures", compteGeneral, compteClient))];
}
