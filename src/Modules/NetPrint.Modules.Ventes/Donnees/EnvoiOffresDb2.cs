using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Envoi des offres (lot O4) : le tiers d'un devis, les offres d'un tiers sur une période (Envoioffres) et le nom
// réduit de la société (AA0007.SNOMC, objet de l'e-mail groupé).
// =====================================================================
internal sealed class EnvoiOffresDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Tiers et libellés d'un devis ; null si le devis n'existe pas
    public async Task<TiersOffreBrut?> LireTiersAsync(int societe, int numero, int version, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT d.RGEN, d.RCLI, d.RPROSP, COALESCE(c.CNOM, p.DRS, ''), COALESCE(c.CMODIR, p.DMODIR, ''),
                   d.DEDES1, d.DEDES2, d.DEDATA, d.DEDATM, d.DEDATJ, d.DETAG
            FROM {b}.D5000F d
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI AND d.RCLI <> 0
            LEFT OUTER JOIN {b}.AX00F p ON p.RSOC = d.RSOC AND p.RPROSP = d.RPROSP AND d.RPROSP <> 0
            WHERE d.RSOC = ? AND d.RDEV = ? AND d.RVERS = ?
            ORDER BY CASE WHEN d.RCOUT = 'C' THEN 0 ELSE 1 END, d.RHYPO
            FETCH FIRST 1 ROW ONLY
            """, societe, numero, version);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return new TiersOffreBrut(rd.Entier(0), rd.Entier(1), rd.Entier(2), rd.Texte(3), rd.Texte(4),
            $"{rd.Texte(5)} {rd.Texte(6)}".Trim(), BaseDb2.Date(rd.Entier(7), rd.Entier(8), rd.Entier(9)), rd.Texte(10) == "*");
    }

    // Offres d'un client ou d'un prospect sur une période de date de devis, devis en commande exclus (DETAG = '*')
    public async Task<List<OffreAEnvoyer>> RechercherAsync(int societe, CriteresEnvoiOffres criteres, CancellationToken ct)
    {
        var b = Bib;
        var prospect = criteres.Prospect > 0;
        object?[] valeurs = prospect
            ? [societe, criteres.Prospect, Jour(criteres.Du, 0), Jour(criteres.Au, 99999999)]
            : [societe, criteres.CompteGeneral, criteres.CompteClient, Jour(criteres.Du, 0), Jour(criteres.Au, 99999999)];
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT DISTINCT d.RDEV, d.RVERS, o.OFLANG, d.DEDATA, d.DEDATM, d.DEDATJ, d.DEDES1, d.DEDES2,
                   COALESCE(c.CNOM, p.DRS, '')
            FROM {b}.OFR200 o
            JOIN {b}.D5000F d ON d.RSOC = o.RSOC AND d.RDEV = o.RDEV AND d.RVERS = o.RVERS
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI AND d.RCLI <> 0
            LEFT OUTER JOIN {b}.AX00F p ON p.RSOC = d.RSOC AND p.RPROSP = d.RPROSP AND d.RPROSP <> 0
            WHERE o.RSOC = ? AND d.DETAG <> '*'
              AND {(prospect ? "d.RPROSP = ? AND d.RCLI = 0" : "d.RGEN = ? AND d.RCLI = ?")}
              AND d.DEDATA * 10000 + d.DEDATM * 100 + d.DEDATJ BETWEEN ? AND ?
            ORDER BY d.RDEV DESC, d.RVERS DESC
            """, valeurs);
        var offres = new List<OffreAEnvoyer>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            offres.Add(new OffreAEnvoyer(rd.Entier(0), rd.Entier(1), rd.Texte(2).Trim() == "1" ? "en" : "fr",
                BaseDb2.Date(rd.Entier(3), rd.Entier(4), rd.Entier(5)), $"{rd.Texte(6)} {rd.Texte(7)}".Trim(), rd.Texte(8)));
        return offres;
    }

    // Nom réduit de la société (objet de l'e-mail groupé et signature, comme Envoioffres)
    public async Task<string> LireNomReduitAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT SNOMC FROM {Bib}.AA0007 WHERE RSOC = ?", societe);
        return await cmd.ExecuteScalarAsync(ct) is string valeur ? valeur.Trim() : "";
    }

    private static int Jour(DateOnly? date, int defaut) => date is { } d ? BaseDb2.AAAAMMJJ(d) : defaut;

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

// EnCommande : devis passé en commande (D5000F.DETAG = '*')
internal sealed record TiersOffreBrut(int CompteGeneral, int CompteClient, int Prospect, string RaisonSociale, string MotDirecteur,
    string Designation, DateOnly? DateDevis, bool EnCommande);
