using NetPrint.Socle.Session;

namespace NetPrint.Socle.Tests;

// Adresse de retour après connexion : seulement une adresse de l'application (pas de redirection vers un autre site)
public class AdresseRetourTests
{
    [Theory]
    [InlineData("/\t/x")]
    [InlineData("/\n/x")]
    [InlineData("/\r/x")]
    [InlineData("//x")]
    [InlineData("/\\x")]
    [InlineData("https://x")]
    [InlineData("x")]
    [InlineData("/ /x")]
    [InlineData("/ventes\u0000/x")]
    [InlineData("")]
    [InlineData(null)]
    public void Adresse_hors_application_donne_l_accueil(string? retour) =>
        Assert.Equal("/", AdresseRetour.Locale(retour));

    [Theory]
    [InlineData("/ventes/devis")]
    [InlineData("/")]
    [InlineData("/j/abc%2Fdef?x=1")]
    public void Adresse_de_l_application_acceptee(string retour) =>
        Assert.Equal(retour, AdresseRetour.Locale(retour));
}
