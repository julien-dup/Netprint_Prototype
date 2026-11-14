using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Stock;

// =====================================================================
// Quantité réservée d'une position de stock (AK00F.PRQRES), calcul natif de STOCK03 (lot P6a ; remplace l'appel du programme
// IBM i). Fiche : D:\docs\Netprint\Mouvements de stock\fiches\STOCK03-STOCK04.md (R2, R8 à R11) ; source STOCK03 l. 80-237.
//   - réservé = Σ (réservé − sorti) des lignes de réservation AJ002 non soldées (RDSOLD ≠ S : sélection du logique AJ002L4) de
//     la position (type de stock, dépôt, référence, indice) dont le réservé dépasse le sorti ;
//   - négoce et produit fini (AG00F.TSPOUM C ou N) : + Σ (commandé − livré) des lignes NEG100 non soldées de l'article (lues
//     par article et indice, tous dépôts), et le calcul se fait toujours sur le dépôt principal (STO005.PSDEPP) ; position
//     absente d'un article géré en stock (SPF010.ASTK = O) : créée à zéro (période du type de stock AG00F.TSAA / TSMM) ;
//   - papier valorisé par lot (TSPOUM P, TSMETH 2) demandé sur le dépôt de production (PSDEPF) : calcul sur le dépôt principal ;
//   - sorte / sous-sorte et famille / sous-famille de la position reprises, par paire, de la dernière ligne de réservation non
//     soldée si elles sont vides (STOCK03 reprend celles de la dernière ligne lue dans AJ002L4) ;
//   - société sans paramètres de stock (STO005) : dépôt demandé gardé (STOCK03 prenait le dépôt 0).
// Écrit dans la transaction de l'appelant (AK00F journalisée). Le programme RPG et STOREVNAV calculent la même formule :
// l'écriture est idempotente.
// =====================================================================
public sealed record PositionStock(string TypeStock, int Depot, string Reference, string Indice);

public static class ReserveStock
{
    // Position réellement recalculée (dépôt principal pour le négoce, le produit fini et le papier par lot au dépôt de production)
    // et nature du type de stock
    private sealed record Cible(PositionStock Position, string Nature);

