using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Offres de prix (OFR200, format DOCX) : lecture. Lot O1.
// Le devis (D5000F) donne le représentant (restriction), l'enseigne de l'hypothèse 1 (fond de page de l'offre,
// comme Offre.exe) et le tiers, dont le mot directeur nomme le PDF.
// =====================================================================
internal sealed partial class OffresDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<OffreDevisBrut?> LireDevisAsync(int societe, int numero, int version, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT d.DEREPR, d.DEOPT4, COALESCE(c.CMODIR, p.DMODIR, ''), COALESCE(c.CDOP10, '')
            FROM {b}.D5000F d
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI AND d.RCLI <> 0
            LEFT OUTER JOIN {b}.AX00F p ON p.RSOC = d.RSOC AND p.RPROSP = d.RPROSP AND d.RPROSP <> 0
            WHERE d.RSOC = ? AND d.RDEV = ? AND d.RVERS = ?
            ORDER BY CASE WHEN d.RHYPO = 1 THEN 0 ELSE 1 END, d.RCOUT, d.RHYPO
            FETCH FIRST 1 ROW ONLY
            """, societe, numero, version);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? new OffreDevisBrut(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3)) : null;
    }

    public async Task<List<OffreBrute>> ListerAsync(int societe, int numero, int version, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT OFLANG, OFORIG, OFDMOD, OFPMOD FROM {Bib}.OFR200 WHERE RSOC = ? AND RDEV = ? AND RVERS = ? ORDER BY OFLANG
            """, societe, numero, version);
        var offres = new List<OffreBrute>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            offres.Add(new OffreBrute(rd.GetString(0), rd.Texte(1), rd.GetDateTime(2), rd.Texte(3)));
        return offres;
    }

    // Lecture du .docx sans colonne binaire : avec le pilote IBM i Access de la VM de recette, toute colonne BLOB ou
    // VARBINARY lève OverflowException (OdbcDataReader.GetSqlType : longueur de colonne SQLLEN hors des 32 bits). On lit
    // donc la longueur, puis des morceaux en hexadécimal (colonne de caractères : 16 000 octets = 32 000 caractères).
    private const int MorceauDocx = 16000;

    public async Task<byte[]?> LireDocxAsync(int societe, int numero, int version, string langue, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await LireFichierAsync(cnx, "OFR200", "OFFICH", "RSOC = ? AND RDEV = ? AND RVERS = ? AND OFLANG = ?", ct,
            societe, numero, version, langue);
    }

    // Offre créée ou remplacée (lot O3). Une offre remplacée garde sa date et son profil de création.
    public async Task EnregistrerAsync(int societe, int numero, int version, string langue, byte[] docx, string empreinte,
        string origine, string profil, CancellationToken ct)
    {
        const string cle = "RSOC = ? AND RDEV = ? AND RVERS = ? AND OFLANG = ?";
        await using var cnx = await OuvrirAsync(ct);
        await using var cmdExiste = Commande(cnx, $"SELECT COUNT(*) FROM {Bib}.OFR200 WHERE {cle}", societe, numero, version, langue);
        var existe = Convert.ToInt32(await cmdExiste.ExecuteScalarAsync(ct)) > 0;
        await using var cmd = cnx.CreateCommand();
        if (existe)
        {
            cmd.CommandText = $"""
                UPDATE {Bib}.OFR200 SET OFFICH = ?, OFEMPR = ?, OFORIG = ?, OFDMOD = CURRENT TIMESTAMP, OFPMOD = ? WHERE {cle}
                """;
            cmd.Parameters.Binaire(docx);
            foreach (var v in new object[] { empreinte, origine, profil, societe, numero, version, langue }) cmd.Parameters.Valeur(v);
        }
        else
        {
            cmd.CommandText = $"""
                INSERT INTO {Bib}.OFR200 (RSOC, RDEV, RVERS, OFLANG, OFFICH, OFEMPR, OFORIG, OFPCRE, OFPMOD)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
                """;
            foreach (var v in new object[] { societe, numero, version, langue }) cmd.Parameters.Valeur(v);
            cmd.Parameters.Binaire(docx);
            foreach (var v in new object[] { empreinte, origine, profil, profil }) cmd.Parameters.Valeur(v);
        }
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Fichier d'une colonne BLOB, lu par morceaux en hexadécimal (voir MorceauDocx) ; null si la ligne n'existe pas
    internal async Task<byte[]?> LireFichierAsync(OdbcConnection cnx, string table, string colonne, string cle,
        CancellationToken ct, params object?[] valeurs)
    {
        await using var cmdTaille = Commande(cnx, $"SELECT LENGTH({colonne}) FROM {Bib}.{table} WHERE {cle}", valeurs);
        var brute = await cmdTaille.ExecuteScalarAsync(ct);
        if (brute is null or DBNull) return null;
        var taille = Convert.ToInt32(brute);
        var contenu = new byte[taille];
        for (var position = 0; position < taille;)
        {
            var longueur = Math.Min(MorceauDocx, taille - position);
            await using var cmd = Commande(cnx, $"""
                SELECT HEX(CAST(SUBSTR({colonne}, {position + 1}, {longueur}) AS VARBINARY({MorceauDocx})))
                FROM {Bib}.{table} WHERE {cle}
                """, valeurs);
            if (await cmd.ExecuteScalarAsync(ct) is not string hexa || hexa.Trim().Length != longueur * 2)
                throw new InvalidOperationException($"Lecture du fichier {table}.{colonne} incomplète (position {position}, {longueur} octets attendus).");
            var morceau = Convert.FromHexString(hexa.Trim());
            morceau.CopyTo(contenu, position);
            position += longueur;
        }
        return contenu;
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
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}

// Langue : AA0003.CDOP10 du client (blanc français, 1 anglais) ; blanc pour un prospect
internal sealed record OffreDevisBrut(int Representant, string Enseigne, string MotDirecteur, string Langue);

// Langue brute : ' ' français, '1' anglais (OFR200.OFLANG, ex-OFFRE.TOLANG)
internal sealed record OffreBrute(string Langue, string Origine, DateTime ModifieeLe, string ModifieePar);
