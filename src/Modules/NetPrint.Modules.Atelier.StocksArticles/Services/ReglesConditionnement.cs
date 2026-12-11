using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Conditionnement de StocksArticles (lot SA5) : contrôle COL de controleSSCC (messages du PHP) et état des cartons.
// Règles sans base, testées par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesConditionnement
{
    // Poids maximal d'un carton (kg) : garde de saisie
    public const decimal PoidsMaximum = 9999;

    // Refus d'une unité à mettre dans un carton de l'OPR ; null si elle passe (préparée, statut 3, sur cet OPR)
    public static string? Refus(string sscc, string statut, int numeroOpr, int opr) => statut.Trim() switch
    {
        "4" => $"L'unité {sscc} est déjà conditionnée.",
        "5" => $"L'unité {sscc} est expédiée.",
        "6" => $"L'unité {sscc} est détruite.",
        "7" => $"Unité {sscc} inutilisable.",
        not "3" => $"L'unité {sscc} n'est pas préparée.",
        _ when numeroOpr != opr => $"L'unité {sscc} est préparée sur un autre OPR ({numeroOpr}).",
        _ => null,
    };

    // Refus d'une opération sur un carton : inexistant ; sur un BL (le PHP l'acceptait : fiche WebServicesPHP) ; contenu modifié
    // ou clôture d'un carton clôturé ; null si elle est permise
    public static string? RefusCarton(CartonStocks? carton, bool ouvertExige)
    {
        if (carton is null) return "Le carton n'existe pas.";
        if (carton.SurBl) return $"Le carton {carton.Numero} est sur le BL {carton.NumeroBl} : il ne peut plus être modifié.";
        if (ouvertExige && carton.Cloture) return $"Le carton {carton.Numero} est clôturé : ouvrez-le d'abord.";
        return null;
    }

    public static string? RefusPoids(decimal poids) =>
        poids <= 0 ? "Le poids doit être renseigné."
        : poids > PoidsMaximum ? $"Le poids fait au plus {PoidsMaximum:0} kg."
        : null;

    // ---------- Cartons typés de StocksArticles PETREL (lot PET2) ----------

    // Hauteur maximale d'une palette : garde de saisie
    public const decimal HauteurMaximum = 9999;

    // Type « aucun » de PETgetMatieresCarton (code 000000), proposé en dernier
    public static readonly TypeCarton Aucun = new(0, "AUCUN", false);

    // Désignation du type d'un carton (PETgetOpr : « AUCUN » sans matière)
    public static string DesignationType(int matiere, string? nom) =>
        matiere == 0 || string.IsNullOrWhiteSpace(nom) ? Aucun.Designation : nom.Trim();

    // Palette : type d'emballage de la matière C000F.GTYPEMB = 2
    public static bool EstPalette(string? typeEmballage) => (typeEmballage ?? "").Trim() == "2";

    // Hauteur de la palette à la clôture (FEN_ConditionnementUnites5 de PETREL) : exigée pour une palette ; null si elle passe
    public static string? RefusHauteur(bool palette, decimal hauteur) =>
        !palette ? null
        : hauteur <= 0 ? "La hauteur de palette doit être renseignée."
        : hauteur > HauteurMaximum ? $"La hauteur de palette fait au plus {HauteurMaximum:0}."
        : null;

    // Poids proposé à la clôture (calculePoidsCarton) : pour chaque unité, quantité × poids unitaire / conditionnement de
    // l'article (0 sans conditionnement), plus le poids à vide du type de carton ; au gramme près
    public static decimal PoidsPropose(IEnumerable<(decimal Quantite, decimal PoidsUnitaire, decimal Conditionnement)> unites,
        decimal poidsVide) =>
        Math.Round(unites.Sum(u => u.Conditionnement > 0 ? u.Quantite * u.PoidsUnitaire / u.Conditionnement : 0m) + poidsVide, 3);
}
