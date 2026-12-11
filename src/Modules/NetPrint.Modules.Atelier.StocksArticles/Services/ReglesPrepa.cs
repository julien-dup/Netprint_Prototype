namespace NetPrint.Modules.Atelier.StocksArticles.Services;

// Adresse de livraison d'un OPR (getOpr ; étiquette carton : nom, rues, code postal, ville)
internal sealed record AdresseLivraison(string Nom, string Rue1, string Rue2, string CodePostal, string Ville);

// Lecture de l'OPR selon la version (IParticularitesStocks) : lignes par commande puis article, commentaires sur leurs lignes
internal sealed record PresentationOpr(bool ParCommande, bool CommentairesSurLignes);

// =====================================================================
// Sortie de stock - Prépa de StocksArticles (lot SA4) : règles sans base de getOpr et de controleSSCC PREP.
// Testées par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
internal static class ReglesPrepa
{
    // Libellé de la ligne du stock des dépôts surplus (getQuantitesStockArticle)
    public const string Surplus = "SURPLUS";

    // Adresse de livraison d'une ligne d'OPR (getOpr) : adresse de livraison de la ligne de commande (NEG100.DNLIGA > 0 : A500F),
    // sinon adresse saisie sur la ligne (NEG100.DNRS non vide), sinon le client (AA0003)
    public static AdresseLivraison Livraison(int numeroAdresse, AdresseLivraison adresse, AdresseLivraison ligne,
        AdresseLivraison client) =>
        numeroAdresse > 0 ? adresse : ligne.Nom.Trim() != "" ? ligne : client;

    public const string Incoherence = "Incohérence entre Commande OF et Article.";

    // Refus d'une unité pour une ligne d'OPR (controleSSCC PREP), hors cohérence commande / OF (lue en base) ; null si elle
    // passe. DLU : AL00F.PLDLU du lot (AAAAMMJJ, 0 = sans) ; aujourd'hui : AAAAMMJJ.
    public static string? Refus(string sscc, string statut, string article, string indice, int dlu, string articleLigne,
        string indiceLigne, int aujourdhui)
    {
        if (statut.Trim() is not ("0" or "1" or "2")) return $"L'unité {sscc} est déjà en préparation ou conditionnée ou expédiée.";
        if (dlu > 0 && dlu < aujourdhui) return $"L'unité {sscc} a une DLU dépassée ({dlu % 100:00}/{dlu / 100 % 100:00}/{dlu / 10000}).";
        if (article.Trim() != articleLigne.Trim() || indice.Trim() != indiceLigne.Trim())
            return $"L'unité {sscc} n'est pas de l'article de la ligne ({articleLigne.Trim()}).";
        return null;
    }

    // Textes d'une zone découpée en colonnes (OPR016.OTTXT1 à 10, OPR010.OETXT1 à 4) : non vides, séparés par une espace
    public static string Texte(IEnumerable<string> morceaux) =>
        string.Join(" ", morceaux.Select(m => (m ?? "").Trim()).Where(m => m != ""));

    // Mêmes textes gardés sur leurs lignes (commentaires de l'OPR de PETgetOpr) : lignes vides retirées
    public static string Lignes(IEnumerable<string> morceaux) =>
        string.Join("\n", morceaux.Select(m => (m ?? "").Trim()).Where(m => m != ""));
}
