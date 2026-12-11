using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Clôture de l'OPR de StocksArticles PETREL (lot PET3, PETclotureOPR) : refus dans l'ordre du PHP, courriel à l'assistante
public class ReglesClotureOprTests
{
    [Theory]
    [InlineData(2, 5, 1, "Clôture impossible : il reste 2 carton(s) ouvert(s).")]
    [InlineData(0, 5, 1, "Clôture impossible : il reste 5 unité(s) non conditionnée(s).")]
    [InlineData(0, 0, 1, "Clôture impossible : il reste 1 ligne(s) à préparer.")]
    [InlineData(0, 0, 0, null)]
    public void Refus_dans_l_ordre_du_PHP(int cartons, int unites, int lignes, string? attendu) =>
        Assert.Equal(attendu, ReglesClotureOpr.Refus(cartons, unites, lignes));

    [Fact]
    public void Texte_du_courriel()
    {
        var texte = ReglesClotureOpr.Texte(4521, " DUPONT ", "CLARINS",
        [
            new LigneClotureOpr(12345, "A", "ART1", "01", "Étui", 500, "UN"),
            new LigneClotureOpr(12346, "B", "ART2", "", "Notice", 2.5m, ""),
        ]);
        Assert.Equal(
            "L'OPR 4521 vient d'être clôturé par DUPONT.\n\nCommandes concernées pour le client CLARINS :"
            + "\n- 12345/A Article : ART1 01 Étui - Quantité préparée : 500 UN"
            + "\n- 12346/B Article : ART2  Notice - Quantité préparée : 2,5",
            texte);
    }

    [Fact]
    public void Texte_sans_ligne() => Assert.Equal("L'OPR 7 vient d'être clôturé par X.", ReglesClotureOpr.Texte(7, "X", "", []));

    [Fact]
    public void Objet() => Assert.Equal("Clôture OPR 4521", ReglesClotureOpr.Objet(4521));

    [Fact]
    public void Adresses_non_vides_et_uniques() =>
        Assert.Equal(["a@petrel.fr", "b@petrel.fr"], ReglesClotureOpr.Adresses([" a@petrel.fr ", "", "A@PETREL.FR", "b@petrel.fr"]));
}
