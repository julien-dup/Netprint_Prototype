using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Envoi des offres de prix, lot O4 : règles sans base ni messagerie
public class EnvoiOffresTests
{
    [Fact]
    public void Adresses_separees_par_point_virgule_ou_virgule_sans_doublon()
    {
        var adresses = EnvoiOffresService.Adresses(["a@x.fr; b@x.fr", "c@x.fr,a@X.FR", "", "pas une adresse"]);
        Assert.Equal(new[] { "a@x.fr", "b@x.fr", "c@x.fr" }, adresses);
    }

    [Fact]
    public void Adresse_invalide_ignoree() => Assert.Empty(EnvoiOffresService.Adresses(["bonjour", " ", "@", "a@"]));
}
