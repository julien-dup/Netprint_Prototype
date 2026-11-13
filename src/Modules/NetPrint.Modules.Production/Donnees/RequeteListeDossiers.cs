using System.Text;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Requête de la liste des dossiers de fabrication (types 1 et 2), construite à partir des critères.
// Reprise des blocs « OF » et « Cdes simples » de HistoriqueDossiers (BTN_Valider, InitWhere) et de DOS500S.
// Séparée de la lecture pour être testée sans base : texte SQL + paramètres dans l'ordre des « ? ».
// Écarts volontaires (signalés « ÉCART ») :
//   - tout est paramétré (le WinDev et le RPG concaténaient les valeurs saisies) ;
//   - une ligne par dossier (le WinDev listait une ligne par article d'OF) : nombre d'articles, quantité fabriquée totale
//     et première commande servie en colonnes, articles en détail dans la fiche ;
//   - article, commande servie : EXISTS sur AB0020, sans ligne en double.
// =====================================================================
internal static class RequeteListeDossiers
{
    public sealed record Requete(string Sql, IReadOnlyList<object?> Parametres);

    // Colonnes lues, dans l'ordre (voir ConsultationDossiersDb2.LireResume)
    private const string Colonnes = """
        a.RDOSS, a.CCDCLE, a.CCTYPC, a.RGEN, a.RCLI, e.CNOM, a.CCREFC, a.CCDES1, a.CCDES2, a.CCQTEC,
        CASE WHEN a.CCTYPC = '2' THEN COALESCE(x.FAB, 0) ELSE a.CCQTEF END,
        a.CCDATA, a.CCDATM, a.CCDATJ, a.CCDTLA, a.CCDTLM, a.CCDTLJ, a.CCSLDA, a.CCSLDM, a.CCSLDJ, a.CCTAGS,
        a.CCINAT, a.CCREP, r.INOM, a.CCDEV, a.CCMODL, a.CCRFIM, COALESCE(x.NB, 0), x.PREM, COALESCE(x.NBC, 0)
        """;

    public const int NbColonnes = 30;

    // Articles de l'OF (AB0020) agrégés en une seule lecture par dossier (LATERAL : deux fois plus rapide que quatre
    // sous-requêtes, mesuré sur la société 22 : 10 000 dossiers en 0,6 s au lieu de 1 s)
    private static string Source(string b) => $"""
        FROM {b}.AB001 a
        LEFT OUTER JOIN {b}.AA0003 e ON e.RSOC = a.RSOC AND e.RGEN = a.RGEN AND e.RCLI = a.RCLI
        LEFT OUTER JOIN {b}.B000F r ON r.RSOC = a.RSOC AND r.RREPR = a.CCREP AND r.ITAG <> '*'
        LEFT OUTER JOIN LATERAL (
            SELECT SUM(l.LAQTEF) AS FAB, COUNT(*) AS NB,
                   MIN(CASE WHEN l.LADOSC <> 0 THEN DIGITS(l.LADOSC) CONCAT l.LACLDC END) AS PREM,
                   COUNT(DISTINCT CASE WHEN l.LADOSC <> 0 THEN DIGITS(l.LADOSC) CONCAT l.LACLDC END) AS NBC
            FROM {b}.AB0020 l WHERE l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE) x ON 1 = 1
        """;

