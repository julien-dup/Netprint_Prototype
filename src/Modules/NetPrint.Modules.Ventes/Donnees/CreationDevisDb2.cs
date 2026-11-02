using System.Collections.Concurrent;
using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;
using CleDevis = NetPrint.Modules.Ventes.Contrats.CleDevis;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Nouvelle version et copie d'un devis (lot S4b), d'après DEV100 (SPCHVE, SPCHCO / FCHCO, SPSOR).
//
// DEV100 recharge le devis en mémoire puis le réécrit sous la nouvelle clé. Ici, les lignes de chaque table sont
// recopiées par INSERT … SELECT, la liste des colonnes étant lue dans QSYS2.SYSCOLUMNS : aucune colonne n'est perdue,
// même celles que le prototype ne charge pas. Seule l'hypothèse ouverte est recopiée, et devient l'hypothèse 1 ;
// une table sans RHYPO (niveau version) est recopiée pour toute la version.
//
// Nouvelle version (SPCHVE) : n° de version = dernière version + 1 (9 au plus) ; refusée si le devis est en commande
//   (DETAG = '*', DEV100 sauf forçage) ; remis à zéro : DETAG, date du devis (aujourd'hui), PV remis (DEPVR, DEPVRM),
//   date de prix (DEDTPA / M / J) ; DEPROF = profil (création).
// Copie vers le même client ou prospect (SPCHCO, décision de Julien) : n° pris dans AA00082 (table 'ND', 'DT' pour un
//   devis type, comme getnum de AXISRV), version 0, hypothèse 1 ; en plus des remises à zéro de la version, FCHCO
//   efface les honoraires (DENMHO, DETXHO, DEMTHO) et le dossier (DEDOSP, DECLEP). Livraisons (D50001) NON recopiées
//   (DEV100 les reconstruit depuis l'adresse du client : onglet Livraison, lot S3b). Prospect : AX00F.DNBDEV + 1.
//   ÉCARTS : DEV100 reprend le représentant, la monnaie, le contact par défaut et les règles de livraison du type de
//   produit dans les fiches actuelles ; ici, ceux du devis d'origine sont conservés (même client).
// Non recopiés (rattachés au n° de devis, pas à la version) : échec D50006, documents D50008, tags D50010.
//
// Transaction si toutes les tables sont journalisées ; sinon, en cas d'échec, les lignes déjà écrites sous la
// nouvelle clé sont supprimées (la clé vient d'être réservée par l'insertion dans D5000F, faite en premier).
// =====================================================================
internal sealed class CreationDevisDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // D5000F en premier : son insertion réserve la nouvelle clé (clé unique)
    private static readonly string[] Tables =
        ["D5000F", "D50002", "D50003", "D50004", "D50005", "D50007", "D50009",
         "D60001", "D60001P", "D60001R", "D6001C", "D60003", "D60002", "D60004", "D50001"];

    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> colonnes = new();
    private static readonly ConcurrentDictionary<string, string> types = new();     // « BIB.TABLE.COLONNE » → type SQL
    private static bool? journalisees;

    public async Task<CleDevis?> CreerVersionAsync(int societe, CleDevis source, string profil, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        var max = await ScalaireAsync(cnx, null,
            $"SELECT MAX(RVERS) FROM {Bib}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ?", societe, source.TypeCout, source.Numero);
        var version = (max is null or DBNull ? 0 : Convert.ToInt32(max)) + 1;
        if (version > 9) throw new InvalidOperationException("Les 9 versions de ce devis existent déjà.");
        var cible = new CleDevis(source.Numero, version, 1, source.TypeCout);
        await CopierAsync(cnx, societe, source, cible, profil, copie: false, ct);
        return cible;
    }

    public async Task<CleDevis> CopierAsync(int societe, CleDevis source, string profil, int prospect, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        var numero = await NumeroSuivantAsync(cnx, societe, source.TypeCout, ct);
        var cible = new CleDevis(numero, 0, 1, source.TypeCout);
        await CopierAsync(cnx, societe, source, cible, profil, copie: true, ct);
        if (prospect != 0)
            await ExecuterAsync(cnx, null, $"UPDATE {Bib}.AX00F SET DNBDEV = DNBDEV + 1 WHERE RSOC = ? AND RPROSP = ?", ct, societe, prospect);
        return cible;
    }

    // n° suivant de AA00082 (comme getnum « D » : TNUM + 1), réservé par mise à jour conditionnelle (pas de transaction
    // nécessaire) ; un n° déjà présent dans D5000F est sauté.
    private async Task<int> NumeroSuivantAsync(OdbcConnection cnx, int societe, string typeCout, CancellationToken ct)
    {
        var table = typeCout == "T" ? "DT" : "ND";
        for (var essai = 0; essai < 50; essai++)
        {
            var actuel = await ScalaireAsync(cnx, null,
                $"SELECT TNUM FROM {Bib}.AA00082 WHERE RSOC = ? AND RTABLE = ? AND RARG = ' '", societe, table)
                ?? throw new InvalidOperationException($"Numérotation des devis (AA00082, table {table}) absente pour la société {societe}.");
            var n = Convert.ToInt32(actuel);
            if (await ExecuterAsync(cnx, null,
                    $"UPDATE {Bib}.AA00082 SET TNUM = ? WHERE RSOC = ? AND RTABLE = ? AND RARG = ' ' AND TNUM = ?", ct,
                    n + 1, societe, table, n) != 1)
                continue;                               // pris par un autre poste entre-temps
            var existe = await ScalaireAsync(cnx, null,
                $"SELECT 1 FROM {Bib}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? FETCH FIRST 1 ROW ONLY", societe, typeCout, n + 1);
            if (existe is null) return n + 1;
        }
        throw new InvalidOperationException("Impossible d'obtenir un n° de devis libre.");
    }

    private async Task CopierAsync(OdbcConnection cnx, int societe, CleDevis source, CleDevis cible, string profil, bool copie,
        CancellationToken ct)
    {
        var b = Bib;
        if (await ScalaireAsync(cnx, null,
                $"SELECT 1 FROM {b}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?",
                societe, cible.TypeCout, cible.Numero, cible.Version, cible.Hypothese) is not null)
            throw new InvalidOperationException($"Le devis {cible.Libelle} existe déjà.");

        var aujourdhui = DateTime.Today;
        var remises = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DETAG"] = " ", ["DEDATA"] = aujourdhui.Year, ["DEDATM"] = aujourdhui.Month, ["DEDATJ"] = aujourdhui.Day,
            ["DEPVR"] = 0m, ["DEPVRM"] = 0m, ["DEDTPA"] = 0, ["DEDTPM"] = 0, ["DEDTPJ"] = 0,
            ["DEPROF"] = profil.Trim().ToUpperInvariant(),
        };
        if (copie)
        {
            remises["DENMHO"] = " "; remises["DETXHO"] = 0m; remises["DEMTHO"] = 0m;
            remises["DEDOSP"] = 0; remises["DECLEP"] = " ";
        }

        // Colonnes lues AVANT la transaction : une commande sans transaction est refusée par ODBC une fois celle-ci ouverte
        var colonnesTables = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var t in Tables) colonnesTables[t] = await ColonnesAsync(cnx, t, ct);

        var transaction = journalisees ??= await TablesJournaliseesAsync(cnx, ct);
        using var tx = transaction ? cnx.BeginTransaction(IsolationLevel.ReadCommitted) : null;
        var cleReservee = false;
        try
        {
            foreach (var table in Tables)
            {
                if (copie && table == "D50001") continue;     // livraisons : reconstruites à la saisie (S3b)
                var cols = colonnesTables[table];
                if (!cols.Contains("RVERS")) continue;
                var parHypothese = cols.Contains("RHYPO");
                var valeurs = new List<object?>();
                var select = string.Join(", ", cols.Select(c =>
                {
                    switch (c)
                    {
                        case "RDEV": valeurs.Add(cible.Numero); return Marqueur(table, c);
                        case "RVERS": valeurs.Add(cible.Version); return Marqueur(table, c);
                        case "RHYPO": valeurs.Add(cible.Hypothese); return Marqueur(table, c);
                    }
                    if (table == "D5000F" && remises.TryGetValue(c, out var v)) { valeurs.Add(v); return Marqueur(table, c); }
                    return c;
                }));
                valeurs.AddRange([societe, source.TypeCout, source.Numero, source.Version]);
                if (parHypothese) valeurs.Add(source.Hypothese);
                var n = await ExecuterAsync(cnx, tx, $"""
                    INSERT INTO {b}.{table} ({string.Join(", ", cols)})
                    SELECT {select} FROM {b}.{table}
                    WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?{(parHypothese ? " AND RHYPO = ?" : "")}
                    """, ct, [.. valeurs]);
                if (table == "D5000F")
                {
                    if (n != 1) throw new InvalidOperationException($"Le devis {source.Libelle} est introuvable.");
                    cleReservee = true;
                }
            }
            tx?.Commit();
        }
        catch
        {
            if (tx is not null) tx.Rollback();
            else if (cleReservee) await SupprimerAsync(cnx, societe, cible);
            throw;
        }
    }

    // Nettoyage sans transaction : suppression de tout ce qui a été écrit sous la nouvelle clé (D5000F en dernier)
    private async Task SupprimerAsync(OdbcConnection cnx, int societe, CleDevis cle)
    {
        foreach (var table in Enumerable.Reverse(Tables))
        {
            try
            {
                var cols = await ColonnesAsync(cnx, table, CancellationToken.None);
                if (!cols.Contains("RVERS")) continue;
                var parHypothese = cols.Contains("RHYPO");
                object?[] valeurs = parHypothese
                    ? [societe, cle.TypeCout, cle.Numero, cle.Version, cle.Hypothese]
                    : [societe, cle.TypeCout, cle.Numero, cle.Version];
                await ExecuterAsync(cnx, null,
                    $"DELETE FROM {Bib}.{table} WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?{(parHypothese ? " AND RHYPO = ?" : "")}",
                    CancellationToken.None, valeurs);
            }
            catch (OdbcException) { /* on poursuit le nettoyage des autres tables */ }
        }
    }

    // Marqueur typé : DB2 for i refuse un « ? » non typé dans la liste d'un SELECT (SQL0418)
    private string Marqueur(string table, string colonne) =>
        types.TryGetValue($"{Bib}.{table}.{colonne}", out var type) ? $"CAST(? AS {type})" : "?";

    // Colonnes d'une table, dans l'ordre, hors colonnes d'identité (générées par la base)
    private async Task<IReadOnlyList<string>> ColonnesAsync(OdbcConnection cnx, string table, CancellationToken ct)
    {
        var cle = $"{Bib}.{table}";
        if (colonnes.TryGetValue(cle, out var connues)) return connues;
        var liste = new List<string>();
        await using (var cmd = Commande(cnx, null, """
                         SELECT COLUMN_NAME, DATA_TYPE, LENGTH, COALESCE(NUMERIC_SCALE, 0) FROM QSYS2.SYSCOLUMNS
                         WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ? AND IS_IDENTITY = 'NO'
                         ORDER BY ORDINAL_POSITION
                         """, Bib.ToUpperInvariant(), table))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
            {
                var nom = rd.Texte(0).ToUpperInvariant();
                liste.Add(nom);
                var type = rd.Texte(1).ToUpperInvariant();
                types[$"{cle}.{nom}"] = type switch
                {
                    "DECIMAL" or "NUMERIC" => $"{type}({rd.Entier(2)}, {rd.Entier(3)})",
                    "CHAR" or "VARCHAR" or "GRAPHIC" or "VARGRAPHIC" or "BINARY" or "VARBINARY" => $"{type}({rd.Entier(2)})",
                    _ => type,
                };
            }
        if (liste.Count == 0) throw new InvalidOperationException($"Table {cle} introuvable dans QSYS2.SYSCOLUMNS.");
        colonnes[cle] = liste;
        return liste;
    }

    private async Task<bool> TablesJournaliseesAsync(OdbcConnection cnx, CancellationToken ct)
    {
        var parametres = string.Join(", ", Tables.Select(_ => "?"));
        try
        {
            await using var cmd = Commande(cnx, null, $"""
                SELECT COUNT(*) FROM TABLE(QSYS2.OBJECT_STATISTICS(?, '*FILE')) o
                WHERE o.OBJNAME IN ({parametres}) AND o.JOURNALED = 'YES'
                """, [Bib.ToUpperInvariant(), .. Tables]);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == Tables.Length;
        }
        catch (OdbcException)
        {
            return false;   // journalisation inconnue : écriture sans transaction, avec nettoyage en cas d'échec
        }
    }

    private static async Task<object?> ScalaireAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        var v = await cmd.ExecuteScalarAsync();
        return v is DBNull ? null : v;
    }

    private static async Task<int> ExecuterAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
