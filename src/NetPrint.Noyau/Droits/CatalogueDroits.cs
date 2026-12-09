using Microsoft.Extensions.Logging;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;

namespace NetPrint.Noyau.Droits;

// Droits de tous les modules et du Noyau (singleton). Un code déclaré deux fois, un droit d'accès de module non déclaré ou
// de forme Atelier est une erreur de programmation : exception à la construction, jamais un « permis » silencieux.
public sealed class CatalogueDroits
{
    private readonly Dictionary<string, Droit> _parCode = new(StringComparer.Ordinal);

    public CatalogueDroits(IEnumerable<DescriptionModule> modules, ILogger<CatalogueDroits>? journal = null)
    {
        var liste = modules.ToList();
        foreach (var droit in liste.SelectMany(m => m.DroitsDeclares).Concat(DroitsNoyau.Tous).Concat(DroitsMcp.Tous))
            if (!_parCode.TryAdd(droit.Code, droit))
                throw new InvalidOperationException($"Droit déclaré deux fois : « {droit.Code} ».");

        foreach (var m in liste.Where(m => m.DroitAcces != ""))
        {
            var acces = m.DroitsDeclares.FirstOrDefault(d => d.Code == m.DroitAcces)
                ?? throw new InvalidOperationException($"Le droit d'accès « {m.DroitAcces} » du module {m.Code} n'est pas déclaré dans ses droits.");
            // Forme Atelier pas encore lue (NotSupportedException) : ModulesAutorises montrerait le module à tous, en silence
            if (acces.Ancien is TraductionAncienne.Atelier)
                throw new InvalidOperationException($"Le droit d'accès « {m.DroitAcces} » du module {m.Code} se traduit par un droit AUTO_* "
                    + "des tablettes (forme Atelier), qui n'est pas encore lu : il ne peut pas servir de droit d'accès.");
        }

        Tous = [.. _parCode.Values];
        // Une seule fois par démarrage : le catalogue est un singleton, construit au premier usage
        journal?.LogInformation("Droits : catalogue de {Nombre} droits", Tous.Count);
    }

    public IReadOnlyList<Droit> Tous { get; }

    public Droit Lire(string code) =>
        _parCode.TryGetValue(code, out var droit) ? droit : throw new InvalidOperationException($"Droit inconnu : « {code} ».");
}
