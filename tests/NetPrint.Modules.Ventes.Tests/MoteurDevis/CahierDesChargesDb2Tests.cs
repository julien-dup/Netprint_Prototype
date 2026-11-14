using NetPrint.Modules.Ventes.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Recette du 13/11 : lecture réelle du cahier des charges (CLICCE, CCCHAP, CLICCD) sur NP11F, lecture seule
public sealed class CahierDesChargesDb2Tests(ITestOutputHelper sortie)
{
    [FactDb2]
    public void Cahier_des_charges_du_client_YQUEM_comme_l_ecran_A550R()
    {
        var chargement = new ChargementDevisDb2(BaseDeTest.Configuration);

        // Client de la capture de la recette : société 22, 411022 81052 (YQUEM)
        var chapitres = chargement.LireCahierDesCharges(22, 411022, 81052);

        Assert.All(chapitres, c => Assert.NotEmpty(c.Lignes));
        Assert.Equal("Devis-Commande", chapitres[0].Titre);
        Assert.Contains(chapitres, c => c.Titre.StartsWith("Conditionnement", StringComparison.Ordinal) && c.Lignes.Count > 10);
        foreach (var c in chapitres) sortie.WriteLine($"{c.Code} {c.Titre} : {c.Lignes.Count} ligne(s)");
    }

    // Recherche du n° d'étude : études du client, les plus récentes d'abord (lecture seule)
    [FactDb2]
    public void Etudes_du_client_lues_les_plus_recentes_d_abord()
    {
        var chargement = new ChargementDevisDb2(BaseDeTest.Configuration);

        var etudes = chargement.LireEtudes(22, 411022, 81052, 0);

        Assert.Equal(etudes.OrderByDescending(e => e.Numero).Select(e => e.Numero), etudes.Select(e => e.Numero));
        Assert.True(etudes.Count <= 500);
        sortie.WriteLine($"{etudes.Count} étude(s) ; {string.Join(" | ", etudes.Take(5).Select(e => $"{e.Numero} {e.Designation}"))}");
    }
}
