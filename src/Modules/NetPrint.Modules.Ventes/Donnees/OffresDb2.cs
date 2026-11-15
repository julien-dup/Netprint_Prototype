using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Offres de prix (OFR200, format DOCX) : lecture. Lot O1.
// Le devis (D5000F) donne le représentant (restriction), l'enseigne de l'hypothèse 1 (fond de page de l'offre,
// comme Offre.exe) et le tiers, dont le mot directeur nomme le PDF.
// =====================================================================
internal sealed class OffresDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<OffreDevisBrut?> LireDevisAsync(int societe, int numero, int version, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT d.DEREPR, d.DEOPT4, COALESCE(c.CMODIR, p.DMODIR, '')
            FROM {b}.D5000F d
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI AND d.RCLI <> 0
            LEFT OUTER JOIN {b}.AX00F p ON p.RSOC = d.RSOC AND p.RPROSP = d.RPROSP AND d.RPROSP <> 0
            WHERE d.RSOC = ? AND d.RDEV = ? AND d.RVERS = ?
            ORDER BY CASE WHEN d.RHYPO = 1 THEN 0 ELSE 1 END, d.RCOUT, d.RHYPO
            FETCH FIRST 1 ROW ONLY
            """, societe, numero, version);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? new OffreDevisBrut(rd.Entier(0), rd.Texte(1), rd.Texte(2)) : null;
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

    public async Task<byte[]?> LireDocxAsync(int societe, int numero, int version, string langue, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT OFFICH FROM {Bib}.OFR200 WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND OFLANG = ?
            """, societe, numero, version, langue);
        return await cmd.ExecuteScalarAsync(ct) as byte[];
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

internal sealed record OffreDevisBrut(int Representant, string Enseigne, string MotDirecteur);

// Langue brute : ' ' français, '1' anglais (OFR200.OFLANG, ex-OFFRE.TOLANG)
internal sealed record OffreBrute(string Langue, string Origine, DateTime ModifieeLe, string ModifieePar);
