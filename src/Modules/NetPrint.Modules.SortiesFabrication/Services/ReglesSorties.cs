using NetPrint.Modules.SortiesFabrication.Partage;

namespace NetPrint.Modules.SortiesFabrication.Services;

// =====================================================================
// Règles de calcul des sorties de fabrication (DOS600, WinDev SortiesFabrication), sans accès base : testées seules
// (tests/NetPrint.Modules.SortiesFabrication.Tests).
// =====================================================================
internal static class ReglesSorties
{
    // Prix plafond des zones A700F.MVPUUS : au-delà, 0 (WinDev, anomalie A10 : signalé dans les journaux)
    public const decimal PrixMaximum = 99_999.9999m;

    // Unité de comptage « 999999999 » (AA00083.TNUM) : vaut 1 pour l'article (WinDev)
    public const decimal CoefficientSansUnite = 999_999_999m;

    // Type de stock de l'article (STO005 selon SPF010.ATYPEA / ATYFAC), comme GETTYPSTOC de DOS600 et le WinDev :
    // 1 négoce, 2 produit fini (P1 / P2 / P3 selon le type de facturation), 3 semi-fini ; sinon aucun (article non stocké)
    public static string TypeStock(ParametresSorties p, string typeArticle, string typeFacturation) => typeArticle.Trim() switch
    {
        "1" => p.StockNegoce,
        "2" => typeFacturation.Trim() switch { "1" => p.StockP1, "2" => p.StockP2, "3" => p.StockP3, _ => "" },
        "3" => p.StockSemiFini,
        _ => "",
    };

    // Article soldé après la sortie (AB0020.LASOLD = O) et état de la sortie (DOS010.SFTYPD D / P) : case « Solder »,
    // ou déjà fabriqué + saisi ≥ à fabriquer (WinDev ; DOS600 : strictement supérieur, décision : le WinDev, plus récent)
    public static bool Soldee(bool solder, int dejaFabrique, int saisi, int aFabriquer) => solder || dejaFabrique + saisi >= aFabriquer;

    // Type 1 (DOS600, message FAB0003) : le cumul fabriqué ne dépasse pas la quantité commandée + la tolérance, contrôle fait
    // seulement si les deux sont renseignées
    public static bool DepasseCommande(int commandee, int tolerance, int dejaFabrique, int saisi) =>
        commandee != 0 && tolerance != 0 && dejaFabrique + saisi > commandee + tolerance;

    // DLU du lot (AL00F.PLDLU, AAAAMMJJ) : celle de l'article à fabriquer (AB0020.LADLU) si elle est valide, sinon date de
    // sortie + ANBDLU mois de l'article, sinon aucune (0)
    public static int Dlu(int dluLigne, int moisDlu, DateOnly date)
    {
        if (DateValide(dluLigne)) return dluLigne;
        return moisDlu > 0 ? Aaaammjj(date.AddMonths(moisDlu)) : 0;
    }

    // Production déclarée (DOS005.POPT01 = O, CtrlValidCrea du WinDev) : total saisi d'un article comparé à la quantité
    // pointée dans l'atelier (somme PAT105F.SFQTE). Rien de pointé : pas de contrôle. Au-dessus, ou sous le pointé moins la
    // tolérance (PTOLCQ, %), message « forçable » : la saisie passe après confirmation (DOS600 et WinDev : 2e validation).
    public static string? EcartProductionDeclaree(int saisi, decimal declaree, decimal tolerancePourcent)
    {
        if (declaree == 0) return null;
        if (saisi > declaree)
            return $"la quantité saisie ({saisi:#,##0}) est supérieure à la quantité réellement fabriquée ({declaree:#,##0.##}).";
        var minimum = declaree * (100 - tolerancePourcent) / 100;
        return saisi < minimum
            ? $"la quantité saisie ({saisi:#,##0}) est inférieure à la quantité réellement fabriquée moins la tolérance ({minimum:#,##0.##})."
            : null;
    }

    // Surplus (DOS005.POPT07 = O) : article servant une commande, dont ce qui entre au dépôt principal, ajouté à ce qui y
    // est déjà sorti pour la même commande (DOS010), dépasse la quantité affectée à la commande
    public static bool EnSurplus(int commande, int quantiteAffectee, int auDepotPrincipal, int dejaSortiAuDepotPrincipal) =>
        commande != 0 && auDepotPrincipal > 0 && auDepotPrincipal + dejaSortiAuDepotPrincipal > quantiteAffectee;

