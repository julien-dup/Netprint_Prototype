using System.Collections.Concurrent;
using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Colonnes des tables du détail d'un dossier (catalogue QSYS2.SYSCOLUMNS, lu une fois par bibliothèque et par table) et
// insertion d'une ligne dont seules certaines colonnes sont données (les autres à 0 ou à blanc, comme un enregistrement RPG
// initialisé). Tables du détail : colonnes CHAR et NUMERIC / DECIMAL seulement, sans colonne générée ; une autre colonne est
// refusée plutôt que mal écrite.
// =====================================================================
internal static class TablesDb2
{
    private static readonly ConcurrentDictionary<(string, string), Dictionary<string, string>> Catalogue = new();

    // Colonnes dans l'ordre, avec leur type SQL (« CHAR(3) », « NUMERIC(5, 0) »). strict : tables du détail (recopiées ou
    // insérées colonne par colonne) ; sinon (en-tête AB001, dont toutes les colonnes ont une valeur par défaut) types seulement,
    // pour typer les valeurs passées en paramètre
    public static async Task<Dictionary<string, string>> ColonnesAsync(OdbcConnection cnx, OdbcTransaction tx, string b, string table,
        CancellationToken ct, bool strict = true)
    {
        var bibliotheque = b.Trim().ToUpperInvariant();
        if (Catalogue.TryGetValue((bibliotheque, table), out var connues)) return connues;
        var colonnes = new Dictionary<string, string>();
        await using (DbDataReader rd = await Db2Production.Lire(cnx, tx, """
            SELECT COLUMN_NAME, DATA_TYPE, LENGTH, COALESCE(NUMERIC_SCALE, 0), IS_IDENTITY, HAS_DEFAULT FROM QSYS2.SYSCOLUMNS
            WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ? ORDER BY ORDINAL_POSITION
            """, ct, bibliotheque, table))
            while (await rd.ReadAsync(ct))
            {
                var type = rd.Texte(1);
                if (strict && (type is not ("CHAR" or "NUMERIC" or "DECIMAL") || rd.Texte(4) == "YES" || rd.Texte(5) is not ("N" or "Y")))
                    throw new InvalidOperationException($"{bibliotheque}.{table}.{rd.Texte(0)} : colonne {type} non prévue par la recopie du détail.");
                colonnes[rd.Texte(0)] = type is "NUMERIC" or "DECIMAL" ? $"{type}({rd.Entier(2)}, {rd.Entier(3)})"
                    : type is "CHAR" or "VARCHAR" ? $"{type}({rd.Entier(2)})" : type;
            }
        if (colonnes.Count == 0) throw new InvalidOperationException($"Table {bibliotheque}.{table} introuvable.");
        Catalogue[(bibliotheque, table)] = colonnes;
        return colonnes;
    }

    // Ligne insérée avec les valeurs données ; texte coupé à la longueur de la colonne ; autres colonnes à 0 ou à blanc
    public static async Task InsererAsync(OdbcConnection cnx, OdbcTransaction tx, string b, string table, IReadOnlyDictionary<string, object?> valeurs,
        CancellationToken ct)
    {
        var colonnes = await ColonnesAsync(cnx, tx, b, table, ct);
        foreach (var c in valeurs.Keys)
            if (!colonnes.ContainsKey(c)) throw new InvalidOperationException($"{table}.{c} : colonne inconnue.");
        var parametres = colonnes.Select(c => valeurs.TryGetValue(c.Key, out var v) ? Valeur(v, c.Value) : Defaut(c.Value)).ToList();
        await using var cmd = Db2Production.Commande(cnx, tx,
            $"INSERT INTO {b}.{table} ({string.Join(", ", colonnes.Keys)}) VALUES ({string.Join(", ", colonnes.Keys.Select(_ => "?"))})", [.. parametres]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static string Cast(string type) => $"CAST(? AS {type})";
    internal static bool Numerique(string type) => type.StartsWith("NUMERIC") || type.StartsWith("DECIMAL");
    internal static string DefautSql(string type) => Numerique(type) ? "0" : "' '";
    private static object Defaut(string type) => Numerique(type) ? 0m : " ";

    private static object? Valeur(object? v, string type)
    {
        if (v is null) return Defaut(type);
        if (v is not string s || Numerique(type)) return v;
        var longueur = int.Parse(type[(type.IndexOf('(') + 1)..type.IndexOf(')')]);
        s = s.TrimEnd();
        return s == "" ? " " : s.Length > longueur ? s[..longueur] : s;
    }
}
