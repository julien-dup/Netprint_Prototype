using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Tests.MoteurDevis;

namespace NetPrint.Modules.Ventes.Tests.Decomposition;

// Empreinte de la décomposition (saisie + ventilation + légende), lecture seule sur NP11F de test
public class EmpreinteDecompositionDb2Tests
{
    [FactDb2]
    public async Task L_empreinte_est_stable_et_differe_de_celle_de_la_saisie()
    {
        var enregistrement = new EnregistrementDevisDb2(BaseDeTest.Configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<EnregistrementDevisDb2>.Instance);
        var db = new DecompositionDevisDb2(BaseDeTest.Configuration, enregistrement);
        foreach (var cle in ChargementDevisDb2Tests.DevisRecents(3))
        {
            var empreinte = await db.LireEmpreinteAsync(BaseDeTest.Societe, cle);
            Assert.Equal(empreinte, await db.LireEmpreinteAsync(BaseDeTest.Societe, cle));
            Assert.NotEqual(await enregistrement.LireEmpreinteAsync(BaseDeTest.Societe, cle), empreinte);
        }
    }
}
