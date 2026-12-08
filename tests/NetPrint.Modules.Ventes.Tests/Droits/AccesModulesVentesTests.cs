using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Tests.Commandes;

namespace NetPrint.Modules.Ventes.Tests.Droits;

// Accès aux modules de Ventes par le service unique IDroits (DroitAcces de VentesModule), sur des options PRT000P1 simulées
// (DroitsSimules : les mêmes options pour tous les programmes). Sans base.
public sealed class AccesModulesVentesTests
{
    //                                       Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
    private static readonly string[] TotalInterdit = ["**", "", "", "", "", "", "", ""];

    [Fact]
    public async Task Le_Total_interdit_ferme_les_modules_a_programme_mais_pas_les_Clients()
    {
        var droits = new DroitsSimules { Options = TotalInterdit };

        Assert.False(await droits.PeutAsync(DroitsVentesCatalogue.AccederDisponibilite));
        Assert.False(await droits.PeutAsync(DroitsVentesCatalogue.AccederProduits));
        Assert.False(await droits.PeutAsync(DroitsVentesCatalogue.AccederProformas));
        Assert.False(await droits.PeutAsync(DroitsVentesCatalogue.AccederArticles));
        // Clients : aucun programme PRT000P1, jamais refusé par l'ancien système
        Assert.True(await droits.PeutAsync(DroitsVentesCatalogue.AccederClients));
    }

    [Fact]
    public async Task Sans_ligne_les_modules_sont_ouverts()
    {
        var droits = new DroitsSimules();

        var permis = await droits.DroitsAsync([DroitsVentesCatalogue.AccederDisponibilite, DroitsVentesCatalogue.AccederProduits,
            DroitsVentesCatalogue.AccederProformas, DroitsVentesCatalogue.AccederArticles, DroitsVentesCatalogue.AccederClients]);

        Assert.Equal(5, permis.Count);
    }
}
