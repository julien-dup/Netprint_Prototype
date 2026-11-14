using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Stock;

// =====================================================================
// Quantité attendue d'un article fabriqué (AK00F.PRQCDE / PRVCDE), calcul natif de STOCK04 pour les articles à fabriquer (lot
// P6b ; remplace l'appel du programme IBM i). Fiche : D:\docs\Netprint\Mouvements de stock\fiches\STOCK03-STOCK04.md (R2, R3, R5,
// R7) ; source STOCK04 l. 100-405 (TRTAK, TRTNG).
//   - type de stock de l'article (GETTYPSTOC) : article géré en stock (SPF010.ASTK = O) ; négoce (ATYPEA 1) → STO005.PSTSNE,
//     produit fini (2) → PSTSP1, PSTSP2 ou PSTSP3 selon ATYFAC, semi-fini (3) → PSTSSF ; position au dépôt principal (PSDEPP) ;
//   - attendu = Σ (lancé − fabriqué) des lignes AB0020 non soldées (sélection du logique AB0020L1, LASOLD ≠ O) de l'article et
//     de l'indice dont le lancé couvre le fabriqué, sur un dossier présent dans AB001 (les lancements temporaires AB001T sont
//     ignorés) ; validé contre AK00F (0 écart sur 177 positions des sociétés 9, 11 et 22) ;
//   - négoce et produit fini (AG00F.TSPOUM N ou C, TRTNG) : + Σ (commandé − livré) positifs des achats A1002 non soldés dont
//     l'en-tête A1001 existe (logique A1002L3), et valeur PRVCDE = Σ arrondi(reste × prix) sans conversion d'unité (TRTNG ne
//     convertit pas : seul TRT10, papier et matière, appelle STO141B) ; autres natures (TRTAK) : PRVCDE inchangée ;
//   - position absente : créée à zéro (période du type de stock).
// Papier et matière (M, P : achats seuls, avec conversion STO141B) ne dépendent pas des articles à fabriquer : non repris ici.
// =====================================================================
public static class AttenduStock
{
    // Position (type de stock, dépôt principal) d'un article géré en stock ; null si l'article n'est pas géré en stock ou n'a
    // pas de type de stock
    public static async Task<PositionStock?> PositionAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, string article,
        string indice, CancellationToken ct)
    {
        await using var rd = await LireAsync(cnx, tx, $"""
            SELECT s.ASTK, s.ATYPEA, s.ATYFAC, p.PSDEPP, p.PSTSNE, p.PSTSP1, p.PSTSP2, p.PSTSP3, p.PSTSSF
            FROM {b}.SPF010 s JOIN {b}.STO005 p ON p.RSOC = s.RSOC
            WHERE s.RSOC = ? AND s.AARTIC = ? AND s.AINDIC = ?
            """, ct, societe, article, indice);
        if (!await rd.ReadAsync(ct) || rd.Texte(0) != "O") return null;
        var type = rd.Texte(1) switch
        {
            "1" => rd.Texte(4),
            "2" => rd.Texte(2) switch { "2" => rd.Texte(6), "3" => rd.Texte(7), _ => rd.Texte(5) },
            "3" => rd.Texte(8),
            _ => "",
        };
        return type == "" ? null : new PositionStock(type, rd.Entier(3), article, indice);
    }

    // Attendu calculé (sans écrire) : quantité et valeur (valeur nulle pour les natures autres que N / C)
    public static async Task<(decimal Quantite, decimal? Valeur)> CalculerAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe,
        PositionStock p, CancellationToken ct)
    {
        var nature = await NatureAsync(cnx, tx, b, societe, p.TypeStock, ct);
        await using var rd = await LireAsync(cnx, tx, $"SELECT {Lances(b)}, {Achats(b)}, {ValeurAchats(b)} FROM SYSIBM.SYSDUMMY1", ct,
            [societe, p.Reference, p.Indice, .. CleAchats(societe, p), .. CleAchats(societe, p)]);
        await rd.ReadAsync(ct);
        return nature is "N" or "C" ? (rd.Nombre(0) + rd.Nombre(1), rd.Nombre(2)) : (rd.Nombre(0), null);
    }

    // Recalcul et écriture de PRQCDE (et PRVCDE pour N / C) ; position créée si absente
    public static async Task RecalculerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, PositionStock p, CancellationToken ct)
    {
        var nature = await NatureAsync(cnx, tx, b, societe, p.TypeStock, ct);
        if (nature is "M" or "P") return;
        await using (var cmd = Commande(cnx, tx, $"""
            INSERT INTO {b}.AK00F (RSOC, PRTSTO, PRDEP, PRREF, PRIND, PRFAM, PRSFAM, PRGRAM, PRLARG, PRHAUT, PRPERI)
            SELECT s.RSOC, CAST(? AS CHAR(2)), CAST(? AS NUMERIC(3, 0)), s.AARTIC, s.AINDIC, s.AFAM, s.ASFAM, 0, 0, 0,
                   COALESCE((SELECT t.TSAA * 100 + t.TSMM FROM {b}.AG00F t WHERE t.RSOC = s.RSOC AND t.TSTSTO = ?), 0)
            FROM {b}.SPF010 s
            WHERE s.RSOC = ? AND s.AARTIC = ? AND s.AINDIC = ?
              AND NOT EXISTS (SELECT 1 FROM {b}.AK00F k WHERE k.RSOC = s.RSOC AND k.PRTSTO = ? AND k.PRDEP = ? AND k.PRREF = s.AARTIC AND k.PRIND = s.AINDIC)
            """, [p.TypeStock, p.Depot, p.TypeStock, societe, p.Reference, p.Indice, p.TypeStock, p.Depot]))
            try { await cmd.ExecuteNonQueryAsync(ct); }
            catch (OdbcException ex) when (ex.Message.Contains("SQL0803")) { }   // créée au même moment par un autre recalcul

        var negoce = nature is "N" or "C";
        await using var maj = Commande(cnx, tx, $"""
            UPDATE {b}.AK00F SET PRQCDE = {Lances(b)}{(negoce ? $" + {Achats(b)}, PRVCDE = {ValeurAchats(b)}" : "")}
            WHERE RSOC = ? AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ?
            """, [societe, p.Reference, p.Indice, .. negoce ? CleAchats(societe, p) : [], .. negoce ? CleAchats(societe, p) : [],
                societe, p.TypeStock, p.Depot, p.Reference, p.Indice]);
        await maj.ExecuteNonQueryAsync(ct);
    }

    // Σ (lancé − fabriqué) des lignes d'OF de l'article dont le lancé couvre le fabriqué, dossier présent dans AB001
    private static string Lances(string b) => $"""
        (SELECT COALESCE(SUM(l.LAQTEC - l.LAQTEF), 0) FROM {b}.AB0020 l
         WHERE l.RSOC = ? AND l.LAART = ? AND l.LAIND = ? AND l.LASOLD <> 'O' AND l.LAQTEC >= l.LAQTEF
           AND EXISTS (SELECT 1 FROM {b}.AB001 d WHERE d.RSOC = l.RSOC AND d.RDOSS = l.RDOSS AND d.CCDCLE = l.LADCLE))
        """;

    // Reste à livrer des achats de la position, et sa valeur arrondie ligne par ligne (MULT(H))
    private static string Achats(string b) => $"""
        (SELECT COALESCE(SUM(c.CDQCD2 - c.CDQLI2), 0) FROM {b}.A1002 c
         WHERE {FiltreAchats(b)})
        """;

    private static string ValeurAchats(string b) => $"""
        (SELECT COALESCE(SUM(DECIMAL(ROUND((c.CDQCD2 - c.CDQLI2) * c.CDPU, 2), 9, 2)), 0) FROM {b}.A1002 c
         WHERE {FiltreAchats(b)})
        """;

    // Lignes d'achat de la position encore à livrer, non soldées, avec leur en-tête de commande (logique A1002L3)
    private static string FiltreAchats(string b) => $"""
        c.RSOC = ? AND c.CDTSTO = ? AND c.CDDEP = ? AND c.CDREF = ? AND c.CDIND = ? AND c.CDQCD2 > c.CDQLI2 AND c.CDSOLD = ' '
        AND EXISTS (SELECT 1 FROM {b}.A1001 h WHERE h.RSOC = c.RSOC AND h.CECDE = c.CDCDE)
        """;

    private static object?[] CleAchats(int societe, PositionStock p) => [societe, p.TypeStock, p.Depot, p.Reference, p.Indice];

    private static async Task<string> NatureAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, string type, CancellationToken ct)
    {
        await using var rd = await LireAsync(cnx, tx, $"SELECT TSPOUM FROM {b}.AG00F WHERE RSOC = ? AND TSTSTO = ?", ct, societe, type);
        return await rd.ReadAsync(ct) ? rd.Texte(0) : "";
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, IEnumerable<object?> valeurs) =>
        OutilsStock.Commande(cnx, tx, sql, valeurs);

    private static Task<DbDataReader> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        OutilsStock.LireAsync(cnx, tx, sql, ct, valeurs);
}
