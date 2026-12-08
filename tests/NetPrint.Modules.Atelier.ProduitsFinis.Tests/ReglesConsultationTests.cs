using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Consultations (lot T2) : docs/atelier/analyse-T2.md
public class ReglesConsultationTests
{
    [Theory]
    [InlineData("A01", "A01%")]
    [InlineData("A_1", @"A\_1%")]
    [InlineData("50%", @"50\%%")]
    [InlineData(@"A\B", @"A\\B%")]
    public void Debut_d_emplacement(string saisie, string attendu) => Assert.Equal(attendu, ReglesConsultation.DebutEmplacement(saisie));

    [Fact]
    public void Parametre_de_DOS158NAV_societe_SSCC_profil()
    {
        var p = ReglesConsultation.ParametreReedition(8, "000123456", "edit01");
        Assert.Equal(4 + 18 + 10, p.Length);
        Assert.Equal("0008000123456         EDIT01    ", p);
    }

    [Fact]
    public void Profil_d_impression_tronque_a_10() =>
        Assert.EndsWith("ABCDEFGHIJ", ReglesConsultation.ParametreReedition(8, "1", "abcdefghijkl"));

    [Fact]
    public void Profil_d_impression_vide() =>
        Assert.Equal("00081" + new string(' ', 17 + 10), ReglesConsultation.ParametreReedition(8, "1", ""));

    [Theory]
    [InlineData("012345", "01234/5")]
    [InlineData("", "")]
    public void OF_d_une_ligne_de_stock(string lot, string attendu) =>
        Assert.Equal(attendu, new StockEmplacement(1, "", lot, "", "", 0, 0, []).Of);

    [Fact]
    public void Fonctions_de_consultation_livrees()
    {
        var livrees = FonctionsAtelier.Visibles([DroitsAtelier.Consultation]).Where(f => f.Livree).Select(f => f.Rang);
        Assert.Equal(new[] { 13, 14, 15 }, livrees);
    }
}
