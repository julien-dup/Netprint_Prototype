using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Enregistrement de la saisie (lot S4a) : verrou PRTLCK et empreinte. Aucun test n'écrit dans les tables du devis ;
// le test du verrou écrit puis supprime sa propre entrée dans PRTLCK (profils fictifs).
public class EnregistrementDevisDb2Tests
{
    [Fact]
    public void La_cle_du_verrou_suit_la_convention_SSSSCDDDDDVH()
    {
        Assert.Equal("0008C1545212", EnregistrementDevisDb2.CleVerrou(8, new CleDevis(15452, 1, 2, "C")));
        Assert.Equal("0001T0012300", EnregistrementDevisDb2.CleVerrou(1, new CleDevis(123, 0, 0, "T")));
    }

    [FactDb2]
    public async Task Le_verrou_refuse_un_autre_profil_et_accepte_le_meme()
    {
        var db = new EnregistrementDevisDb2(BaseDeTest.Configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<EnregistrementDevisDb2>.Instance);
        var cle = ChargementDevisDb2Tests.DevisRecents(1).Single();
        const string moi = "ZZTESTS4A", autre = "ZZTESTS4B";
        try
        {
            Assert.Null(await db.PoserVerrouAsync(BaseDeTest.Societe, cle, moi));
            Assert.Null(await db.PoserVerrouAsync(BaseDeTest.Societe, cle, moi));               // réentrant
            Assert.Equal(moi, await db.PoserVerrouAsync(BaseDeTest.Societe, cle, autre));       // refusé, détenteur indiqué
            await db.LibererVerrouAsync(BaseDeTest.Societe, cle, autre);                        // ne libère pas le verrou d'un autre
            Assert.Equal(moi, await db.PoserVerrouAsync(BaseDeTest.Societe, cle, autre));
        }
        finally
        {
            await db.LibererVerrouAsync(BaseDeTest.Societe, cle, moi);
            await db.LibererVerrouAsync(BaseDeTest.Societe, cle, autre);
        }
        Assert.Null(await db.PoserVerrouAsync(BaseDeTest.Societe, cle, autre));
        await db.LibererVerrouAsync(BaseDeTest.Societe, cle, autre);
    }

    [FactDb2]
    public async Task L_empreinte_est_stable_tant_que_le_devis_ne_change_pas()
    {
        var db = new EnregistrementDevisDb2(BaseDeTest.Configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<EnregistrementDevisDb2>.Instance);
        foreach (var cle in ChargementDevisDb2Tests.DevisRecents(3))
            Assert.Equal(await db.LireEmpreinteAsync(BaseDeTest.Societe, cle), await db.LireEmpreinteAsync(BaseDeTest.Societe, cle));
    }
}
