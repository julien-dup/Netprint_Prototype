using NetPrint.Noyau.Utilisateurs;

namespace NetPrint.Noyau.Tests;

// Recherche des correspondances sur NP11F (lecture seule) : « % » et « _ » saisis ne sont pas des jokers (LIKE … ESCAPE)
public class CorrespondancesEntraRechercheDb2Tests
{
    [FactDb2]
    public async Task Jokers_saisis_pris_a_la_lettre()
    {
        var service = new CorrespondancesEntraDb2(BaseDeTest.Configuration);
        // Sans échappement, « % » et « _ » trouveraient toutes les lignes ; aucun profil ni nom ne contient ces caractères
        Assert.Empty(await service.RechercherAsync(new CriteresCorrespondances(null, "%", null, null)));
        Assert.Empty(await service.RechercherAsync(new CriteresCorrespondances(null, null, "_", null)));
    }
}
