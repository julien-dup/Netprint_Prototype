using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Déclaration de fabrication (fonction 1 de la tablette, lot T1) : règles sans base reprises de GRAGenereSortieFab
// (ArticlesControllerGRAPPG du PHP rest_netprint). Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesDeclaration
{
    // Prix plafond de A700F.MVPUUS : au-delà, 0 (PHP)
    public const decimal PrixMaximum = 99_999m;

    // Unité de comptage « 999999999 » (AA00083.TNUM) : sans coefficient
    public const decimal CoefficientSansUnite = 999_999_999m;

    // Lot du mouvement de stock et de l'OF : n° sur 5 chiffres + clé (dossier du PHP, complété à 6 caractères)
    public static string Lot(int numero, string cle) => $"{numero:00000}{cle}";

    // Clé du verrou PRTLCK « DOSSIER » de l'OF, comme les sorties de fabrication et DOS600
    public static string CleVerrou(int societe, int numero, string cle) => $"{societe:0000}{Lot(numero, cle)}";

    public static int Aaaammjj(DateOnly d) => d.Year * 10000 + d.Month * 100 + d.Day;

    // DOS010.SFTYPD : « D » (définitive) si l'opérateur solde, « P » (partielle) sinon
    public static string TypeSortie(bool aSolder) => aSolder ? "D" : "P";

    // AB0020.LASOLD passe à « O » si l'opérateur solde, ou si la quantité lancée est atteinte avec cette déclaration
    public static bool Soldee(bool aSolder, decimal lance, decimal dejaFabrique, decimal quantite) =>
        aSolder || lance <= dejaFabrique + quantite;

    // Une déclaration porte sur un seul article d'un seul OF (le terminal envoie l'OF et l'article de l'unité scannée) :
    // refus de la première unité qui diffère de la première, ou d'une unité sans OF ; null si tout va bien
    public static (string Message, string Sscc)? Refus(IReadOnlyList<UniteControlee> unites)
    {
        if (unites.Count == 0) return ("Au moins une unité doit être saisie.", "");
        var p = unites[0];
        foreach (var u in unites)
        {
            if (u.NumeroOf == 0) return ($"L'unité {u.Sscc} n'est rattachée à aucun OF.", u.Sscc);
            if (u.NumeroOf != p.NumeroOf || u.CleOf != p.CleOf || u.Article != p.Article || u.Indice != p.Indice)
                return ($"L'unité {u.Sscc} n'est pas du même OF ou du même article que l'unité {p.Sscc}.", u.Sscc);
        }
        return null;
    }

    // Prix unitaire de l'entrée en stock MS (A700F.MVPUUS), selon AA0007.SOP20 (PHP) :
    //   3 : prix de revient de l'article ;
    //   4 : prix de vente de la 1re ligne de la commande servie (NEG100.DNPUS), ramené à l'unité de l'article ;
    //   5 : comme 4 avec le prix DNPXCE ;
    //   autre, ou 4 / 5 sans commande ou sans unité de commande : 0.
    // Ramené à l'unité de l'article : prix × coefficient de l'article / coefficient de la commande, ou / quantité commandée
    // si l'unité de la commande est « 999999999 » ; tronqué à 4 décimales (bcdiv). Au-delà de PrixMaximum : 0.
    // Écarts au PHP : coefficient « 999999999 » de l'article compté 1 (comme les sorties de fabrication), quantité commandée
    // nulle : 0 au lieu d'une division par zéro.
    public static decimal PrixEntree(ValorisationDeclaration v)
    {
        var prix = v.ModeValorisation.Trim() switch
        {
            "3" => v.PrixRevientArticle,
            "4" => PrixCommande(v.PrixVenteCommande, v),
            "5" => PrixCommande(v.PrixCommande, v),
            _ => 0m,
        };
        return prix > PrixMaximum ? 0m : prix;
    }

    private static decimal PrixCommande(decimal prix, ValorisationDeclaration v)
    {
        if (v.Commande <= 0 || v.CoefficientCommande <= 0) return 0m;
        var diviseur = v.CoefficientCommande != CoefficientSansUnite ? v.CoefficientCommande : v.QuantiteCommande;
        if (diviseur == 0) return 0m;
        return Math.Round(prix * CoefficientArticle(v.CoefficientArticle) / diviseur, 4, MidpointRounding.ToZero);
    }

    public static decimal CoefficientArticle(decimal tnum) => tnum == CoefficientSansUnite ? 1m : tnum;
}

// Données de valorisation d'une déclaration (AA0007, SPF010, AA00083, NEG100)
internal sealed record ValorisationDeclaration(
    string ModeValorisation,        // AA0007.SOP20
    decimal PrixRevientArticle,     // SPF010.APRVT
    int Commande,                   // AB0020.LADOSC
    decimal CoefficientArticle,     // AA00083.TNUM de l'unité de l'article (SPF010.AUNITE)
    decimal CoefficientCommande,    // AA00083.TNUM de l'unité de la 1re ligne de la commande (NEG100.DNUV)
    decimal PrixVenteCommande,      // NEG100.DNPUS
    decimal PrixCommande,           // NEG100.DNPXCE
    decimal QuantiteCommande);      // NEG100.DNQTEC
