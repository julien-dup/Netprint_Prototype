using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Consultations de StocksArticles (lot SA1) : SSCC court complété par la partie fixe (getEntite), paramètre de DOS159NAV
public class ReglesConsultationStocksTests
{
    [Fact]
    public void Sscc_de_9_caracteres_complete_par_la_partie_fixe() =>
        Assert.Equal("370085211123456789", ReglesConsultationStocks.Sscc("123456789", "370085211"));

    [Theory]
    [InlineData("370085211123456789")]
    [InlineData("12345678")]
    public void Sscc_d_une_autre_longueur_garde_tel_quel(string saisie) =>
        Assert.Equal(saisie, ReglesConsultationStocks.Sscc(saisie, "370085211"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Partie_fixe_absente_refusee(string? partieFixe)
    {
        var ex = Assert.Throws<RefusAtelierException>(() => ReglesConsultationStocks.Sscc("123456789", partieFixe));
        Assert.Contains("PARTIEFIXESSCC", ex.Message);
    }

    [Fact]
    public void Parametre_de_DOS159NAV() =>
        Assert.Equal("0008370085211123456789", ReglesConsultationStocks.ParametreReedition(8, "370085211123456789"));
}
