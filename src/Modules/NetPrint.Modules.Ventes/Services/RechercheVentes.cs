using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Modules;

namespace NetPrint.Modules.Ventes.Services;

// Recherche unique de la barre d'application (lot Portail-b) : devis et commandes (dossiers) d'un numéro.
// Mêmes services que les listes : le représentant imposé (B000F.ILIMIT = 'O') limite ce qui est trouvé.
internal sealed class RechercheVentes(IConsultationDevis devis, IConsultationCommandes commandes) : IRechercheModule
{
    public async Task<IReadOnlyList<Correspondance>> RechercherNumeroAsync(int numero, CancellationToken ct = default)
    {
        var resultat = new List<Correspondance>();

        var contexteDevis = await devis.LireContexteAsync(ct);
        try
        {
            var lignes = await devis.RechercherAsync(
                new CriteresDevis { Numero = numero, Representant = contexteDevis.RepresentantImpose }, ct);
            foreach (var l in lignes.Lignes)
                resultat.Add(new(1, "Devis", l.Cle.Libelle,
                    Detail(l.NomClientProspect, $"{l.Designation1} {l.Designation2}".Trim(), l.Quantite > 0 ? $"{l.Quantite:N0} ex." : ""),
                    $"ventes/devis/{l.Cle.Numero}/{l.Cle.Version}/{l.Cle.Hypothese}/{l.Cle.TypeCout}", l.DateDevis));
        }
        catch (RegleMetierException) { }   // critère refusé par la recherche : rien à proposer

        var contexteCommandes = await commandes.LireContexteAsync(ct);
        try
        {
            var trouvees = await commandes.RechercherAsync(new CriteresCommandes
            {
                Numero = numero,
                AvecSoldees = true,
                Representant = contexteCommandes.RepresentantImpose,
            }, ct);
            foreach (var c in trouvees.Commandes)
                resultat.Add(new(2, "Commande", c.Cle.Libelle,
                    Detail(c.NomClient, c.Designation, c.ReferenceCommandeClient != "" ? $"réf. {c.ReferenceCommandeClient}" : "",
                        c.Soldee ? "soldée" : ""),
                    c.Cle.Cle.Trim() == "" ? $"ventes/commandes/{c.Cle.Numero}" : $"ventes/commandes/{c.Cle.Numero}/{Uri.EscapeDataString(c.Cle.Cle)}",
                    c.DateOuverture));
        }
        catch (RegleMetierException) { }

        return resultat;
    }

    public IReadOnlyList<LienClient> LiensClient(int compteGeneral, int compteClient) =>
    [
        new(1, "file-text", "Devis", RechercheGlobale.UrlListeClient("ventes/devis", compteGeneral, compteClient)),
        new(2, "clipboard-list", "Commandes", RechercheGlobale.UrlListeClient("ventes/commandes", compteGeneral, compteClient)),
    ];

    private static string Detail(params string[] parties) =>
        string.Join(" · ", parties.Select(p => p.Trim()).Where(p => p != ""));
}
