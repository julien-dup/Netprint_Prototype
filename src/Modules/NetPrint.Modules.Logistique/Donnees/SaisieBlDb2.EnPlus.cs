using System.Data.Odbc;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Modules.Logistique.Services;

namespace NetPrint.Modules.Logistique.Donnees;

// =====================================================================
// Éléments à facturer en plus d'un élément de BL (EXP011, fenêtre F10 d'EXP010) : codes lignes (FAC020), unités (AA00083 UV),
// articles (SPF010), lecture et écriture. La facturation les lit (HPFACT <> 'O') et les marque facturés.
// =====================================================================
internal sealed partial class SaisieBlDb2
{
    public async Task<ReferentielsEnPlus> ReferentielsEnPlusAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        var codes = new List<CodeLigneFacture>();
        await using (var rd = await Lire(cnx, "SELECT RLIGNE, LTYPE, LLIB FROM {b}.FAC020 WHERE RSOC = ? ORDER BY RLIGNE", ct, societe))
            while (await rd.ReadAsync(ct)) codes.Add(new CodeLigneFacture(rd.Texte(0), rd.Texte(1), rd.Texte(2)));
        // Unités : arguments de 2 caractères (les autres sont les libellés anglais), comme la saisie des commandes
        var unites = new List<UniteVente>();
        await using (var rd = await Lire(cnx, """
            SELECT RARG, MAX(TLIB1) FROM {b}.AA00083
            WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND LENGTH(RTRIM(RARG)) = 2
            GROUP BY RARG ORDER BY RARG
            """, ct, societe))
            while (await rd.ReadAsync(ct)) unites.Add(new UniteVente(rd.Texte(0), rd.Texte(1)));
        return new ReferentielsEnPlus(codes, unites);
    }

    public async Task<Dictionary<(string Article, string Indice), ArticleEnPlus>> ArticlesEnPlusAsync(int societe,
        IEnumerable<(string Article, string Indice)> articles, CancellationToken ct)
    {
        var resultat = new Dictionary<(string, string), ArticleEnPlus>();
        await using var cnx = await OuvrirAsync(ct);
        foreach (var (article, indice) in articles)
        {
            await using var rd = await Lire(cnx, "SELECT ADES, ASTK, AREMPL FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?", ct,
                societe, article, indice);
            if (await rd.ReadAsync(ct)) resultat[(article, indice)] = new ArticleEnPlus(rd.Texte(0), rd.Texte(1) == "O", rd.Texte(2) == "C");
        }
        return resultat;
    }

    // Éléments en plus enregistrés d'un élément (modification)
    public async Task<List<ElementEnPlus>> EnPlusAsync(int societe, int numeroBl, int element, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        var lignes = new List<ElementEnPlus>();
        await using var rd = await Lire(cnx, """
            SELECT HPCL, HPART, HPIND, HPQTE, HPDES, HPUT, HPPU, HPTXCO FROM {b}.EXP011
            WHERE RSOC = ? AND HNOBL = ? AND HNUM = ? ORDER BY HPLIG
            """, ct, societe, numeroBl, element);
        while (await rd.ReadAsync(ct))
            lignes.Add(new ElementEnPlus
            {
                CodeLigne = rd.Texte(0), Article = rd.Texte(1), Indice = rd.Texte(2), Quantite = rd.Entier(3), Designation = rd.Texte(4),
                Unite = rd.Texte(5), PrixUnitaire = rd.Nombre(6), TauxCommission = rd.Nombre(7),
            });
        return lignes;
    }

    // Réécrit les éléments en plus de l'élément (comme EXP010 SPVAL : tous supprimés puis réécrits, n° de ligne à la suite),
    // non facturés (HPFACT = 'N' : le RPG laissait la zone à blanc, mais UTITXTVA ne change la TVA que des lignes à 'N')
    private async Task EcrireEnPlusAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int numero, int element,
        IReadOnlyList<ElementEnPlus> lignes, CancellationToken ct)
    {
        await Executer(cnx, tx, "DELETE FROM {b}.EXP011 WHERE RSOC = ? AND HNOBL = ? AND HNUM = ?", ct, societe, numero, element);
        var no = 0;
        foreach (var l in lignes)
            await Executer(cnx, tx, """
                INSERT INTO {b}.EXP011 (RSOC, HNOBL, HNUM, HPLIG, HPCL, HPART, HPIND, HPQTE, HPDES, HPUT, HPPU, HPPUA, HPFACT, HPNFAC,
                    HPNELT, HPDFAA, HPDFAM, HPDFAJ, HPTXCO)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 0, 'N', 0, 0, 0, 0, 0, ?)
                """, ct, societe, numero, element, ++no, Tronquer(l.CodeLigne, 1), Tronquer(l.Article, 15), Tronquer(l.Indice, 2), l.Quantite,
                Tronquer(l.Designation, 40), Tronquer(l.Unite, 2), Math.Round(l.PrixUnitaire, 2, MidpointRounding.AwayFromZero), Math.Round(l.TauxCommission, 2, MidpointRounding.AwayFromZero));
    }
}
