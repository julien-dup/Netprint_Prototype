using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Modules.Ventes.Donnees;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Recette du 13/11 : n° provisoire d'un nouveau devis, lu dans le compteur AA00082 SANS le réserver (lecture seule)
public sealed class NumeroProvisoireDb2Tests
{
    [FactDb2]
    public async Task Le_numero_provisoire_est_lu_sans_toucher_au_compteur()
    {
        var enregistrement = new EnregistrementDevisDb2(BaseDeTest.Configuration, NullLogger<EnregistrementDevisDb2>.Instance);
        var creation = new CreationDevisDb2(BaseDeTest.Configuration, enregistrement, NullLogger<CreationDevisDb2>.Instance);

        var premier = await creation.NumeroProvisoireAsync(BaseDeTest.Societe, "C");
        var second = await creation.NumeroProvisoireAsync(BaseDeTest.Societe, "C");

        Assert.NotNull(premier);
        Assert.True(premier > 0);
        Assert.Equal(premier, second);   // rien n'est réservé : deux lectures donnent le même n°
    }
}