    // Ventilation proposée (ouverture de FEN_SaisieSurplus) : les quantités saisies, regroupées par emplacement dans l'ordre de
    // saisie, vont au dépôt principal jusqu'à ce qu'il reste à affecter (affecté − déjà sorti au dépôt principal), le reste
    // au dépôt de surplus, sur le même emplacement. Observation : celle de la 1re répartition de l'emplacement.
    public static List<RepartitionSortie> VentilationSurplus(IEnumerable<RepartitionSortie> repartitions, int depotPrincipal,
        int depotSurplus, int quantiteAffectee, int dejaSortiAuDepotPrincipal)
    {
        var parEmplacement = repartitions.Where(r => (r.Quantite ?? 0) > 0)
            .GroupBy(r => (r.Emplacement ?? "").Trim().ToUpperInvariant())
            .Select(g => (Emplacement: g.Key, Quantite: g.Sum(r => r.Quantite ?? 0), Observation: g.First().Observation ?? ""));
        var reste = Math.Max(0, quantiteAffectee - dejaSortiAuDepotPrincipal);
        var proposition = new List<RepartitionSortie>();
        foreach (var (emplacement, quantite, observation) in parEmplacement)
        {
            var principal = Math.Min(quantite, reste);
            reste -= principal;
            if (principal > 0)
                proposition.Add(new RepartitionSortie { Quantite = principal, Depot = depotPrincipal, Emplacement = emplacement, Observation = observation });
            if (quantite - principal > 0)
                proposition.Add(new RepartitionSortie { Quantite = quantite - principal, Depot = depotSurplus, Emplacement = emplacement, Observation = observation });
        }
        return proposition;
    }

    // Nombre de caisses pour une quantité fabriquée (WinDev) : arrondi supérieur de quantité ÷ emballage par × PSCOEF ; emballage
    // par saisi, sinon celui de l'article, sinon quantité × PSCOEF
    public static int NombreCaisses(int quantite, int emballageSaisi, int emballageArticle, decimal coefficient)
    {
        var emballage = emballageSaisi > 0 ? emballageSaisi : emballageArticle;
        var caisses = emballage > 0 ? (decimal)quantite / emballage * coefficient : quantite * coefficient;
        return (int)Math.Ceiling(caisses);
    }

    // Événement 9011 (EVE005.EVAOP1 = O) : article soldé avec moins que l'affecté à la commande, ou que l'à fabriquer s'il
    // n'y a pas d'affecté
    public static bool SoldeInsuffisant(int cumulFabrique, int quantiteAffectee, int aFabriquer) =>
        quantiteAffectee > 0 ? cumulFabrique < quantiteAffectee : cumulFabrique < aFabriquer;

    // Prix unitaire de l'entrée en stock MS (DOS005.POPT04 = O), selon AA0007.SOP20 (WinDev, DOS600 SPPU) :
    //   blanc, 1 : 0 ;
    //   2 : prix de revient du devis de l'OF × coefficient de l'unité de l'article ÷ quantité du devis ;
    //   3 : prix de revient de l'article ;
    //   4 : prix de vente de la 1re ligne de la commande servie, ramené à l'unité de l'article ; sans commande : prix de vente
    //       de l'article ;
    //   5 : comme 4 avec le prix DNPXCE ; sans commande : prix de revient de l'article.
    // Au-delà de PrixMaximum : 0.
    public static decimal PrixEntree(ParametresSorties p, ValorisationLigne v)
    {
        var prix = PrixEntreeBrut(p, v);
        return prix > PrixMaximum ? 0m : prix;
    }

    // Prix calculé avant le plafond : au-delà de PrixMaximum, l'écran le signale avant l'enregistrement (A10)
    public static decimal PrixEntreeBrut(ParametresSorties p, ValorisationLigne v)
    {
        if (!p.Valoriser) return 0m;
        return p.ModeValorisation.Trim() switch
        {
            "2" => Arrondi(v.PrixRevientDevis * v.CoefficientArticle / (v.QuantiteDevis != 0 ? v.QuantiteDevis : 1)),
            "3" => v.PrixRevientArticle,
            "4" => v.Commande != 0 ? PrixCommande(v.PrixVenteCommande, v) : Arrondi(v.PrixVenteArticle),
            "5" => v.Commande != 0 ? PrixCommande(v.PrixCommande, v) : v.PrixRevientArticle,
            _ => 0m,
        };
    }

