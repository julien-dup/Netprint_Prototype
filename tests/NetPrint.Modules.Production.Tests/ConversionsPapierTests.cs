using NetPrint.Noyau.Papier;

namespace NetPrint.Modules.Production.Tests;

// Port de STO141B (conversions depuis les feuilles et les mètres linéaires), utilisé par l'ouverture des OF
public sealed class ConversionsPapierTests
{
    [Fact]
    public void Meme_unite_quantite_inchangee() => Assert.Equal(1234.5m, ConversionsPapier.Convertir(1234.5m, "UN", "un", "F", 320, 450, 90));

    [Fact]
    public void Feuilles_en_kilos()
    {
        // 1 000 feuilles 320 × 450 en 90 g : 0,144 m² × 90 g = 12,96 g la feuille → 12,96 kg
        Assert.Equal(12.96m, ConversionsPapier.Convertir(1000, "UN", "KG", "F", 320, 450, 90));
    }

    [Theory]
    [InlineData("M2", 144)]       // 1 000 × 0,144 m²
    [InlineData("CM", 1.44)]      // cent mètres carrés
    [InlineData("CK", 0.1296)]    // cent kilos
    [InlineData("TO", 0.01296)]   // tonnes
    [InlineData("RA", 2)]         // rames de 500
    [InlineData("LM", 1)]         // le mille
    public void Feuilles_vers_les_autres_unites(string vers, double attendu) =>
        Assert.Equal((decimal)attendu, ConversionsPapier.Convertir(1000, "UN", vers, "F", 320, 450, 90));

    [Theory]
    [InlineData("KG", 33.75)]     // 1 500 m × 0,250 m × 90 g = 33 750 g
    [InlineData("M2", 375)]
    [InlineData("CM", 3.75)]
    [InlineData("CK", 0.3375)]
    [InlineData("TO", 0.03375)]
    public void Metres_lineaires_de_bobine(string vers, double attendu) =>
        Assert.Equal((decimal)attendu, ConversionsPapier.Convertir(1500, "ML", vers, "B", 250, 0, 90));

    [Fact]
    public void Feuille_ou_bobine_deduite_de_la_hauteur() =>
        Assert.Equal(33.75m, ConversionsPapier.Convertir(1500, "ML", "KG", "", 250, 0, 90));

    [Theory]
    [InlineData("UN", "ML", "F")]     // non prévue par STO141B
    [InlineData("ML", "KG", "F")]     // mètres de feuilles
    [InlineData("KG", "UN", "F")]     // depuis le kilo : pas repris ici
    public void Conversion_non_prevue(string de, string vers, string fb) =>
        Assert.Null(ConversionsPapier.Convertir(100, de, vers, fb, 320, 450, 90));
}
