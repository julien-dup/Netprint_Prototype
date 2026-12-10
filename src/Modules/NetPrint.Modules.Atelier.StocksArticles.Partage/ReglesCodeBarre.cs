namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// =====================================================================
// Étiquette GS1 d'une palette (ControleCodeBarre de FEN_DeclarationFab3, lot SA2) : lue par la tablette avant tout appel au
// serveur (refus immédiat d'une étiquette d'un autre article ou d'un autre OF), puis contrôlée à nouveau par le serveur.
// Identifiants : 241 (article, en tête), 10 (OF : n° et clé), 37 (quantité), 00 (SSCC, 18 caractères), séparés par « | »
// (ou le caractère GS, code 29). Une saisie sans séparateur est un SSCC (saisie à la main ou étiquette réduite au SSCC) :
// écart documenté avec le terminal, qui ne lisait que des étiquettes ; le serveur contrôle alors l'article et l'OF de l'unité.
// Seule règle de la famille exécutée par la tablette ; testée par NetPrint.Modules.Atelier.StocksArticles.Tests.
// =====================================================================
public sealed record LectureCodeBarre(string Article, string Of, string Quantite, string Sscc, bool Etiquette);

public static class ReglesCodeBarre
{
    public const char Separateur = '|';
    public const char SeparateurGs = (char)29;
    public const int LongueurSscc = 18;

    public const string ArticleEtOfDifferents = "Code barre incorrect : l'article et le dossier ne correspondent pas.";
    public const string ArticleDifferent = "Code barre incorrect : l'article ne correspond pas.";
    public const string OfDifferent = "Code barre incorrect : le dossier ne correspond pas.";
    public const string SsccIncorrect = "Le code SSCC est incorrect.";
    public const string UniteEnDouble = "L'unité doit être unique.";

    public static LectureCodeBarre Lire(string? scan)
    {
        var s = (scan ?? "").Trim().Replace(SeparateurGs, Separateur);
        if (!s.Contains(Separateur)) return new LectureCodeBarre("", "", "", s, false);

        string article = "", of = "", quantite = "", sscc = "";
        var parties = s.Split(Separateur);
        for (var i = 0; i < parties.Length; i++)
        {
            var p = parties[i];
            if (i == 0 && p.StartsWith("241", StringComparison.Ordinal))
            {
                article = p[3..].Trim();
                continue;
            }
            if (p.Length < 2) continue;
            var valeur = p[2..].Trim();
            switch (p[..2])
            {
                case "10": of = valeur; break;
                case "37": quantite = valeur; break;
                case "00": sscc = valeur; break;
            }
        }
        return new LectureCodeBarre(article, of, quantite, sscc, true);
    }

    // Refus d'une étiquette pour l'article et l'OF choisis (messages du terminal, dans son ordre) ; null si elle convient ou si
    // la saisie n'est pas une étiquette
    public static string? Refus(LectureCodeBarre lecture, string article, int numeroOf, string cleOf)
    {
        if (!lecture.Etiquette) return null;
        var articleDifferent = !string.Equals(lecture.Article.Trim(), (article ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        var ofDifferent = NormaliserOf(lecture.Of) != NormaliserOf($"{numeroOf:00000}{cleOf}");
        if (articleDifferent && ofDifferent) return ArticleEtOfDifferents;
        if (articleDifferent) return ArticleDifferent;
        if (ofDifferent) return OfDifferent;
        return lecture.Sscc.Length != LongueurSscc ? SsccIncorrect : null;
    }

    // Refus d'une étiquette quand seul le SSCC compte (mises en stock et transferts, lot SA3 : le terminal ne contrôle ni
    // l'article ni l'OF) ; null si elle convient ou si la saisie n'est pas une étiquette
    public static string? RefusSscc(LectureCodeBarre lecture) =>
        lecture.Etiquette && lecture.Sscc.Length != LongueurSscc ? SsccIncorrect : null;

    // Refus d'une étiquette quand l'article compte mais pas l'OF (sortie de stock - prépa, lot SA4 : FEN_SortieStockPrepa3) ;
    // null si elle convient ou si la saisie n'est pas une étiquette
    public static string? RefusArticle(LectureCodeBarre lecture, string article)
    {
        if (!lecture.Etiquette) return null;
        if (!string.Equals(lecture.Article.Trim(), (article ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return ArticleDifferent;
        return lecture.Sscc.Length != LongueurSscc ? SsccIncorrect : null;
    }

    // OF d'une étiquette ou saisi (« 12345A », « 12345/A », « 1234A », « 012345A ») : sans « / » ni espace, en majuscules ; n°
    // (tout sauf le dernier caractère, la clé) sans zéros de tête, puis complété à 5 par des zéros à gauche
    public static string NormaliserOf(string? of)
    {
        var s = (of ?? "").Replace("/", "").Replace(" ", "").Trim().ToUpperInvariant();
        return s.Length < 2 ? s : s[..^1].TrimStart('0').PadLeft(5, '0') + s[^1..];
    }
}
