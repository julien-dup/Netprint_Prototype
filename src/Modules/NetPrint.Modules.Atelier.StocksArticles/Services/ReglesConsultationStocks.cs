using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Consultations de StocksArticles (lot SA1) : règles sans base. Testées par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesConsultationStocks
{
    // Plafond de la consultation d'un emplacement (comme PPG) : une saisie trop courte ramènerait tout le stock
    public const int MaximumUnitesEmplacement = 500;

    // Longueur d'un SSCC (PROD_ENTITE.NUMERO_SSCC lu par le PHP) et longueur d'un SSCC court (scan des étiquettes de l'atelier)
    public const int LongueurSscc = 18;
    public const int LongueurSsccCourt = 9;

    // getEntite : un SSCC de 9 caractères est complété par la partie fixe de la société (custom.ini partieFixeSSCC) ; partie
    // fixe non paramétrée : refus (le PHP aurait cherché un SSCC tronqué)
    public static string Sscc(string saisie, string? partieFixe)
    {
        saisie = (saisie ?? "").Trim();
        if (saisie.Length != LongueurSsccCourt) return saisie;
        return string.IsNullOrWhiteSpace(partieFixe)
            ? throw new RefusAtelierException(
                $"La partie fixe des SSCC n'est pas paramétrée pour la société (paramètre {ParametresStocks.Domaine} / {ParametresStocks.PartieFixeSscc}).", saisie)
            : partieFixe.Trim() + saisie;
    }

    // Paramètre de DOS159NAV (editeEtiquetteSSCC d'ArticlesController) : société sur 4, puis le SSCC (sans profil d'impression)
    public static string ParametreReedition(int societe, string sscc) => $"{societe:0000}{sscc.Trim()}";
}
