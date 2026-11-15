using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Stock;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Articles à fabriquer d'un OF (AB0020 ; articles SPF010 ; commandes AB001 / NEG100 ; étude ETU010E / ETU010D ; ABREPD, AFC020,
// AB009 d'une ligne retirée ; attendu AK00F), lus et enregistrés en une transaction (DOS591, lot P6b)
internal sealed class ArticlesAFabriquerDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // OF (type 2) seulement ; null sinon ou si inaccessible
    public async Task<ArticlesAFabriquerLus?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        ArticlesAFabriquerLus lu;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCDES1, a.CCTAGS, a.CCOP11, a.CCQTEC, a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ FROM {b}.AB001 a
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)} AND a.CCTYPC = '2'
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            lu = new ArticlesAFabriquerLus(numero, cle, rd.Texte(0), rd.Texte(1) != "", rd.Texte(2) == "O", false, (long)rd.Nombre(3),
                BaseDb2.DateAAAAMMJJ(rd.Entier(4)), [], "");
        }
        return lu with { Lignes = await LignesAsync(cnx, null, b, societe, numero, cle, ct, avecBag: true) };
    }

    // avecBag : dernier cycle AB009 de chaque article pour sa pastille (pas utile pour la relecture de l'enregistrement)
    private static async Task<List<LigneArticle>> LignesAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct, bool avecBag = false)
    {
        var bag = avecBag
            ? $"""
              LEFT OUTER JOIN {b}.AB009 g ON g.RSOC = l.RSOC AND g.RDOSS = l.RDOSS AND g.F9DCLE = l.LADCLE AND g.F9ART = l.LAART AND g.F9IND = l.LAIND
                AND g.F9LIG = (SELECT MAX(x.F9LIG) FROM {b}.AB009 x WHERE x.RSOC = l.RSOC AND x.RDOSS = l.RDOSS AND x.F9DCLE = l.LADCLE
                                 AND x.F9ART = l.LAART AND x.F9IND = l.LAIND)
              """
            : "";
        var colonnesBag = avecBag ? "CASE WHEN g.F9LIG IS NULL THEN 0 ELSE 1 END, COALESCE(g.F9ACT, ' '), COALESCE(g.F9DTR, 0)" : "0, ' ', 0";
        var lignes = new List<LigneArticle>();
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT l.LALIG, TRIM(l.LAART), TRIM(l.LAIND), l.LAQTEC, l.LAQTEA, l.LADOSC, l.LACLDC, l.LADTFF, l.LADEPD, l.LASOLD, l.LAQTEF, l.LATYPE,
                   COALESCE(TRIM(s.ADES), ''), COALESCE(TRIM(s.ARFIMP), ''), {colonnesBag}
            FROM {b}.AB0020 l LEFT OUTER JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND
            {bag}
            WHERE l.RSOC = ? AND l.RDOSS = ? AND l.LADCLE = ? ORDER BY l.LALIG
            """, ct, societe, numero, cle);
        while (await rd.ReadAsync(ct))
            lignes.Add(new LigneArticle
            {
                Ligne = rd.Entier(0), Article = rd.Texte(1), Indice = rd.Texte(2), QuantiteLancee = (long)rd.Nombre(3) is var q && q != 0 ? q : null,
                QuantiteAffectee = (long)rd.Nombre(4) is var a && a != 0 ? a : null, Commande = rd.Entier(5) is var c && c != 0 ? c : null,
                CleCommande = rd.Texte(6), DateFin = BaseDb2.DateAAAAMMJJ(rd.Entier(7)), Depot = rd.Entier(8) is var d && d != 0 ? d : null,
                Soldee = rd.Texte(9) == "O", Fabriquee = rd.Nombre(10), Type = rd.Texte(11), Designation = rd.Texte(12), ReferenceImprimee = rd.Texte(13),
                Bag = ArticlesAFabriquerService.Pastille(rd.Entier(14) > 0, rd.Texte(15), rd.Entier(16)),
            });
        return lignes;
    }

    // Lignes proposées depuis une commande de type 3 ou 4 ; null si la commande n'existe pas ou n'est pas de type 3 / 4
    public async Task<IReadOnlyList<LigneArticle>?> LignesCommandeAsync(int societe, int numero, string cle, int commande, string cleCommande,
        int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        DateOnly? livraison;
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)} AND a.CCTYPC = '2'
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"L'OF {numero:00000}/{cle} n'existe pas ou ne vous est pas accessible.");
            livraison = BaseDb2.DateAAAAMMJJ(rd.Entier(0));
        }
        // Commande de type 3 ou 4, du représentant imposé s'il y en a un
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT CCTYPC FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?{(representant is null ? "" : " AND CCREP = ?")}
            """, ct, representant is null ? [societe, commande, cleCommande] : [societe, commande, cleCommande, representant]))
            if (!await rd.ReadAsync(ct) || rd.Texte(0) is not ("3" or "4")) return null;
        var lignes = new List<LigneArticle>();
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT TRIM(n.DNART), TRIM(n.DNIND), SUM(n.DNQTEC - n.DNQTEL), MIN(n.DNNLIG), COALESCE(MAX(TRIM(s.ADES)), ''), COALESCE(MAX(TRIM(s.ARFIMP)), '')
            FROM {b}.NEG100 n LEFT OUTER JOIN {b}.SPF010 s ON s.RSOC = n.RSOC AND s.AARTIC = n.DNART AND s.AINDIC = n.DNIND
            WHERE n.RSOC = ? AND n.RDOSS = ? AND n.DNDCLE = ? AND n.DNSOLD <> 'O' AND n.DNQTEC > n.DNQTEL AND n.DNART <> ' '
              AND COALESCE(s.AOPT1, ' ') <> 'N'
            GROUP BY n.DNART, n.DNIND ORDER BY MIN(n.DNNLIG)
            """, ct, societe, commande, cleCommande))
            while (await rd.ReadAsync(ct))
            {
                var reste = (long)Math.Ceiling(rd.Nombre(2));
                lignes.Add(new LigneArticle
                {
                    Article = rd.Texte(0), Indice = rd.Texte(1), QuantiteLancee = reste, QuantiteAffectee = reste, Commande = commande,
                    CleCommande = cleCommande, DateFin = livraison, Designation = rd.Texte(4), ReferenceImprimee = rd.Texte(5),
                });
            }
        return lignes;
    }

    // Article et commande de chaque ligne
    public async Task<IReadOnlyList<ReferencesArticle>> VerifierAsync(int societe, IReadOnlyList<LigneArticle> lignes, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var articles = new Dictionary<string, (bool, bool, string, bool)>();
        var commandes = new Dictionary<string, (bool, string)>();
        var refs = new List<ReferencesArticle>();
        foreach (var l in lignes)
        {
            var cleArticle = ArticlesAFabriquerService.Cle(l.Article, l.Indice);
            if (!articles.TryGetValue(cleArticle, out var a))
            {
                a = (false, false, "", false);
                if (l.Article != "")
                    await using (var rd = await Db2Production.Lire(cnx, null, $"""
                        SELECT AREMPL, ATYPEA, ASTK, AOPT6 FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?
                        """, ct, societe, l.Article, l.Indice == "" ? " " : l.Indice))
                        if (await rd.ReadAsync(ct)) a = (true, rd.Texte(0) == "C", rd.Texte(1), rd.Texte(2) == "O" && rd.Texte(3) != "O");
                articles[cleArticle] = a;
            }
            (bool Existe, string Type) c = (false, "");
            if (l.Commande is { } n)
            {
                var cleCommande = $"{n}/{l.CleCommande}";
                if (!commandes.TryGetValue(cleCommande, out c))
                {
                    await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT CCTYPC FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                                     ct, societe, n, l.CleCommande == "" ? " " : l.CleCommande))
                        c = await rd.ReadAsync(ct) ? (true, rd.Texte(0)) : (false, "");
                    commandes[cleCommande] = c;
                }
            }
            refs.Add(new ReferencesArticle(a.Item1, a.Item2, a.Item3, a.Item4, c.Existe, c.Type));
        }
        return refs;
    }

    // Articles de l'étude rattachée au dossier (ETU010E.ETDOSS / ETDCLE) ; null sans étude
    public async Task<IReadOnlySet<string>?> EtudeAsync(int societe, int numero, string cle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        int? etude = null;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT MAX(RETUDE) FROM {b}.ETU010E WHERE RSOC = ? AND ETDOSS = ? AND ETDCLE = ?",
                         ct, societe, numero, cle))
            if (await rd.ReadAsync(ct) && !rd.IsDBNull(0)) etude = rd.Entier(0);
        if (etude is null) return null;
        var articles = new HashSet<string>();
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT TRIM(EDART), TRIM(EDIND) FROM {b}.ETU010D WHERE RSOC = ? AND RETUDE = ? AND EDART <> ' '",
                         ct, societe, etude))
            while (await rd.ReadAsync(ct)) articles.Add(ArticlesAFabriquerService.Cle(rd.Texte(0), rd.Texte(1)));
        return articles;
    }

    public async Task EnregistrerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<LigneArticle> lignes, string empreinte,
        Func<IEnumerable<LigneArticle>, string> empreinteDe, int? representant, CancellationToken ct) =>
        await Db2Production.EnTransactionAsync(config, (cnx, tx) =>
            EnregistrerDansAsync(cnx, tx, Bib, societe, numero, cle, lignes, empreinte, empreinteDe, ct, representant), ct);

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        IReadOnlyList<LigneArticle> lignes, string empreinte, Func<IEnumerable<LigneArticle>, string> empreinteDe, CancellationToken ct,
        int? representant = null)
    {
        async Task Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "ses articles à fabriquer ne peuvent plus être modifiés", ct);
        var actuelles = await LignesAsync(cnx, tx, b, societe, numero, cle, ct);
        if (empreinteDe(actuelles) != empreinte)
            throw new RegleMetierException("Les articles à fabriquer ont été modifiés par un autre utilisateur depuis leur ouverture : rechargez le dossier.");
        var lues = actuelles.ToDictionary(l => l.Ligne);
        var touches = new HashSet<(string Article, string Indice)>();

        // Lignes retirées : pas si fabriquées, soldées ou protégées ; répartition, fiche de composition (et BAG si l'article disparaît)
        var gardees = lignes.Where(l => l.Ligne > 0).Select(l => l.Ligne).ToHashSet();
        var articlesRestants = lignes.Select(l => (l.Article, l.Indice)).ToHashSet();
        // Ligne retirée ou dont l'article change : sa répartition ABREPD, sa fiche de composition AFC020, et le BAG AB009 de
        // l'article s'il ne reste sur aucune ligne
        async Task NettoyerAsync(LigneArticle r)
        {
            await Executer($"DELETE FROM {b}.ABREPD WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?", societe, numero, cle, r.Ligne);
            await Executer($"""
                DELETE FROM {b}.AFC020 WHERE RSOC = ? AND FCDOSS = ? AND FCDCLE = ? AND LALIG = ?
                  AND RNFICO IN (SELECT s.ANFICO FROM {b}.SPF010 s WHERE s.RSOC = ? AND s.AARTIC = ? AND s.AINDIC = ?)
                """, societe, numero, cle, r.Ligne, societe, r.Article, Blanc(r.Indice));
            if (!articlesRestants.Contains((r.Article, r.Indice)))
                await Executer($"DELETE FROM {b}.AB009 WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? AND F9ART = ? AND F9IND = ?",
                    societe, numero, cle, r.Article, Blanc(r.Indice));
            touches.Add((r.Article, r.Indice));
        }
        foreach (var r in actuelles.Where(a => !gardees.Contains(a.Ligne)))
        {
            if (r.Fabriquee != 0 || r.Soldee || r.Protegee)
                throw new RegleMetierException($"La ligne {r.Ligne} ({r.Article}) est soldée, protégée ou déjà fabriquée : elle ne peut pas être supprimée.");
            await Executer($"DELETE FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?", societe, numero, cle, r.Ligne);
            await NettoyerAsync(r);
        }

        var suivant = actuelles.Select(a => a.Ligne).DefaultIfEmpty(0).Max();
        foreach (var l in lignes)
        {
            var zones = new Dictionary<string, object?>
            {
                ["LAART"] = l.Article, ["LAIND"] = Blanc(l.Indice), ["LAQTEC"] = l.QuantiteLancee ?? 0, ["LAQTEA"] = l.QuantiteAffectee ?? 0,
                ["LADOSC"] = l.Commande ?? 0, ["LACLDC"] = Blanc(l.CleCommande), ["LADTFF"] = l.DateFin is { } d ? d.Year * 10000 + d.Month * 100 + d.Day : 0,
                ["LADEPD"] = l.Depot ?? 0, ["LASOLD"] = l.Soldee ? "O" : " ",
            };
            if (l.Ligne > 0 && lues.TryGetValue(l.Ligne, out var avant))
            {
                if (avant.Protegee || Identique(avant, l)) continue;   // ligne protégée ou inchangée : non réécrite
                if (avant.Soldee && l.Soldee)
                    throw new RegleMetierException($"La ligne {l.Ligne} est soldée : réactivez-la avant de la modifier.");
                if (avant.Fabriquee != 0 && (avant.Article != l.Article || avant.Indice != l.Indice))
                    throw new RegleMetierException($"La ligne {l.Ligne} a une quantité fabriquée : son article ne change plus.");
                // Autre article : répartition, fiche de composition et BAG de l'ancien ne valent plus
                if (avant.Article != l.Article || avant.Indice != l.Indice)
                    await NettoyerAsync(avant);
                var noms = zones.Keys.ToList();
                await Executer($"""
                    UPDATE {b}.AB0020 SET {string.Join(", ", noms.Select(n => n + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?
                    """, [.. noms.Select(n => zones[n]), societe, numero, cle, l.Ligne]);
                touches.Add((avant.Article, avant.Indice));
            }
            else
            {
                if (++suivant > 9999) throw new RegleMetierException("Un dossier a au plus 9 999 lignes d'articles à fabriquer.");
                await TablesDb2.InsererAsync(cnx, tx, b, "AB0020", new Dictionary<string, object?>(zones)
                {
                    ["RSOC"] = societe, ["RDOSS"] = numero, ["LADCLE"] = cle, ["LALIG"] = suivant, ["LAQTEF"] = 0m, ["LATYPE"] = "N",
                }, ct);
            }
            touches.Add((l.Article, l.Indice));
        }

        // Attendu des articles touchés (STOCK04 natif), au dépôt principal
        foreach (var (article, indice) in touches.Where(t => t.Article != ""))
            if (await AttenduStock.PositionAsync(cnx, tx, b, societe, article, Blanc(indice), ct) is { } p)
                await AttenduStock.RecalculerAsync(cnx, tx, b, societe, p, ct);
    }

    // Zones saisissables identiques
    private static bool Identique(LigneArticle a, LigneArticle l) =>
        a.Article == l.Article && a.Indice == l.Indice && a.QuantiteLancee == l.QuantiteLancee && a.QuantiteAffectee == l.QuantiteAffectee
        && a.Commande == l.Commande && a.CleCommande == l.CleCommande && a.DateFin == l.DateFin && a.Depot == l.Depot && a.Soldee == l.Soldee;

    private static string Blanc(string v) => v == "" ? " " : v;
}
