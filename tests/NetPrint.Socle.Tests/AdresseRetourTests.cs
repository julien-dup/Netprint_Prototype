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

    // Navigation depuis une page (choix de société Entra) : toujours sur la base de l'application, même pour
    // « /http://autre.site » (locale, mais absolue une fois le « / » de tête retiré)
    [Theory]
    [InlineData("/http://exemple.com", "https://serveur/netprint/http://exemple.com")]
    [InlineData("/", "https://serveur/netprint/")]
    [InlineData("/j/abc?x=1", "https://serveur/netprint/j/abc?x=1")]
    [InlineData("//exemple.com", "https://serveur/netprint/")]
    [InlineData(null, "https://serveur/netprint/")]
    public void Adresse_absolue_ancree_sur_l_application(string? retour, string attendu)
    {
        Assert.Equal(attendu, AdresseRetour.Absolue("https://serveur/netprint/", retour));
        Assert.StartsWith("https://serveur/netprint/", AdresseRetour.Absolue("https://serveur/netprint", retour));
    }
}
