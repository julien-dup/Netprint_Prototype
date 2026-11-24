using NetPrint.Socle.Documents;

namespace NetPrint.Socle.Tests;

// Export Excel des grilles : une cellule affichée devient un vrai nombre ou une vraie date Excel, au même affichage ;
// tout ce qui n'en est pas sûrement un (codes à zéros de tête, dates impossibles) reste du texte.
public class ConversionCellulesTests
{
    [Theory]
    [InlineData("1 234,56", 1234.56, "#,##0.00")]
    [InlineData("1 234,56", 1234.56, "#,##0.00")]
    [InlineData("1 234,56", 1234.56, "#,##0.00")]
    [InlineData("1234,5", 1234.5, "0.0")]
    [InlineData("-12", -12, "0")]
    [InlineData("15 %", 0.15, "0%")]
    [InlineData("12,50 %", 0.125, "0.00%")]
    [InlineData("1 234,56 €", 1234.56, "#,##0.00 \"€\"")]
    [InlineData("0", 0, "0")]
    [InlineData("0,75", 0.75, "0.00")]
    public void Nombre_affiche_dans_une_colonne_nombre(string texte, double attendu, string format)
    {
        var v = ConversionCellules.Lire(texte, colonneNombre: true);
        Assert.Equal((decimal)attendu, Assert.IsType<decimal>(v.Valeur));
        Assert.Equal(format, v.Format);
    }

    [Theory]
    [InlineData("0041100", true)]
    [InlineData("07200", true)]
    [InlineData("1 234,56", false)]
    [InlineData("31/02/2026", false)]
    [InlineData("11/2026", false)]
    [InlineData("", true)]
    [InlineData("abc", true)]
    [InlineData("12 ex.", true)]
    public void Reste_du_texte(string texte, bool colonneNombre)
    {
        var v = ConversionCellules.Lire(texte, colonneNombre);
        Assert.Equal(texte, Assert.IsType<string>(v.Valeur));
        Assert.Null(v.Format);
    }

    [Fact]
    public void Date_dans_n_importe_quelle_colonne()
    {
        var v = ConversionCellules.Lire("23/11/2026", colonneNombre: false);
        Assert.Equal(new DateTime(2026, 11, 23), Assert.IsType<DateTime>(v.Valeur));
        Assert.Equal("dd/mm/yyyy", v.Format);
    }

    [Fact]
    public void Date_et_heure()
    {
        var v = ConversionCellules.Lire("23/11/2026 14:05", colonneNombre: true);
        Assert.Equal(new DateTime(2026, 11, 23, 14, 5, 0), Assert.IsType<DateTime>(v.Valeur));
        Assert.Equal("dd/mm/yyyy hh:mm", v.Format);
    }
}