    private static async Task<Cible> CibleAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, PositionStock p, CancellationToken ct)
    {
        int principal = p.Depot, production = -1;
        string nature = "", methode = "";
        await using (var rd = await LireAsync(cnx, tx, $"""
            SELECT (SELECT s.PSDEPP FROM {b}.STO005 s WHERE s.RSOC = ?), (SELECT s.PSDEPF FROM {b}.STO005 s WHERE s.RSOC = ?),
                   (SELECT t.TSPOUM FROM {b}.AG00F t WHERE t.RSOC = ? AND t.TSTSTO = ?), (SELECT t.TSMETH FROM {b}.AG00F t WHERE t.RSOC = ? AND t.TSTSTO = ?)
            FROM SYSIBM.SYSDUMMY1
            """, ct, societe, societe, societe, p.TypeStock, societe, p.TypeStock))
            if (await rd.ReadAsync(ct))
            {
                if (!rd.IsDBNull(0)) (principal, production) = (rd.Entier(0), rd.Entier(1));
                (nature, methode) = (rd.Texte(2), rd.Texte(3));
            }
        var depot = nature is "C" or "N" || nature == "P" && methode == "2" && p.Depot == production ? principal : p.Depot;
        return new Cible(p with { Depot = depot }, nature);
    }

    // Position où le réservé est porté (dépôt principal pour le négoce, le produit fini, le papier par lot au dépôt de production)
    public static async Task<PositionStock> PositionCibleAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, PositionStock position,
        CancellationToken ct) => (await CibleAsync(cnx, tx, b, societe, position, ct)).Position;

    // Réservé calculé (sans écrire) ; null si la position n'existe pas
    public static async Task<decimal?> CalculerAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, PositionStock position,
        CancellationToken ct)
    {
        var c = await CibleAsync(cnx, tx, b, societe, position, ct);
        await using var rd = await LireAsync(cnx, tx, $"""
            SELECT {Formule(b, c.Nature)} FROM {b}.AK00F k
            WHERE k.RSOC = ? AND k.PRTSTO = ? AND k.PRDEP = ? AND k.PRREF = ? AND k.PRIND = ?
            """, ct, [.. Parametres(societe, c), societe, c.Position.TypeStock, c.Position.Depot, c.Position.Reference, c.Position.Indice]);
        return await rd.ReadAsync(ct) ? rd.Nombre(0) : null;
    }

    // Recalcul et écriture de PRQRES (et des caractéristiques vides) ; position créée pour un article de négoce géré en stock
    public static async Task RecalculerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, PositionStock position, CancellationToken ct)
    {
        var c = await CibleAsync(cnx, tx, b, societe, position, ct);
        var p = c.Position;
        if (c.Nature is "C" or "N") await CreerPositionNegoceAsync(cnx, tx, b, societe, p, ct);
        await using (var cmd = Commande(cnx, tx, $"""
            UPDATE {b}.AK00F k SET PRQRES = {Formule(b, c.Nature)}
            WHERE k.RSOC = ? AND k.PRTSTO = ? AND k.PRDEP = ? AND k.PRREF = ? AND k.PRIND = ?
            """, [.. Parametres(societe, c), .. Cle(societe, p)]))
            await cmd.ExecuteNonQueryAsync(ct);

        // Caractéristiques vides : reprises par paire de la dernière ligne non soldée de la position
        string sorte = "", sousSorte = "", famille = "", sousFamille = "";
        var trouvee = false;
        await using (var rd = await LireAsync(cnx, tx, $"""
            SELECT r.RDSORT, r.RDSSOR, r.RDFAM, r.RDSFAM FROM {b}.AJ002 r
            WHERE r.RSOC = ? AND r.RDTSTO = ? AND r.RDDEP = ? AND r.RDREF = ? AND r.RDIND = ? AND r.RDSOLD <> 'S'
            ORDER BY r.RDRES DESC, r.RDLIG DESC FETCH FIRST 1 ROW ONLY
            """, ct, Cle(societe, p)))
            if (await rd.ReadAsync(ct)) (trouvee, sorte, sousSorte, famille, sousFamille) = (true, rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3));
        if (!trouvee) return;
        await using (var cmd = Commande(cnx, tx, $"""
            UPDATE {b}.AK00F k SET
                PRSORT = CASE WHEN k.PRSORT = ' ' THEN ? ELSE k.PRSORT END, PRSSOR = CASE WHEN k.PRSORT = ' ' THEN ? ELSE k.PRSSOR END,
                PRFAM = CASE WHEN k.PRFAM = ' ' THEN ? ELSE k.PRFAM END, PRSFAM = CASE WHEN k.PRFAM = ' ' THEN ? ELSE k.PRSFAM END
            WHERE k.RSOC = ? AND k.PRTSTO = ? AND k.PRDEP = ? AND k.PRREF = ? AND k.PRIND = ? AND (k.PRSORT = ' ' OR k.PRFAM = ' ')
            """, [Blanc(sorte), Blanc(sousSorte), Blanc(famille), Blanc(sousFamille), .. Cle(societe, p)]))
            await cmd.ExecuteNonQueryAsync(ct);
    }

    private static object?[] Cle(int societe, PositionStock p) => [societe, p.TypeStock, p.Depot, p.Reference, p.Indice];

    private static object Blanc(string v) => v == "" ? " " : v;

    // Lignes AJ002 de la position k (clé de AJ002L4)
    private const string LignesReservation = "r.RSOC = k.RSOC AND r.RDTSTO = k.PRTSTO AND r.RDDEP = k.PRDEP AND r.RDREF = k.PRREF AND r.RDIND = k.PRIND";

    // Réservé de la position k : réservations, plus les lignes de négoce pour C et N
    private static string Formule(string b, string nature) => $"""
        (SELECT COALESCE(SUM(r.RDQRES - r.RDQSOR), 0) FROM {b}.AJ002 r WHERE {LignesReservation} AND r.RDSOLD <> 'S' AND r.RDQRES > r.RDQSOR)
        {(nature is "C" or "N" ? $"+ (SELECT COALESCE(SUM(n.DNQTEC - n.DNQTEL), 0) FROM {b}.NEG100 n WHERE n.RSOC = ? AND n.DNART = ? AND n.DNIND = ? AND n.DNSOLD <> 'O' AND n.DNQTEC > n.DNQTEL)" : "")}
        """;

    private static object?[] Parametres(int societe, Cible c) =>
        c.Nature is "C" or "N" ? [societe, c.Position.Reference, c.Position.Indice] : [];

    // R11 : position d'un article de négoce géré en stock créée à zéro, période du type de stock ; créée au même moment par un autre
    // recalcul (clé en double, SQL0803) : rien à faire
    private static async Task CreerPositionNegoceAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, PositionStock p, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, $"""
            INSERT INTO {b}.AK00F (RSOC, PRTSTO, PRDEP, PRREF, PRIND, PRFAM, PRSFAM, PRGRAM, PRLARG, PRHAUT, PRPERI)
            SELECT s.RSOC, CAST(? AS CHAR(2)), CAST(? AS NUMERIC(3, 0)), s.AARTIC, s.AINDIC, s.AFAM, s.ASFAM, 0, 0, 0,
                   COALESCE((SELECT t.TSAA * 100 + t.TSMM FROM {b}.AG00F t WHERE t.RSOC = s.RSOC AND t.TSTSTO = ?), 0)
            FROM {b}.SPF010 s
            WHERE s.RSOC = ? AND s.AARTIC = ? AND s.AINDIC = ? AND s.ASTK = 'O'
              AND NOT EXISTS (SELECT 1 FROM {b}.AK00F k WHERE k.RSOC = s.RSOC AND k.PRTSTO = ? AND k.PRDEP = ? AND k.PRREF = s.AARTIC AND k.PRIND = s.AINDIC)
            """, [p.TypeStock, p.Depot, p.TypeStock, societe, p.Reference, p.Indice, p.TypeStock, p.Depot]);
        try
        {
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (OdbcException ex) when (ex.Message.Contains("SQL0803"))
        {
        }
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, IEnumerable<object?> valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }

    // Le lecteur garde la commande ouverte jusqu'à sa fermeture (même usage que Db2Production.Lire)
    private static async Task<DbDataReader> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        await Commande(cnx, tx, sql, valeurs).ExecuteReaderAsync(ct);
}
