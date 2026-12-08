using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Services;

// Versions de tablette ouvertes à un opérateur (docs/atelier/conception-tablettes-sscc.md § 6.4) : celles du paramètre
// ATELIER / VERSIONS de la société (codes séparés par des virgules, casse et blancs indifférents, doublons comptés une fois,
// dans l'ordre du paramètre) dont au moins une fonction visible est ouverte par ses droits AUTO_*. Un code inconnu est
// ignoré et signalé (journal) : une faute de saisie ne doit ni bloquer la société ni ouvrir autre chose.
public static class VersionsAtelier
{
    public static IReadOnlyList<VersionAtelier> Autorisees(
        string? parametre,
        IReadOnlyList<VersionAtelier> connues,
        IReadOnlyCollection<string> droits,
        Action<string>? inconnu = null)
    {
        var resultat = new List<VersionAtelier>();
        foreach (var code in (parametre ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var version = connues.FirstOrDefault(v => v.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (version is null)
            {
                inconnu?.Invoke(code);
                continue;
            }
            if (!resultat.Contains(version) && version.Visibles(droits).Any())
                resultat.Add(version);
        }
        return resultat;
    }
}
