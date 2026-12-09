using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Tests;

// Consultations communes aux versions (consultation d'une référence remontée au socle au lot SA1)
public class ConsultationsCommunesTests
{
    [Theory]
    [InlineData("A01", "A01%")]
    [InlineData("A_1", @"A\_1%")]
    [InlineData("50%", @"50\%%")]
    [InlineData(@"A\B", @"A\\B%")]
    public void Debut_d_emplacement(string saisie, string attendu) =>
        Assert.Equal(attendu, ReglesConsultationCommunes.DebutEmplacement(saisie));

    [Fact]
    public void Unites_en_stock_hors_statuts_0_5_6_7() =>
        Assert.Equal(["0", "5", "6", "7"], ReglesConsultationCommunes.StatutsHorsStock);

    [Fact]
    public void Le_droit_de_consultation_commun_est_celui_des_terminaux() =>
        Assert.Equal("auto_consultation", DroitsCommuns.Consultation);

    [Theory]
    [InlineData("A0102", 1, 2, 2, "A.01.02")]
    [InlineData("A0102", 1, 2, 0, "A.01")]
    [InlineData("KIM01", 3, 2, 0, "KIM.01")]
    [InlineData("888", 3, 0, 0, "888")]
    public void Emplacement_mis_en_forme(string code, int l1, int l2, int l3, string attendu) =>
        Assert.Equal(attendu, ReglesConsultationCommunes.FormaterEmplacement(code, l1, l2, l3));
}
