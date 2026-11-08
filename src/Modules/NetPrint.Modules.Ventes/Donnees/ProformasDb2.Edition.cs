using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Données de l'impression d'une proforma (ETAT_Proforma2, R15) : langue du tiers (AA0003.CDOP10, sinon AX00F.DLANG : une proforma
// d'un prospect devenu client prend le client), libellés PRT008 du programme « PROFORMA » (ligne de langue blanche = français),
// libellés d'unité AA00083 'UV' et de règlement AA00081 'RG' suffixés du code langue (« LM1 » = Thousand), type de port PRT009
// (liste 31), références CEE du tiers et de la société, référence imprimée des lignes (SPF022 du client, sinon SPF010.ARFIMP),
// comme l'ARC (ArcCommandeDb2).
// =====================================================================
internal sealed partial class ProformasDb2
{
    // Lignes : n° de ligne → référence imprimée et libellé de l'unité
    public sealed record DonneesEdition(string Langue, IReadOnlyList<string> Traductions, IReadOnlyDictionary<int, (string Reference, string Unite)> Lignes,
        string ModeReglement, string TypePort, string CeeTiers, string CeeSociete);

    public async Task<DonneesEdition> DonneesEditionAsync(int societe, int numero, CleTiers tiers, string mode, string typePort, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        async Task<List<T>> Lire<T>(string sql, Func<System.Data.Common.DbDataReader, T> ligne, params object?[] valeurs)
        {
            await using var cmd = Commande(cnx, sql, valeurs);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            return liste;
        }

        var client = tiers.CompteClient != 0;
        var (langue, cee) = (await Lire(client
                ? $"SELECT CDOP10, CRFEXP FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?"
                : $"SELECT DLANG, DRFEXP FROM {b}.AX00F WHERE RSOC = ? AND RPROSP = ?",
            rd => (rd.Texte(0), rd.Texte(1)), client ? [societe, tiers.CompteGeneral, tiers.CompteClient] : [societe, tiers.Prospect]))
            .FirstOrDefault(("", ""));
        var code = langue == "" ? " " : langue;
        var colonnes = string.Join(", ", Enumerable.Range(1, 25).Select(i => $"TRADUC{i}"));
        var traductions = (await Lire($"SELECT {colonnes} FROM {b}.PRT008 WHERE MLANGUE = ? AND MPGM = 'PROFORMA'",
            rd => Enumerable.Range(0, 25).Select(rd.Texte).ToList(), code)).FirstOrDefault() ?? [];

        // Lignes : référence imprimée (client, sinon article) et libellé de l'unité (langue, sinon français, sinon le code)
        var lignes = (await Lire($"""
            SELECT l.DNNLIG,
                   COALESCE(NULLIF((SELECT MIN(r.ARREF) FROM {b}.SPF022 r WHERE r.RSOC = l.RSOC AND r.AARTIC = l.DNART AND r.AINDIC = l.DNIND
                                    AND r.ARGEN = CAST(? AS DECIMAL(6, 0)) AND r.ARCLI = CAST(? AS DECIMAL(7, 0)) AND r.ARREF <> ' '), ''),
                            s.ARFIMP, ''),
                   COALESCE(NULLIF(ul.TLIB1, ' '), NULLIF(u.TLIB1, ' '), l.DNUV)
            FROM {b}.PRO200D l
            LEFT OUTER JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.DNART AND s.AINDIC = l.DNIND
            LEFT OUTER JOIN {b}.AA00083 u ON u.RSOC = l.RSOC AND u.RTABLE = 'UV' AND u.RARG = l.DNUV
            LEFT OUTER JOIN {b}.AA00083 ul ON ul.RSOC = l.RSOC AND ul.RTABLE = 'UV' AND ul.RARG = TRIM(l.DNUV) || CAST(? AS CHAR(1))
                AND CAST(? AS CHAR(1)) <> ' '
            WHERE l.RSOC = ? AND l.RPROFO = ?
            """, rd => (rd.Entier(0), rd.Texte(1), rd.Texte(2)), tiers.CompteGeneral, tiers.CompteClient, code, code, societe, numero))
            .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => (g.First().Item2, g.First().Item3));

        var libelleMode = (await Lire($"""
            SELECT COALESCE(NULLIF((SELECT MIN(t.TLIB1) FROM {b}.AA00081 t WHERE t.RSOC = ? AND t.RTABLE = 'RG' AND t.RARG = TRIM(CAST(? AS VARCHAR(10))) || CAST(? AS CHAR(1))
                                    AND CAST(? AS CHAR(1)) <> ' '), ' '),
                            (SELECT MIN(t.TLIB1) FROM {b}.AA00081 t WHERE t.RSOC = ? AND t.RTABLE = 'RG' AND t.RARG = ?), '')
            FROM SYSIBM.SYSDUMMY1
            """, rd => rd.Texte(0), societe, mode, code, code, societe, mode)).FirstOrDefault() is { Length: > 0 } lm ? lm : mode;

        var port = langue == "" || typePort == "" ? "" : (await Lire($"SELECT Y2CNTX FROM {b}.PRT009 WHERE LLANGUE = ? AND Y2LSNO = 31 AND Y2EXVL = ?",
            rd => rd.Texte(0), langue, typePort)).FirstOrDefault() ?? "";
        var ceeSociete = (await Lire($"SELECT SRFEXP FROM {b}.AA0007 WHERE RSOC = ?", rd => rd.Texte(0), societe)).FirstOrDefault() ?? "";
        return new(langue, traductions, lignes, libelleMode, port, cee, ceeSociete);
    }
}
