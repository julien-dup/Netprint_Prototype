namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

// =====================================================================
// Prépa CFP (lot CF2) : calculs de CFPpreBL (articles_controllerCFP.php de rest_netprintGRA) sur une ligne du pré-BL.
// Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesPrepaCfp
{
    // Palettes incomplètes : unités de la ligne moins les palettes complètes, au plus 1 (comme le PHP)
    public static int PalettesIncompletes(int unites, int completes) => Math.Min(unites - completes, 1);

    // Quantité du colis incomplet : reste de la quantité préparée divisée par le colisage de la ligne (EXP510.DEEMBPE), à
    // défaut celui de l'article (DEMBP1) ; 0 sans colisage (le PHP divisait alors par zéro)
    public static decimal ColisIncomplet(decimal preparee, decimal colisageLigne, decimal colisageArticle)
    {
        var colisage = colisageLigne > 0 ? colisageLigne : colisageArticle;
        return colisage > 0 ? preparee % colisage : 0;
    }

    // Ligne clôturée (EXP516.DCLOTU = O)
    public static bool Cloturee(string dclotu) => dclotu.Trim() == "O";
}
