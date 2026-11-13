using System.Globalization;

namespace NetPrint.Modules.Ventes.Ecrans.Devis;

// Recette du 13/11 : réponse « (F4) » d'une rubrique = code matière d'un code de recherche, saisi dans une liste
// « code · nom ». La saisie se lit en code : libellé de la liste, code tapé, ou mots du nom s'ils ne désignent qu'une
// matière ; sinon 0 (le contrôle de la réponse signale alors la réponse obligatoire ou le code inexistant).
internal static class ReponseMatiere
{
    public static string Libelle(int code, string nom) => nom == "" ? code.ToString(CultureInfo.InvariantCulture) : $"{code} · {nom}";

    public static string Afficher(decimal reponse, IReadOnlyList<(int Code, string Nom)> matieres)
    {
        if (reponse == 0) return "";
        if (reponse == decimal.Truncate(reponse) && matieres.FirstOrDefault(m => m.Code == reponse) is { Code: > 0 } m) return Libelle(m.Code, m.Nom);
        return reponse.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static decimal Lire(object? saisie, IReadOnlyList<(int Code, string Nom)> matieres)
    {
        var texte = (Convert.ToString(saisie, CultureInfo.InvariantCulture) ?? "").Trim();
        if (texte == "") return 0;
        var code = texte.Split(" · ")[0].Trim();
        if (decimal.TryParse(code, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return n;
        var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var trouvees = matieres.Where(m => mots.All(x => m.Nom.Contains(x, StringComparison.OrdinalIgnoreCase))).Take(2).ToList();
        return trouvees.Count == 1 ? trouvees[0].Code : 0;
    }
}
