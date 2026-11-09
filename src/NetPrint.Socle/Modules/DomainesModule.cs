namespace NetPrint.Socle.Modules;

// Domaines de l'accueil et du menu (portail, décision du 06/11/2026) dans l'ordre du flux, puis « Autres » pour un
// module sans domaine. Lot Portail-c (09/11/2026) : neuf domaines connus, affichés sur l'accueil même sans module.
public static class DomainesModule
{
    public const string Ventes = "Ventes";
    public const string Logistique = "Logistique";
    public const string Facturation = "Facturation";
    public const string Fabrication = "Fabrication";
    public const string Stocks = "Stocks";
    public const string Qualite = "Qualité";
    public const string Outils = "Outils";
    public const string Donnees = "Données";
    public const string Formules = "Formules";
    public const string Autres = "Autres";

    private static readonly string[] OrdreFlux = [Ventes, Logistique, Facturation, Fabrication, Stocks, Qualite, Outils, Donnees, Formules];

    // Domaines connus, dans l'ordre de l'accueil (deux lignes : cinq puis quatre)
    public static IReadOnlyList<string> Connus => OrdreFlux;

    // Modules regroupés par domaine : domaines connus dans l'ordre du flux, puis les autres domaines (par leur premier module),
    // « Autres » en dernier ; dans un domaine, modules par Ordre puis par nom.
    public static IReadOnlyList<GroupeModules> Regrouper(IEnumerable<DescriptionModule> modules) =>
        modules
            .GroupBy(De)
            .Select(g => new GroupeModules(g.Key,
                g.OrderBy(m => m.Ordre).ThenBy(m => m.Nom, StringComparer.CurrentCulture).ToList()))
            .OrderBy(g => Rang(g.Domaine))
            .ThenBy(g => g.Modules[0].Ordre)
            .ToList();

    // Domaine d'un module (« Autres » s'il n'en déclare pas)
    public static string De(DescriptionModule module) =>
        string.IsNullOrWhiteSpace(module.Domaine) ? Autres : module.Domaine.Trim();

    // Icône de la tuile du domaine sur l'accueil (lot Portail-c)
    public static string Icone(string domaine) => domaine switch
    {
        Ventes => "🛒",
        Logistique => "🚚",
        Facturation => "🧾",
        Fabrication => "🏭",
        Stocks => "📦",
        Qualite => "✅",
        Outils => "🛠️",
        Donnees => "🗄️",
        Formules => "🧪",
        Autres => "🧩",
        _ => "📁",
    };

    // Classe CSS des couleurs du domaine (variables --c1, --c2, --cc de app.css) : accueil et bandeau des modules ouverts
    public static string Classe(string domaine) => domaine switch
    {
        Ventes => "dom-ventes",
        Logistique => "dom-logistique",
        Facturation => "dom-facturation",
        Fabrication => "dom-fabrication",
        Stocks => "dom-stocks",
        Qualite => "dom-qualite",
        Outils => "dom-outils",
        Donnees => "dom-donnees",
        Formules => "dom-formules",
        _ => "dom-autres",
    };

    public static int Rang(string domaine)
    {
        if (domaine == Autres) return int.MaxValue;
        var i = Array.IndexOf(OrdreFlux, domaine);
        return i >= 0 ? i : OrdreFlux.Length;
    }
}

public sealed record GroupeModules(string Domaine, IReadOnlyList<DescriptionModule> Modules);
