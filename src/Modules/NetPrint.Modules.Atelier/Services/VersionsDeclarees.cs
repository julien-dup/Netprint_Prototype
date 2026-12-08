using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Services;

// Une version de tablette déclarée par sa famille (AddVersionAtelier) : la version et ses colonnes AUTO_* de USERS_TAB
// (nom du droit → colonne)
public sealed record VersionDeclaree(VersionAtelier Version, IReadOnlyDictionary<string, string> ColonnesDroits);

// Toutes les versions déclarées par les familles branchées dans l'application, et les colonnes de droits à lire à la
// connexion (une colonne partagée par deux versions n'est lue qu'une fois)
public sealed class VersionsDeclarees
{
    public VersionsDeclarees(IEnumerable<VersionDeclaree> declarees)
    {
        var liste = declarees.ToList();
        var doublon = liste.GroupBy(d => d.Version.Code, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (doublon is not null)
            throw new InvalidOperationException($"Version de tablette déclarée deux fois : {doublon.Key}.");
        Toutes = [.. liste.Select(d => d.Version)];
        var colonnes = new Dictionary<string, string>();
        foreach (var (droit, colonne) in liste.SelectMany(d => d.ColonnesDroits))
        {
            if (colonnes.TryGetValue(droit, out var deja) && deja != colonne)
                throw new InvalidOperationException($"Droit de tablette {droit} lié à deux colonnes : {deja} et {colonne}.");
            colonnes[droit] = colonne;
        }
        ColonnesDroits = colonnes;
    }

    public IReadOnlyList<VersionAtelier> Toutes { get; }

    public IReadOnlyDictionary<string, string> ColonnesDroits { get; }
}
