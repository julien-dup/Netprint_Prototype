using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Étiquette GS1 d'une palette (ControleCodeBarre de FEN_DeclarationFab3, lot SA2) : lecture et refus de la tablette
public class ReglesCodeBarreTests
{
    private const string Sscc = "370085211123456789";
    private const string Etiquette = "241ART001|1012345A|37500|00" + Sscc;

    [Fact]
    public void Etiquette_complete_lue()
    {
        var l = ReglesCodeBarre.Lire(Etiquette);
        Assert.Equal(new LectureCodeBarre("ART001", "12345A", "500", Sscc, true), l);
        Assert.Null(ReglesCodeBarre.Refus(l, "ART001", 12345, "A"));
    }

    [Fact]
    public void Sans_separateur_c_est_un_sscc()
    {
        var l = ReglesCodeBarre.Lire(" 123456789 ");
        Assert.Equal(new LectureCodeBarre("", "", "", "123456789", false), l);
        Assert.Null(ReglesCodeBarre.Refus(l, "ART001", 12345, "A"));
    }

    [Fact]
    public void Caractere_gs_vaut_separateur() =>
        Assert.Equal(ReglesCodeBarre.Lire(Etiquette), ReglesCodeBarre.Lire(Etiquette.Replace('|', (char)29)));

    [Theory]
    [InlineData("12345/A")]
    [InlineData("012345a")]
    public void Of_choisi_compare_sans_barre_ni_casse(string ofEtiquette) =>
        Assert.Null(ReglesCodeBarre.Refus(ReglesCodeBarre.Lire($"241ART001|10{ofEtiquette}|37500|00{Sscc}"), "ART001", 12345, "A"));

    [Fact]
    public void Article_different_refuse() =>
        Assert.Equal(ReglesCodeBarre.ArticleDifferent, ReglesCodeBarre.Refus(ReglesCodeBarre.Lire(Etiquette), "ART002", 12345, "A"));

    [Fact]
    public void Of_different_refuse() =>
        Assert.Equal(ReglesCodeBarre.OfDifferent, ReglesCodeBarre.Refus(ReglesCodeBarre.Lire(Etiquette), "ART001", 12346, "A"));

    [Fact]
    public void Article_et_of_differents_refuses() =>
        Assert.Equal(ReglesCodeBarre.ArticleEtOfDifferents, ReglesCodeBarre.Refus(ReglesCodeBarre.Lire(Etiquette), "ART002", 12346, "A"));

    [Theory]
    [InlineData("37008521112345678")]
    [InlineData("3700852111234567890")]
    [InlineData("")]
    public void Sscc_different_de_18_caracteres_refuse(string sscc) =>
        Assert.Equal(ReglesCodeBarre.SsccIncorrect,
            ReglesCodeBarre.Refus(ReglesCodeBarre.Lire($"241ART001|1012345A|37500|00{sscc}"), "ART001", 12345, "A"));

    [Fact]
    public void Mouvements_seul_le_sscc_compte()
    {
        Assert.Null(ReglesCodeBarre.RefusSscc(ReglesCodeBarre.Lire("241AUTRE|1099999Z|37500|00" + Sscc)));
        Assert.Null(ReglesCodeBarre.RefusSscc(ReglesCodeBarre.Lire("123456789")));
        Assert.Equal(ReglesCodeBarre.SsccIncorrect, ReglesCodeBarre.RefusSscc(ReglesCodeBarre.Lire("241ART001|0012345")));
    }

    [Fact]
    public void Prepa_l_article_compte_pas_l_of()
    {
        Assert.Null(ReglesCodeBarre.RefusArticle(ReglesCodeBarre.Lire("241ART001|1099999Z|37500|00" + Sscc), "ART001"));
        Assert.Equal(ReglesCodeBarre.ArticleDifferent, ReglesCodeBarre.RefusArticle(ReglesCodeBarre.Lire(Etiquette), "ART002"));
        Assert.Null(ReglesCodeBarre.RefusArticle(ReglesCodeBarre.Lire("123456789"), "ART002"));
    }
}
