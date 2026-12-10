using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Inventaire SSCC (lot SA6) : SSCC écrits dans STOS20
public class ReglesInventaireTests
{
    [Theory]
    [InlineData("370085211123456789", "370085211123456789")]
    [InlineData("123456789", "370085211123456789")]
    [InlineData("1234567890", "000000001234567890")]
    public void Sscc_pointe(string saisie, string attendu) => Assert.Equal(attendu, ReglesInventaire.Sscc(saisie, "370085211"));

    [Fact]
    public void Sscc_trop_long_refuse() => Assert.Null(ReglesInventaire.Sscc("3700852111234567890", "370085211"));
}
