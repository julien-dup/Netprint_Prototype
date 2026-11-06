using System.Collections.Concurrent;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Ligne « virtuelle » d'une table (lot S5a) : une table dérivée d'une ligne, avec toutes les colonnes de la table (même
// nom, même type), à blanc ou à zéro sauf celles fournies. Elle remplace la table dans les requêtes de chargement
// existantes (« FROM bib.D5000F a » → « FROM (SELECT …) a ») : un devis ou un élément qui n'existe pas encore en base se
// charge ainsi par le même code que les autres, jointures comprises (fiche client, catégorie, représentant…).
// =====================================================================
internal static class LigneVirtuelleDb2
{
    private sealed record Colonne(string Nom, string Type, string Defaut);

    private static readonly ConcurrentDictionary<string, IReadOnlyList<Colonne>> cache = new();

    // (SQL de la table dérivée, valeurs de ses marqueurs, dans l'ordre)
    public static (string Sql, object?[] Valeurs) Sql(OdbcConnection cnx, string bib, string table, IReadOnlyDictionary<string, object> valeurs)
    {
        var liste = new List<object?>();
        var colonnes = Colonnes(cnx, bib, table).Select(c =>
        {
            if (!valeurs.TryGetValue(c.Nom, out var v)) return $"{c.Defaut} AS {c.Nom}";
            liste.Add(v is string s && s == "" ? " " : v);
            return $"CAST(? AS {c.Type}) AS {c.Nom}";
        });
        return ($"(SELECT {string.Join(", ", colonnes)} FROM SYSIBM.SYSDUMMY1)", liste.ToArray());
    }

    private static IReadOnlyList<Colonne> Colonnes(OdbcConnection cnx, string bib, string table)
    {
        var cle = $"{bib}.{table}".ToUpperInvariant();
        if (cache.TryGetValue(cle, out var connues)) return connues;
        var liste = new List<Colonne>();
        using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COLUMN_NAME, DATA_TYPE, LENGTH, COALESCE(NUMERIC_SCALE, 0) FROM QSYS2.SYSCOLUMNS
                WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ?
                ORDER BY ORDINAL_POSITION
                """;
            cmd.Parameters.Valeur(bib.ToUpperInvariant());
            cmd.Parameters.Valeur(table.ToUpperInvariant());
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                var nom = rd.Texte(0).ToUpperInvariant();
                var type = rd.Texte(1).ToUpperInvariant();
                var sql = type switch
                {
                    "DECIMAL" or "NUMERIC" => $"{type}({rd.Entier(2)}, {rd.Entier(3)})",
                    "CHAR" or "VARCHAR" or "GRAPHIC" or "VARGRAPHIC" => $"{type}({rd.Entier(2)})",
                    _ => type,
                };
                var defaut = type switch
                {
                    "CHAR" or "VARCHAR" or "GRAPHIC" or "VARGRAPHIC" => $"CAST(' ' AS {sql})",
                    "DATE" => "CURRENT DATE",
                    "TIME" => "CURRENT TIME",
                    "TIMESTAMP" => "CURRENT TIMESTAMP",
                    _ => $"CAST(0 AS {sql})",
                };
                liste.Add(new Colonne(nom, sql, defaut));
            }
        }
        if (liste.Count == 0) throw new InvalidOperationException($"Table {cle} introuvable dans QSYS2.SYSCOLUMNS.");
        cache[cle] = liste;
        return liste;
    }
}
