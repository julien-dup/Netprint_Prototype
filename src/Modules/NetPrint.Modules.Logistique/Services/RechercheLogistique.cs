using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Logistique.Services;

// Recherche unique de la barre d'application (lot Portail-b) : bon de livraison d'un numéro (un résultat par BL,
// ses éléments regroupés : dossiers, client du premier élément).
internal sealed class RechercheLogistique(IConsultationBl bl) : IRechercheModule
{
    public async Task<IReadOnlyList<Correspondance>> RechercherNumeroAsync(int numero, CancellationToken ct = default)
    {
        try
        {
            var elements = await bl.RechercherAsync(new CriteresBl { NumeroBl = numero }, ct);
            return elements.Lignes.GroupBy(e => e.NumeroBl).Select(g =>
            {
                var premier = g.OrderBy(e => e.Element).First();
                var dossiers = string.Join(", ", g.Where(e => e.Dossier > 0)
                    .Select(e => e.CleDossier.Trim() == "" ? $"{e.Dossier}" : $"{e.Dossier}/{e.CleDossier.Trim()}").Distinct());
                var client = premier.MotDirecteur.Trim() != "" ? premier.MotDirecteur.Trim() : premier.NomClient.Trim();
                var detail = string.Join(" · ", new[] { client, dossiers != "" ? $"dossier {dossiers}" : "", premier.Ville.Trim() }
                    .Where(p => p != ""));
                return new Correspondance(6, "BL", $"{g.Key}", detail, $"logistique/bl/{g.Key}", premier.DateExpedition);
            }).ToList();
        }
        catch (RegleMetierException)
        {
            return [];
        }
    }

    public IReadOnlyList<LienClient> LiensClient(int compteGeneral, int compteClient) =>
        [new(6, "truck", "Bons de livraison", RechercheGlobale.UrlListeClient("logistique/bl", compteGeneral, compteClient))];
}
