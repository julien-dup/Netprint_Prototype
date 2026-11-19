namespace NetPrint.Noyau.Unites;

// =====================================================================
// Unités de vente (AA00083, RTABLE = 'UV') proposées dans les listes déroulantes de tous les modules (revue du 17/11) :
//   - seuls les arguments de 2 caractères : les autres (« LM1 », « UN1 », « LC1 »…) sont les libellés dans une autre langue
//     (ARC, proforma), jamais des unités saisissables ; « . » et « .. » sont exclus ;
//   - chaque unité affichée « code · libellé » (TLIB1), la valeur enregistrée reste le code ;
//   - une valeur déjà enregistrée absente de la liste reste proposée (« code ? ») pour ne pas la perdre.
// La lecture (UnitesVenteDb2) et ces règles servent à tous les modules ; les lectures d'un code précis (diviseur TNUM,
// libellé d'ARC « LM1 »…) ne passent pas par ici.
// =====================================================================

// Diviseur : TNUM (1 000 pour un prix au mille, 999 999 999 pour « Le tout »)
public sealed record UniteDeVente(string Code, string Libelle, long Diviseur);

// Option d'une liste déroulante : Code = valeur enregistrée, Texte = ce qui est affiché
public sealed record OptionUniteVente(string Code, string Texte);

public static class ListeUnitesVente
{
    // « Le tout » : prix forfaitaire
    public const long LeTout = 999_999_999;

    // Argument proposé dans une liste : 2 caractères, ni « . » ni « .. »
    public static bool EstProposee(string? code) => (code ?? "").Trim() is { Length: 2 } c && c != "..";

    // Libellé d'une unité absente de la table qu'un service garde dans sa liste (diviseur du devis) : affichée « code ? »
    public const string Inconnue = "?";

    public static string Texte(string code, string libelle) => libelle.Trim() switch
    {
        "" => code.Trim(),
        Inconnue => $"{code.Trim()} ?",
        var l => $"{code.Trim()} · {l}",
    };

    // Unités lues ou fournies par un module → unités proposées, une par code (la première), triées par code en C# (ordre
    // ordinal, le même sur tous les écrans ; DB2 trierait en EBCDIC, lettres avant chiffres)
    public static IReadOnlyList<UniteDeVente> Filtrer(IEnumerable<UniteDeVente> unites) =>
        [.. unites.Select(u => u with { Code = u.Code.Trim(), Libelle = u.Libelle.Trim() })
            .Where(u => EstProposee(u.Code))
            .GroupBy(u => u.Code, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(u => u.Code, StringComparer.Ordinal)];

    // Options de la liste déroulante : vide en tête si demandé, puis la valeur enregistrée inconnue (« code ? »), puis les unités
    public static IReadOnlyList<OptionUniteVente> Options(IEnumerable<(string Code, string Libelle)> unites, string? valeur,
        bool avecVide = true)
    {
        var liste = unites.Select(u => (Code: u.Code.Trim(), u.Libelle)).ToList();
        var v = (valeur ?? "").Trim();
        var options = new List<OptionUniteVente>();
        if (avecVide) options.Add(new("", ""));
        if (v != "" && liste.All(u => u.Code != v)) options.Add(new(v, $"{v} ?"));
        else if (v == "" && !avecVide) options.Add(new("", ""));
        options.AddRange(liste.Select(u => new OptionUniteVente(u.Code, Texte(u.Code, u.Libelle))));
        return options;
    }

    public static IReadOnlyList<OptionUniteVente> Options(IEnumerable<UniteDeVente> unites, string? valeur, bool avecVide = true) =>
        Options(unites.Select(u => (u.Code, u.Libelle)), valeur, avecVide);
}
