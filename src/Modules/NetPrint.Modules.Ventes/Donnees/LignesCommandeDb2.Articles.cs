using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using static NetPrint.Modules.Ventes.Donnees.RequeteListeCommandes;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Recherche d'articles de la ligne de commande (SPF010) : client (AGEN, ACLI), début du code article, mots de la
// désignation (ADES) et de la référence imprimée (ARFIMP), format fini (ALRFF largeur, AHAFF hauteur, A3COTE 3e cote)
// =====================================================================
internal sealed partial class LignesCommandeDb2
{
    public async Task<ResultatRecherche<ArticleTrouve>> RechercherArticlesAsync(int societe, CriteresArticles c, CancellationToken ct)
    {
        var b = Bib;
        var criteres = new List<string>();
        var valeurs = new List<object?> { societe };
        if (c.CompteGeneral is > 0 && c.CompteClient is > 0)
        {
            criteres.Add("a.AGEN = ? AND a.ACLI = ?");
            valeurs.AddRange([c.CompteGeneral.Value, c.CompteClient.Value]);
        }
        if (!string.IsNullOrWhiteSpace(c.Article))
        {
            criteres.Add(@"a.AARTIC LIKE ? ESCAPE '\'");
            valeurs.Add($"{Echapper(c.Article.Trim().ToUpperInvariant())}%");
        }
        Mots(c.Designation, "UPPER(a.ADES)");
        Mots(c.ReferenceImprime, "UPPER(a.ARFIMP)");
        if (c.Largeur is > 0) { criteres.Add("a.ALRFF = ?"); valeurs.Add(c.Largeur.Value); }
        if (c.Hauteur is > 0) { criteres.Add("a.AHAFF = ?"); valeurs.Add(c.Hauteur.Value); }
        if (c.TroisiemeCote is > 0) { criteres.Add("a.A3COTE = ?"); valeurs.Add(c.TroisiemeCote.Value); }
        if (!c.AvecRemplaces) criteres.Add("a.AREMPL NOT IN ('C', 'O')");

        var maximum = LimitesRecherche.Maximum;
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"""
            SELECT a.AARTIC, a.AINDIC, a.ADES, a.ARFIMP, a.ALRFF, a.AHAFF, a.A3COTE, a.AGEN, a.ACLI, c.CNOM,
                   CASE WHEN a.AREMPL IN ('C', 'O') THEN 1 ELSE 0 END
            FROM {b}.SPF010 a
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.AGEN AND c.RCLI = a.ACLI
            WHERE a.RSOC = ?{string.Concat(criteres.Select(x => " AND " + x))}
            ORDER BY a.AARTIC, a.AINDIC
            FETCH FIRST {maximum + 1} ROWS ONLY
            """, ct, [.. valeurs]);
        var liste = new List<ArticleTrouve>();
        while (await rd.ReadAsync(ct))
            liste.Add(new ArticleTrouve(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Nombre(4), rd.Nombre(5), rd.Nombre(6),
                rd.Entier(7), rd.Entier(8), rd.Texte(9), rd.Entier(10) != 0));
        var tronque = liste.Count > maximum;
        return new(tronque ? liste[..maximum] : liste, tronque);

        // Chaque mot doit figurer dans la zone ; % et _ tapés sont cherchés tels quels
        void Mots(string? texte, string zone)
        {
            foreach (var mot in (texte ?? "").ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                criteres.Add($@"{zone} LIKE ? ESCAPE '\'");
                valeurs.Add($"%{Echapper(mot)}%");
            }
        }
    }
}