    public static Requete Construire(string bib, int societe, CriteresDossiers c)
    {
        var b = BaseDb2.Bibliotheque(bib);
        var parametres = new List<object?>();
        var sql = new StringBuilder($"""
            SELECT {Colonnes}
            {Source(b)}
            WHERE a.RSOC = ?
            """);
        parametres.Add(societe);

        void Et(string condition, params object?[] valeurs)
        {
            sql.Append("\n  AND ").Append(condition);
            parametres.AddRange(valeurs);
        }

        Et(c.Type switch
        {
            FiltreTypeDossier.CommandesSimples => "a.CCTYPC = '1'",
            FiltreTypeDossier.Of => "a.CCTYPC = '2'",
            _ => "a.CCTYPC IN ('1', '2')",
        });
        if (!c.AvecSoldes) Et("a.CCTAGS = ' '");

        if (c.Numero is > 0)
        {
            Et("a.RDOSS = ?", c.Numero);
            if (Rempli(c.Cle)) Et("a.CCDCLE = ?", c.Cle);
        }
        if (c.CompteClient is > 0) Et("a.RGEN = ? AND a.RCLI = ?", c.CompteGeneral ?? 0, c.CompteClient);
        else if (c.CompteGeneral is > 0) Et("a.RGEN = ?", c.CompteGeneral);
        if (c.Representant is > 0) Et("a.CCREP = ?", c.Representant);
        if (c.Devis is > 0) Et("a.CCDEV = ?", c.Devis);
        if (c.Modele is > 0) Et("a.CCMODL = ?", c.Modele);
        if (c.Commande is > 0)
            Et($"EXISTS (SELECT 1 FROM {b}.AB0020 l WHERE l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE AND l.LADOSC = ?)",
                c.Commande);
        if (Rempli(c.Article))
        {
            var (condition, valeur) = Joker("l.LAART", c.Article);
            Et($"EXISTS (SELECT 1 FROM {b}.AB0020 l WHERE l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE AND {condition})",
                valeur);
        }
        if (Rempli(c.ReferenceCommande)) Et($"UPPER(a.CCREFC) LIKE ? {Echappement}", Commence(c.ReferenceCommande));
        // Réf. imprimé : celle du dossier (type 1) ou celle de l'un des articles de l'OF (SPF010, type 2), comme HistoriqueDossiers
        if (Rempli(c.ReferenceImprime))
            Et($"""
                (UPPER(a.CCRFIM) LIKE ? {Echappement}
                 OR EXISTS (SELECT 1 FROM {b}.AB0020 l JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND
                            WHERE l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE AND UPPER(s.ARFIMP) LIKE ? {Echappement}))
                """, Commence(c.ReferenceImprime), Commence(c.ReferenceImprime));
        if (Rempli(c.Fabricant)) Et("a.CCINAT = ?", c.Fabricant);

        // Chaque mot dans l'une des deux désignations du dossier (sans tenir compte de la casse)
        foreach (var mot in Mots(c.Designation))
            Et($"(UPPER(a.CCDES1) LIKE ? {Echappement} OR UPPER(a.CCDES2) LIKE ? {Echappement})", Contient(mot), Contient(mot));

        const string dateOuverture = "(a.CCDATA * 10000 + a.CCDATM * 100 + a.CCDATJ)";
        const string dateLivraison = "(a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ)";
        if (c.Du is { } du) Et($"{dateOuverture} >= ?", BaseDb2.AAAAMMJJ(du));
        if (c.Au is { } au) Et($"{dateOuverture} <= ?", BaseDb2.AAAAMMJJ(au));
        if (c.LivraisonDu is { } ldu) Et($"{dateLivraison} >= ?", BaseDb2.AAAAMMJJ(ldu));
        if (c.LivraisonAu is { } lau) Et($"{dateLivraison} <= ?", BaseDb2.AAAAMMJJ(lau));

        // Plus récents d'abord (DOS500S) ; une ligne de plus que le maximum pour savoir si on coupe
        sql.Append($"\nORDER BY a.RDOSS DESC, a.CCDCLE\nFETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY");
        return new Requete(sql.ToString(), parametres);
    }

    // Jokers de HistoriqueDossiers : *x* contient, *x finit par, x* commence par, x égal
    internal static (string Condition, string Valeur) Joker(string colonne, string saisie)
    {
        var debut = saisie.StartsWith('*');
        var fin = saisie.EndsWith('*') && saisie.Length > 1;
        var texte = Echapper(saisie.Trim('*'));
        return (debut, fin) switch
        {
            (true, true) => ($"{colonne} LIKE ? {Echappement}", $"%{texte}%"),
            (true, false) => ($"TRIM({colonne}) LIKE ? {Echappement}", $"%{texte}"),
            (false, true) => ($"{colonne} LIKE ? {Echappement}", $"{texte}%"),
            _ => ($"{colonne} = ?", saisie),
        };
    }

    internal static IEnumerable<string> Mots(string? texte) =>
        (texte ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.ToUpperInvariant()).Distinct();

    private static bool Rempli(string? s) => !string.IsNullOrWhiteSpace(s);

    // Motifs LIKE : % et _ saisis sont cherchés tels quels (échappés par « \ »)
    private const string Echappement = "ESCAPE '\\'";
    private static string Commence(string s) => Echapper(s.Trim().ToUpperInvariant()) + "%";
    private static string Contient(string mot) => "%" + Echapper(mot) + "%";
    internal static string Echapper(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
