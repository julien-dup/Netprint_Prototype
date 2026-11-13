using System.Globalization;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Recette du 13/11 : saisie d'un code dans une liste filtrée « code · nom » (sorte et sous-sorte du papier, réponse
// « (F4) » d'une rubrique = code matière). La saisie se lit en code : libellé de la liste, code exact, sinon mots du
// nom ou du code s'ils ne désignent qu'une seule valeur. Inconnue ou ambiguë : refusée avec un message (la valeur
// précédente est gardée par l'écran).
// =====================================================================
internal static class ResolutionSaisie
{
    public static string Libelle(string code, string? nom) =>
        string.IsNullOrWhiteSpace(nom) ? code.Trim() : $"{code.Trim()} · {nom.Trim()}";

    // Code résolu ("" pour une saisie vide), ou le message de refus
    // avecCode : les mots cherchent aussi dans le code (sorte, sous-sorte) ; sinon dans le nom seulement (matières)
    public static (string? Code, string? Erreur) Resoudre(string? saisie, IEnumerable<(string Code, string Nom)> valeurs, string quoi,
        bool avecCode = true)
    {
        var texte = (saisie ?? "").Trim();
        if (texte == "") return ("", null);
        var liste = valeurs.Select(x => (Code: x.Code.Trim(), Nom: (x.Nom ?? "").Trim())).ToList();
        var code = texte.Split(" · ")[0].Trim();
        if (liste.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)) is { Code.Length: > 0 } exact)
            return (exact.Code, null);
        var mots = texte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var trouves = liste.Where(x => mots.All(m => (avecCode ? $"{x.Code} {x.Nom}" : x.Nom).Contains(m, StringComparison.OrdinalIgnoreCase))).Take(50).ToList();
        if (trouves.Count == 1) return (trouves[0].Code, null);
        return (null, trouves.Count == 0
            ? $"{quoi} « {texte} » inconnue."
            : $"{quoi} « {texte} » : {(trouves.Count >= 50 ? "50 réponses ou plus" : $"{trouves.Count} réponses")}, précisez ou choisissez dans la liste.");
    }
}

// Réponse « (F4) » d'une rubrique : code matière d'un code de recherche
internal static class ReponseMatiere
{
    public static string Libelle(int code, string nom) => ResolutionSaisie.Libelle(code.ToString(CultureInfo.InvariantCulture), nom);

    public static string Afficher(decimal reponse, IReadOnlyList<(int Code, string Nom)> matieres)
    {
        if (reponse == 0) return "";
        if (reponse == decimal.Truncate(reponse) && matieres.FirstOrDefault(m => m.Code == reponse) is { Code: > 0 } m) return Libelle(m.Code, m.Nom);
        return reponse.ToString("0.##", CultureInfo.InvariantCulture);
    }

    // Valeur de la réponse, ou le message de refus. Un nombre hors liste est gardé : le contrôle de la réponse le refuse
    // (code de matière inexistant ou du mauvais type, comme DEV100).
    public static (decimal? Valeur, string? Erreur) Lire(object? saisie, IReadOnlyList<(int Code, string Nom)> matieres)
    {
        var texte = (Convert.ToString(saisie, CultureInfo.InvariantCulture) ?? "").Trim();
        if (texte == "") return (0, null);
        var code = texte.Split(" · ")[0].Trim();
        if (decimal.TryParse(code, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return (n, null);
        var (trouve, erreur) = ResolutionSaisie.Resoudre(texte,
            matieres.Select(m => (m.Code.ToString(CultureInfo.InvariantCulture), m.Nom)), "Matière", avecCode: false);
        return trouve is null ? (null, erreur) : (decimal.Parse(trouve, CultureInfo.InvariantCulture), null);
    }
}
