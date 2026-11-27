using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace NetPrint.Web.Commun;

// =====================================================================
// Écrans dont l'adresse porte un identifiant (@page avec au moins un paramètre : devis, commande, BL, facture, dossier,
// client…) : ces adresses ne circulent qu'en jeton (JetonsAdresses, décision de Julien du 27/11). La table sert à
//   - savoir si une adresse claire doit être protégée (MainLayout, navigation interne ; NavigationLock des écrans) ;
//   - retrouver, pour « j/<jeton> », l'écran et ses paramètres (PageJeton), comme le ferait le routeur de Blazor.
// Gabarits pris en charge : segments fixes, {Nom}, {Nom:int}, {Nom:long}, {Nom?}, {Nom:int?} (ceux de NetPrint).
// =====================================================================
public sealed class TableRoutes
{
    private sealed record Segment(string? Fixe, string? Parametre, string? Contrainte, bool Facultatif);

    private sealed record Gabarit(Type Ecran, string Texte, IReadOnlyList<Segment> Segments)
    {
        public int Fixes => Segments.Count(s => s.Fixe is not null);
        public int Obligatoires => Segments.Count(s => !s.Facultatif);
    }

    public sealed record EcranTrouve(Type Ecran, IDictionary<string, object> Parametres);   // DynamicComponent

    private readonly List<Gabarit> gabarits = [];

    public TableRoutes(IEnumerable<Assembly> assemblages)
    {
        foreach (var type in assemblages.Distinct().SelectMany(a => a.GetExportedTypes())
                     .Where(t => typeof(IComponent).IsAssignableFrom(t)))
            foreach (var route in type.GetCustomAttributes<RouteAttribute>())
            {
                var segments = route.Template.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Lire).ToList();
                if (segments.Any(s => s.Parametre is not null) && !route.Template.TrimStart('/').StartsWith("j/", StringComparison.Ordinal))
                    gabarits.Add(new Gabarit(type, route.Template, segments));
            }
    }

    // Gabarits des écrans à identifiant (documentation, test d'architecture)
    public IReadOnlyList<string> Gabarits => gabarits.Select(g => g.Texte).Order(StringComparer.Ordinal).ToList();

    // Adresse relative claire (« ventes/devis/14119/0/1/C?x=1 ») d'un écran à identifiant ?
    public bool EstIdentifiee(string adresse) => Trouver(adresse) is not null;

    // Écran et paramètres d'une adresse relative claire ; null si aucun écran à identifiant ne lui correspond.
    // Plusieurs gabarits possibles : le plus de segments fixes l'emporte (« …/{Cle}/arc » avant « …/{Cle?} »).
    public EcranTrouve? Trouver(string adresse)
    {
        var chemin = adresse.TrimStart('/');
        var i = chemin.IndexOfAny(['?', '#']);
        if (i >= 0) chemin = chemin[..i];
        var parties = chemin.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return gabarits
            .Select(g => (g, p: Correspondre(g, parties)))
            .Where(x => x.p is not null)
            .OrderByDescending(x => x.g.Fixes).ThenByDescending(x => x.g.Segments.Count)
            .Select(x => new EcranTrouve(x.g.Ecran, x.p!))
            .FirstOrDefault();
    }

    private static Dictionary<string, object>? Correspondre(Gabarit g, string[] parties)
    {
        if (parties.Length < g.Obligatoires || parties.Length > g.Segments.Count) return null;
        var valeurs = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var k = 0; k < g.Segments.Count; k++)
        {
            var s = g.Segments[k];
            if (k >= parties.Length)
            {
                if (!s.Facultatif) return null;
                continue;
            }
            var brut = Uri.UnescapeDataString(parties[k]);
            if (s.Fixe is not null)
            {
                if (!string.Equals(s.Fixe, brut, StringComparison.OrdinalIgnoreCase)) return null;
                continue;
            }
            var propriete = g.Ecran.GetProperty(s.Parametre!, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (propriete is null) return null;
            var (ok, valeur) = Convertir(brut, s.Contrainte, propriete.PropertyType);
            if (!ok || valeur is null) return null;
            valeurs[propriete.Name] = valeur;
        }
        return valeurs;
    }

    private static (bool Ok, object? Valeur) Convertir(string brut, string? contrainte, Type cible)
    {
        var type = Nullable.GetUnderlyingType(cible) ?? cible;
        switch (contrainte)
        {
            case "int":
                if (!int.TryParse(brut, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return (false, null);
                return (true, type == typeof(long) ? (object)(long)n : n);   // (object) : sinon les deux branches deviennent long
            case "long":
                return long.TryParse(brut, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? (true, l) : (false, null);
        }
        if (type == typeof(string)) return (true, brut);
        if (type == typeof(int)) return int.TryParse(brut, NumberStyles.Integer, CultureInfo.InvariantCulture, out var e) ? (true, e) : (false, null);
        if (type == typeof(long)) return long.TryParse(brut, NumberStyles.Integer, CultureInfo.InvariantCulture, out var e2) ? (true, e2) : (false, null);
        return (false, null);
    }

    private static Segment Lire(string s)
    {
        if (!s.StartsWith('{')) return new Segment(s, null, null, false);
        var corps = s.Trim('{', '}');
        var facultatif = corps.EndsWith('?');
        corps = corps.TrimEnd('?');
        var deux = corps.Split(':', 2);
        return new Segment(null, deux[0], deux.Length > 1 ? deux[1] : null, facultatif);
    }
}
