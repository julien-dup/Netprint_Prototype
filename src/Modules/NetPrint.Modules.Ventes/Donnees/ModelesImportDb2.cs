using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services.Import;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Modèles d'import de commandes (table NEGIMPM, script db/db2/20261111-1800_NEGIMPM_modeles_import.sql) : remplacent les
// sections [TraitementN] du fichier ImportCde.Ini que chaque poste WinDev gardait pour lui.
// =====================================================================
internal sealed class ModelesImportDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string Colonnes = """
        IMID, IMNOM, RGEN, RCLI, IMTYPE, IMGENL, IMREFA, IMLTIT, IMLDEB, IMPCDE, IMPCA, IMPLAP, IMPLQT, IMCOLS, IMINTD, IMINTP, IMINTU, IMINTR
        """;

    // null : la table n'existe pas encore dans cette bibliothèque
    public async Task<List<ModeleImport>?> ListeAsync(int societe, int compteGeneral, int compteClient, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        if (!await TableExisteAsync(cnx, ct)) return null;
        var modeles = new List<ModeleImport>();
        await using var rd = await Lire(cnx, $"""
            SELECT {Colonnes} FROM {Bib}.NEGIMPM
            WHERE RSOC = ? AND ((RGEN = 0 AND RCLI = 0) OR (RGEN = ? AND RCLI = ?))
            ORDER BY IMNOM
            """, ct, societe, compteGeneral, compteClient);
        while (await rd.ReadAsync(ct)) modeles.Add(LireModele(rd));
        return modeles;
    }

    public async Task<ModeleImport?> LireAsync(int societe, int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"SELECT {Colonnes} FROM {Bib}.NEGIMPM WHERE RSOC = ? AND IMID = ?", ct, societe, id);
        return await rd.ReadAsync(ct) ? LireModele(rd) : null;
    }

    public async Task<bool> NomPrisAsync(int societe, ModeleImport m, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"""
            SELECT 1 FROM {Bib}.NEGIMPM WHERE RSOC = ? AND UPPER(TRIM(IMNOM)) = ? AND RGEN = ? AND RCLI = ? AND IMID <> ? FETCH FIRST 1 ROW ONLY
            """, ct, societe, m.Nom.Trim().ToUpperInvariant(), m.CompteGeneral, m.CompteClient, m.Id);
        return await rd.ReadAsync(ct);
    }

    public async Task<int> EnregistrerAsync(int societe, string profil, ModeleImport m, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        if (!await TableExisteAsync(cnx, ct))
            throw new NetPrint.Socle.RegleMetierException("La table des modèles d'import (NEGIMPM) n'existe pas encore : faites appliquer le script "
                + "db/db2/20261111-1800_NEGIMPM_modeles_import.sql. En attendant, les modèles d'un fichier .ini restent utilisables.");
        object?[] valeurs =
        [
            m.Nom.Trim(), m.CompteGeneral, m.CompteClient, m.Type == TypeImport.Planches ? "2" : "1",
            ModelesImportRegles.CodeGeneration(m.Generation), m.ReferenceImprimee ? "R" : "A", m.LigneTitres, m.PremiereLigne,
            m.PlancheColonneDe, m.PlancheColonneA, m.PlancheLigneAppel, m.PlancheLigneQuantite, ModelesImportRegles.EcrireColonnes(m.Colonnes),
            m.DesignationArticle ? "O" : "N", m.PrixArticle ? "O" : "N", m.UniteArticle ? "O" : "N", m.PrixRevientArticle ? "O" : "N",
            profil.ToUpperInvariant(),
        ];
        if (m.Id > 0)
        {
            await using var cmd = Commande(cnx, $"""
                UPDATE {Bib}.NEGIMPM SET IMNOM = ?, RGEN = ?, RCLI = ?, IMTYPE = ?, IMGENL = ?, IMREFA = ?, IMLTIT = ?, IMLDEB = ?, IMPCDE = ?,
                    IMPCA = ?, IMPLAP = ?, IMPLQT = ?, IMCOLS = ?, IMINTD = ?, IMINTP = ?, IMINTU = ?, IMINTR = ?, IMPROF = ?,
                    IMDTMO = CURRENT TIMESTAMP
                WHERE RSOC = ? AND IMID = ?
                """, [.. valeurs, societe, m.Id]);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
                throw new NetPrint.Socle.RegleMetierException("Ce modèle n'existe plus : il a été supprimé par un autre utilisateur.");
            return m.Id;
        }
        await using (var cmd = Commande(cnx, $"""
            INSERT INTO {Bib}.NEGIMPM (IMNOM, RGEN, RCLI, IMTYPE, IMGENL, IMREFA, IMLTIT, IMLDEB, IMPCDE, IMPCA, IMPLAP, IMPLQT, IMCOLS,
                IMINTD, IMINTP, IMINTU, IMINTR, IMPROF, RSOC)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """, [.. valeurs, societe]))
            await cmd.ExecuteNonQueryAsync(ct);
        await using var rd = await Lire(cnx, "SELECT IDENTITY_VAL_LOCAL() FROM SYSIBM.SYSDUMMY1", ct);
        await rd.ReadAsync(ct);
        return Convert.ToInt32(rd.GetValue(0));
    }

    public async Task<bool> SupprimerAsync(int societe, int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"DELETE FROM {Bib}.NEGIMPM WHERE RSOC = ? AND IMID = ?", societe, id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private static ModeleImport LireModele(DbDataReader rd) => new()
    {
        Id = rd.Entier(0), Nom = rd.Texte(1), CompteGeneral = rd.Entier(2), CompteClient = rd.Entier(3),
        Type = rd.Texte(4) == "2" ? TypeImport.Planches : TypeImport.Detail, Generation = ModelesImportRegles.Generation(rd.Texte(5)),
        ReferenceImprimee = rd.Texte(6) == "R", LigneTitres = rd.Entier(7), PremiereLigne = rd.Entier(8), PlancheColonneDe = rd.Entier(9),
        PlancheColonneA = rd.Entier(10), PlancheLigneAppel = rd.Entier(11), PlancheLigneQuantite = rd.Entier(12),
        Colonnes = ModelesImportRegles.LireColonnes(rd.Texte(13)), DesignationArticle = rd.Texte(14) == "O", PrixArticle = rd.Texte(15) == "O",
        UniteArticle = rd.Texte(16) == "O", PrixRevientArticle = rd.Texte(17) == "O",
    };

    private async Task<bool> TableExisteAsync(OdbcConnection cnx, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT 1 FROM QSYS2.SYSTABLES WHERE TABLE_SCHEMA = ? AND TABLE_NAME = 'NEGIMPM'", ct, Bib);
        return await rd.ReadAsync(ct);
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v is string t && t == "" ? " " : v);
        return cmd;
    }

    private static async Task<DbDataReader> Lire(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs) =>
        await Commande(cnx, sql, valeurs).ExecuteReaderAsync(ct);
}
