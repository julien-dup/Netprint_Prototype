namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Inventaire SSCC de StocksArticles (lot SA6) : SSCC pointés (pointeSSCC). Règles sans base, testées par
// NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesInventaire
{
    // SSCC écrit dans STOS20 : 9 caractères complétés par la partie fixe (refus si elle manque), puis complété à 18 par des
    // zéros à gauche (comme le PHP) ; plus de 18 caractères : null (code incorrect)
    public static string? Sscc(string saisie, string? partieFixe)
    {
        var s = ReglesConsultationStocks.Sscc(saisie, partieFixe);
        return s.Length > ReglesConsultationStocks.LongueurSscc ? null : s.PadLeft(ReglesConsultationStocks.LongueurSscc, '0');
    }
}
