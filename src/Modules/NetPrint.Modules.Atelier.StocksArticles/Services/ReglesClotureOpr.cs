using System.Globalization;

namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// Ligne d'une commande de l'OPR clôturé, pour le courriel à l'assistante (PETclotureOPR) : commande, article, désignation,
// quantité préparée et unité de vente
internal sealed record LigneClotureOpr(int Commande, string CleCommande, string Article, string Indice, string Designation,
    decimal QuantitePreparee, string UniteVente);

// =====================================================================
// Clôture d'un OPR de StocksArticles PETREL (lot PET3, PETclotureOPR) : contrôles (messages du PHP) et courriel à l'assistante
// de chaque commande. Rien n'est écrit en base : la clôture est un contrôle suivi d'un courriel. Règles sans base, testées par
// NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesClotureOpr
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    // Refus de la clôture, dans l'ordre du PHP ; null si l'OPR peut être clôturé
    public static string? Refus(int cartonsOuverts, int unitesNonConditionnees, int lignesAPreparer) =>
        cartonsOuverts > 0 ? $"Clôture impossible : il reste {cartonsOuverts} carton(s) ouvert(s)."
        : unitesNonConditionnees > 0 ? $"Clôture impossible : il reste {unitesNonConditionnees} unité(s) non conditionnée(s)."
        : lignesAPreparer > 0 ? $"Clôture impossible : il reste {lignesAPreparer} ligne(s) à préparer."
        : null;

    public static string Objet(int opr) => $"Clôture OPR {opr}";

    // Texte du courriel : opérateur, client, une ligne par commande et article (le PHP l'envoyait en HTML)
    public static string Texte(int opr, string operateur, string client, IReadOnlyList<LigneClotureOpr> lignes)
    {
        var texte = $"L'OPR {opr} vient d'être clôturé par {operateur.Trim()}.";
        if (lignes.Count == 0) return texte;
        texte += $"\n\nCommandes concernées{(string.IsNullOrWhiteSpace(client) ? "" : $" pour le client {client.Trim()}")} :";
        foreach (var l in lignes)
            texte += $"\n- {l.Commande:00000}/{l.CleCommande.Trim()} Article : {l.Article.Trim()} {l.Indice.Trim()} {l.Designation.Trim()}"
                     + $" - Quantité préparée : {l.QuantitePreparee.ToString("#,##0.###", Fr)} {l.UniteVente.Trim()}".TrimEnd();
        return texte;
    }

    // Adresses des assistantes : non vides, une seule fois
    public static List<string> Adresses(IEnumerable<string> lues) =>
        [.. lues.Select(a => (a ?? "").Trim()).Where(a => a != "").Distinct(StringComparer.OrdinalIgnoreCase)];
}
