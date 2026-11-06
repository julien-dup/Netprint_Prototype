namespace NetPrint.Socle.Modules;

// Domaines de l'accueil et du menu (portail, décision du 06/11/2026) : trois bandes dans l'ordre du flux,
// puis « Autres » pour un module sans domaine.
public static class DomainesModule
{
    public const string Ventes = "Ventes";
    public const string Logistique = "Logistique";
    public const string Facturation = "Facturation";
    public const string Autres = "Autres";

    private static readonly string[] OrdreFlux = [Ventes, Logistique, Facturation];

    // Modules regroupés par domaine : domaines connus dans l'ordre du flux, puis les autres domaines (par leur premier module),
    // « Autres » en dernier ; dans un domaine, modules par Ordre puis par nom.
    public static IReadOnlyList<GroupeModules> Regrouper(IEnumerable<DescriptionModule> modules) =>
        modules
            .GroupBy(m => string.IsNullOrWhiteSpace(m.Domaine) ? Autres : m.Domaine.Trim())
            .Select(g => new GroupeModules(g.Key,
                g.OrderBy(m => m.Ordre).ThenBy(m => m.Nom, StringComparer.CurrentCulture).ToList()))
            .OrderBy(g => Rang(g.Domaine))
            .ThenBy(g => g.Modules[0].Ordre)
            .ToList();

    private static int Rang(string domaine)
    {
        if (domaine == Autres) return int.MaxValue;
        var i = Array.IndexOf(OrdreFlux, domaine);
        return i >= 0 ? i : OrdreFlux.Length;
    }
}

public sealed record GroupeModules(string Domaine, IReadOnlyList<DescriptionModule> Modules);