    // Prix de la commande ramené à l'unité de l'article : coefficient de l'unité de la commande, sinon (unité 999999999) la
    // quantité commandée ; sans unité : 0
    private static decimal PrixCommande(decimal prix, ValorisationLigne v)
    {
        if (v.CoefficientCommande == 0) return 0m;
        if (v.CoefficientCommande != CoefficientSansUnite) return Arrondi(prix * v.CoefficientArticle / v.CoefficientCommande);
        return Arrondi(prix * v.CoefficientArticle / (v.QuantiteCommande != 0 ? v.QuantiteCommande : 1));
    }

    public static decimal CoefficientArticle(decimal tnum) => tnum == CoefficientSansUnite ? 1m : tnum;

    private static decimal Arrondi(decimal d) => Math.Round(d, 2, MidpointRounding.AwayFromZero);

    public static int Aaaammjj(DateOnly d) => d.Year * 10000 + d.Month * 100 + d.Day;

    public static bool DateValide(int aaaammjj) =>
        aaaammjj > 0 && DateOnly.TryParseExact(aaaammjj.ToString("00000000"), "yyyyMMdd", out _);
}

// Paramètres société des sorties de fabrication (AA0007, STO005, DOS005, AH00F, EVE005)
internal sealed record ParametresSorties(
    string ModeValorisation,        // AA0007.SOP20
    bool Valoriser,                 // DOS005.POPT04 = O
    string StockNegoce, string StockP1, string StockP2, string StockP3, string StockSemiFini,   // STO005
    int DepotPrincipal,             // STO005.PSDEPP
    bool SolderParDefaut,           // DOS005.PDDEVT, 7e car. « D »
    bool RecopierEmballage,         // DOS005.PDDEVT, 4e car. « O » : emballage par saisi recopié dans l'article s'il est vide
    string EmplacementDefaut,       // AH00F.CEMPD du code mouvement MS
    bool EvenementSoldeInsuffisant, // EVE005.EVAOP1 = O : événement 9011
    bool ControleProductionDeclaree = false,    // DOS005.POPT01 = O : total saisi comparé au pointage (PAT105F)
    decimal ToleranceProduction = 0,            // DOS005.PTOLCQ : tolérance en % sous la production déclarée
    bool VentilerSurplus = false,               // DOS005.POPT07 = O : ventilation du surplus (FEN_SaisieSurplus)
    ParametresCaisses? Caisses = null);         // DOS008 : sortie automatique des caisses (null : PSAUTO <> O ou sans type de stock)

// Sortie automatique des caisses d'emballage sur la réservation de l'OF (DOS008.PSAUTO = O)
internal sealed record ParametresCaisses(
    string TypeStock,           // PSTYPS
    string CodeMouvement,       // PSCMVT
    decimal Coefficient,        // PSCOEF : caisses par emballage
    bool Pra,                   // PSPRA = O : ligne de PRA A20002
    int Annee, int Mois)        // AG00F.TSAA / TSMM de PSTYPS : période de stock ouverte
{
    public DateOnly? Debut => Annee > 0 && Mois is >= 1 and <= 12 ? new DateOnly(Annee, Mois, 1) : null;
    public DateOnly? Fin => Debut?.AddMonths(1).AddDays(-1);
}

// Données de valorisation d'un article à fabriquer
internal sealed record ValorisationLigne(
    decimal CoefficientArticle,     // AA00083.TNUM de l'unité de l'article (999999999 → 1)
    int Commande,                   // AB0020.LADOSC
    decimal CoefficientCommande,    // AA00083.TNUM de l'unité de la 1re ligne de commande (NEG100.DNUV)
    decimal PrixVenteCommande,      // NEG100.DNPUS
    decimal PrixCommande,           // NEG100.DNPXCE
    decimal QuantiteCommande,       // NEG100.DNQTEC
    decimal PrixRevientArticle,     // SPF010.APRVT
    decimal PrixVenteArticle,       // SPF010.APVENT
    decimal PrixRevientDevis,       // D5000F.DEPR
    decimal QuantiteDevis);         // D5000F.DEQTED
