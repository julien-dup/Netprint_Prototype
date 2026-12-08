using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Tablette « Stocks articles » : lectures DB2. Règles et requêtes reprises du service PHP rest_netprint (contrôleur
// ArticlesController : controleSSCC, getEntite…), mais paramétrées et limitées à la société de la session. La connexion,
// les comptes USERS_TAB et les paramètres de la société sont lus par le socle (AtelierDb2).
// =====================================================================
internal sealed partial class StocksArticlesDb2(IConfiguration config, ILogger<StocksArticlesDb2> journal, VersionsDeclarees versions)
    : AtelierDb2(config, journal, versions)
{
    // Droits AUTO_* de USERS_TAB lus par login (ArticlesController) : nom renvoyé au terminal → colonne (déclarés au socle avec
    // la version STOCKSARTICLES). AUTO_PARAM (paramétrage du terminal) n'est pas repris : les paramètres sont ceux de la
    // société ; AUTO_RETOUR_MAG, AUTO_REFENTE, AUTO_REG_UNITE, AUTO_TRANSFERT_MP sont lues par le PHP mais inutilisées.
    public static readonly IReadOnlyDictionary<string, string> ColonnesDroits = new Dictionary<string, string>
    {
        [DroitsStocks.DeclarationFab] = "AUTO_DECLARATION_FAB",
        [DroitsStocks.MiseEnStock] = "AUTO_MISE_EN_STOCK",
        [DroitsStocks.SortiePrepa] = "AUTO_SORTIE_PREPA",
        [DroitsStocks.MiseEnStockSurplus] = "AUTO_MISE_EN_STOCK_SURPLUS",
        [DroitsStocks.TransfertSurplus] = "AUTO_TRANSFERT_SURPLUS",
        [DroitsStocks.TransfertEmplacement] = "AUTO_TRANSFERT_EMPLACEMENT",
        [DroitsStocks.Conditionnement] = "AUTO_CONDITIONNEMENT",
        [DroitsStocks.Consultation] = "AUTO_CONSULTATION",
        [DroitsStocks.Destruction] = "AUTO_DESTRUCTION",
        [DroitsStocks.Inventaire] = "AUTO_INVENTAIRE",
    };
}
