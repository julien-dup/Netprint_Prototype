using NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Tests;

// Prépa CFP (lot CF2) : calculs de CFPpreBL sur une ligne du pré-BL
public class ReglesPrepaCfpTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 3, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(5, 1, 1)]   // au plus une palette incomplète, comme le PHP
    public void Palettes_incompletes(int unites, int completes, int attendu) =>
        Assert.Equal(attendu, ReglesPrepaCfp.PalettesIncompletes(unites, completes));

    [Theory]
    [InlineData(250, 100, 40, 50)]   // colisage de la ligne prioritaire
    [InlineData(250, 0, 40, 10)]     // à défaut, celui de l'article
    [InlineData(200, 100, 40, 0)]
    [InlineData(250, 0, 0, 0)]       // sans colisage : 0 (le PHP divisait par zéro)
    public void Colis_incomplet(int preparee, int colisageLigne, int colisageArticle, int attendu) =>
        Assert.Equal(attendu, ReglesPrepaCfp.ColisIncomplet(preparee, colisageLigne, colisageArticle));

    [Theory]
    [InlineData("O", true)]
    [InlineData("O ", true)]
    [InlineData("", false)]
    [InlineData("N", false)]
    public void Ligne_cloturee(string dclotu, bool attendu) => Assert.Equal(attendu, ReglesPrepaCfp.Cloturee(dclotu));
}
