namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// =====================================================================
// Déclaration de fabrication de StocksArticles (lot SA2) : contrôle MES des unités scannées (controleSSCC du PHP), complété
// du contrôle de l'article et de l'OF de chaque unité (fait par la tablette sur l'étiquette dans le terminal, refait ici :
// une saisie sans étiquette n'a pas d'article ni d'OF). Règles sans base, testées par
// NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesDeclarationStocks
{
    public const string AucuneUnite = "Au moins une unité doit être saisie.";

    // Premier SSCC saisi deux fois ; null s'il n'y en a pas
    public static string? Doublon(IReadOnlyList<string> sscc) =>
        sscc.GroupBy(s => s, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)?.Key;

    // Refus au premier SSCC en défaut, dans l'ordre du scan : inexistant, déjà fabriqué, autre article ou indice que la ligne,
    // autre OF ; null si toutes les unités conviennent
    public static (string Message, string Sscc)? Refus(IReadOnlyList<string> sscc, IReadOnlyList<UniteAtelier> unites,
        ArticleOf ligne, int numeroOf, string cleOf)
    {
        var parSscc = unites.ToDictionary(u => u.Sscc.Trim(), StringComparer.Ordinal);
        foreach (var s in sscc)
        {
            if (!parSscc.TryGetValue(s, out var u)) return ("Unité inexistante.", s);
            if (u.Statut.Trim() != "0") return ($"L'unité {s} a déjà été fabriquée.", s);
            if (u.Article.Trim() != ligne.Article.Trim() || u.Indice.Trim() != ligne.Indice.Trim())
                return ($"L'unité {s} n'est pas de l'article {Article(ligne.Article, ligne.Indice)} ({Article(u.Article, u.Indice)}).", s);
            if (u.NumeroOf != numeroOf || !string.Equals(u.CleOf.Trim(), cleOf.Trim(), StringComparison.OrdinalIgnoreCase))
                return ($"L'unité {s} n'est pas de l'OF {numeroOf:00000}/{cleOf.Trim()} (OF {u.NumeroOf:00000}/{u.CleOf.Trim()}).", s);
        }
        return null;
    }

    private static string Article(string article, string indice) =>
        indice.Trim() == "" ? article.Trim() : $"{article.Trim()} / {indice.Trim()}";
}
