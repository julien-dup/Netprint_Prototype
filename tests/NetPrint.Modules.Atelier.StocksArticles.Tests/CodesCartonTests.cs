using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Code d'un carton (lot SA5) : OPR sur 6 chiffres puis carton sur 4 (étiquette carton, contenu d'un conditionnement)
public class CodesCartonTests
{
    [Fact]
    public void Code_de_l_etiquette() => Assert.Equal("0012340007", CodesCarton.Code(1234, 7));

    [Theory]
    [InlineData("0012340007", 1234, 7)]
    [InlineData(" 12340012 ", 1234, 12)]
    public void Code_lu(string code, int opr, int carton) => Assert.Equal((opr, carton), CodesCarton.Lire(code));

    [Theory]
    [InlineData("")]
    [InlineData("1234")]
    [InlineData("12A40007")]
    [InlineData("0000000007")]
    [InlineData("0012340000")]
    public void Code_invalide(string code) => Assert.Null(CodesCarton.Lire(code));
}
