using NetPrint.Socle.Modules;

namespace NetPrint.Socle.Tests;

// Recherche unique de la barre d'application (lot Portail-b)
public class RechercheGlobaleTests
{
    [Theory]
    [InlineData("12345", 12345)]
    [InlineData("  68916/9 ", 68916)]
    [InlineData("12345-1", 12345)]
    [InlineData("12345/1/0", 12345)]
    [InlineData("999999999", 999999999)]
    public void Un_nombre_est_un_numero(string saisie, int numero)
    {
        var s = SaisieRecherche.Analyser(saisie);
        Assert.Equal(NatureRecherche.Numero, s.Nature);
        Assert.Equal(numero, s.Numero);
    }

    [Theory]
    [InlineData("dupont")]
    [InlineData("3M France")]
    [InlineData("12 rue")]
    [InlineData("A1")]
    public void Un_texte_est_un_nom(string saisie)
    {
        var s = SaisieRecherche.Analyser(saisie);
        Assert.Equal(NatureRecherche.Nom, s.Nature);
        Assert.Equal(saisie.Trim(), s.Texte);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("0")]
    [InlineData("1234567890")]
    public void Saisie_inutilisable(string? saisie) =>
        Assert.Equal(NatureRecherche.Vide, SaisieRecherche.Analyser(saisie).Nature);

    [Fact]
    public void Tri_dans_l_ordre_du_flux_puis_le_plus_recent()
    {
        var triees = RechercheGlobale.Trier([
            new(8, "Facture", "F", "", "f"),
            new(1, "Devis", "D ancien", "", "d1", new DateOnly(2024, 1, 1)),
            new(6, "BL", "B", "", "b"),
            new(1, "Devis", "D récent", "", "d2", new DateOnly(2026, 1, 1)),
            new(2, "Commande", "C", "", "c")]);

        Assert.Equal(["d2", "d1", "c", "b", "f"], triees.Select(c => c.Url));
    }

    [Fact]
    public void Une_seule_fiche_est_ouverte_directement()
    {
        Assert.Equal("logistique/bl/5", RechercheGlobale.OuvertureDirecte([new(6, "BL", "5", "", "logistique/bl/5")]));
        Assert.Null(RechercheGlobale.OuvertureDirecte([]));
        Assert.Null(RechercheGlobale.OuvertureDirecte([new(6, "BL", "5", "", "a"), new(8, "Facture", "5", "", "b")]));
    }

    [Fact]
    public void Adresses()
    {
        Assert.Equal("recherche?q=dupont%20%26%20fils", RechercheGlobale.UrlPage(" dupont & fils "));
        Assert.Equal("ventes/devis?gen=411000&cli=1234", RechercheGlobale.UrlListeClient("/ventes/devis", 411000, 1234));
    }
}
