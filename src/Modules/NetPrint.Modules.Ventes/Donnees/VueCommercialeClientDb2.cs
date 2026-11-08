using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Vue commerciale d'un client, en lecture : encours PRT055F + DOS850F (FEN_Encours), CA FAC070 + AB001 / AA00083 'UV'
// (FEN_CA), dernières commandes AB001, BL EXP009, factures FAC080 (ChargeHistorique), actions commerciales PRT052F
// (ChargeActionsComm, FEN_ActComm). Requêtes paramétrées (le WinDev concaténait).
// =====================================================================
internal sealed class VueCommercialeClientDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<int?> LireRepresentantAsync(int societe, int general, int client, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"SELECT CREPRE FROM {Bib}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", ct, societe, general, client);
        return await rd.ReadAsync(ct) ? rd.Entier(0) : null;
    }

    public async Task<EncoursClient?> LireEncoursAsync(int societe, int general, int client, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"""
            SELECT P.RECCP, P.RECCO, P.REMEC, A.CSFAFC, A.CDECMA, A.CGSFAC
            FROM {b}.PRT055F P JOIN {b}.AA0003 A ON A.RSOC = P.RSOC AND A.RGEN = P.RGEN AND A.RCLI = P.RCLI
            WHERE P.RSOC = ? AND P.RGEN = ? AND P.RCLI = ?
            """, ct, societe, general, client);
        if (!await rd.ReadAsync(ct)) return null;
        var encours = new EncoursClient(rd.Nombre(0), rd.Nombre(1), rd.Nombre(2), rd.Entier(3), rd.Entier(4), rd.Texte(5) == "O", null);
        // Dernier calcul : une seule ligne, la plus récente (RDATE est en JJMMAA : tri par année, mois, jour, puis heure)
        await using var calcul = await Lire(cnx, $"""
            SELECT RDATE, RHEUR FROM {b}.DOS850F WHERE RSOC = ?
            ORDER BY MOD(RDATE, 100) DESC, MOD(RDATE / 100, 100) DESC, RDATE / 10000 DESC, RHEUR DESC FETCH FIRST 1 ROW ONLY
            """, ct, societe);
        return await calcul.ReadAsync(ct) ? encours with { CalculeLe = DateCalcul(calcul.Entier(0), calcul.Entier(1)) } : encours;
    }

    // DOS850F : date JJMMAA et heure HHMMSS du dernier calcul des encours
    internal static DateTime? DateCalcul(int jjmmaa, int hhmmss)
    {
        if (BaseDb2.Date(2000 + jjmmaa % 100, jjmmaa / 100 % 100, jjmmaa / 10000) is not { } d) return null;
        var (h, m, s) = (hhmmss / 10000, hhmmss / 100 % 100, hhmmss % 100);
        return h < 24 && m < 60 && s < 60 ? d.ToDateTime(new TimeOnly(h, m, s)) : d.ToDateTime(TimeOnly.MinValue);
    }

    public async Task<IReadOnlyList<CaMensuel>> LireChiffreAffairesAsync(int societe, int general, int client, int de, int a, CancellationToken ct)
    {
        var b = Bib;
        var mois = new Dictionary<(int, int), (decimal Facture, decimal Commande)>();
        await using var cnx = await OuvrirAsync(ct);
        // Facturé : factures moins avoirs
        await using (var rd = await Lire(cnx, $"""
            SELECT HFDTFA, HFDTFM, SUM(CASE WHEN HFFA = 'A' THEN -HFTTHT ELSE HFTTHT END)
            FROM {b}.FAC070 WHERE RSOC = ? AND HFGEN = ? AND HFCLI = ? AND HFFA IN ('F', 'A') AND HFDTFA BETWEEN ? AND ?
            GROUP BY HFDTFA, HFDTFM
            """, ct, societe, general, client, de, a))
            while (await rd.ReadAsync(ct))
                mois[(rd.Entier(0), rd.Entier(1))] = (rd.Nombre(2), 0m);
        // Commandé : commandes hors OF (CCTYPC ≠ 2, comme FEN_CA)
        await using (var rd = await Lire(cnx, $"""
            SELECT A.CCDATA, A.CCDATM, SUM({MontantCommande})
            FROM {b}.AB001 A JOIN {b}.AA00083 U ON U.RSOC = A.RSOC AND U.RTABLE = 'UV' AND U.RARG = A.CCUNIT
            WHERE A.RSOC = ? AND A.RGEN = ? AND A.RCLI = ? AND A.CCTYPC <> '2' AND A.CCPXVE <> 0 AND A.CCDATA BETWEEN ? AND ?
            GROUP BY A.CCDATA, A.CCDATM
            """, ct, societe, general, client, de, a))
            while (await rd.ReadAsync(ct))
            {
                var cle = (rd.Entier(0), rd.Entier(1));
                mois[cle] = (mois.GetValueOrDefault(cle).Facture, Math.Round(rd.Nombre(2), 2));
            }
        return [.. mois.Where(x => x.Key.Item2 is >= 1 and <= 12).OrderBy(x => x.Key)
            .Select(x => new CaMensuel(x.Key.Item1, x.Key.Item2, x.Value.Facture, x.Value.Commande))];
    }

    // representant : représentant limité, qui ne voit que ses factures (FDREP), comme la consultation des factures
    public async Task<HistoriqueClient> LireHistoriqueAsync(int societe, int general, int client, int? representant, CancellationToken ct)
    {
        var b = Bib;
        var n = HistoriqueClient.Nombre;
        var commandes = new List<CommandeClient>();
        var bl = new List<BlClient>();
        var factures = new List<FactureClient>();
        await using var cnx = await OuvrirAsync(ct);
        // Commandes de négoce et de produit fini (CCTYPC 3, 4), pas les OF ; montant valorisé comme le CA commandé
        await using (var rd = await Lire(cnx, $"""
            SELECT A.RDOSS, A.CCDCLE, A.CCDATA, A.CCDATM, A.CCDATJ, {MontantCommande}, A.CCREFC, A.CCTAGS
            FROM {b}.AB001 A LEFT OUTER JOIN {b}.AA00083 U ON U.RSOC = A.RSOC AND U.RTABLE = 'UV' AND U.RARG = A.CCUNIT
            WHERE A.RSOC = ? AND A.RGEN = ? AND A.RCLI = ? AND A.CCTYPC IN ('3', '4')
            ORDER BY A.CCDATA DESC, A.CCDATM DESC, A.CCDATJ DESC, A.RDOSS DESC FETCH FIRST {n} ROWS ONLY
            """, ct, societe, general, client))
            while (await rd.ReadAsync(ct))
                commandes.Add(new(rd.Entier(0), rd.Texte(1), BaseDb2.Date(rd.Entier(2), rd.Entier(3), rd.Entier(4)), Math.Round(rd.Nombre(5), 2),
                    rd.Texte(6), rd.Texte(7) != ""));
        await using (var rd = await Lire(cnx, $"""
            SELECT HNOBL, HDEXAA, HDEXMM, HDEXJJ, HVILLE FROM {b}.EXP009
            WHERE RSOC = ? AND HGENE = ? AND HCLIE = ?
            ORDER BY HDEXAA DESC, HDEXMM DESC, HDEXJJ DESC, HNOBL DESC FETCH FIRST {n} ROWS ONLY
            """, ct, societe, general, client))
            while (await rd.ReadAsync(ct))
                bl.Add(new(rd.Entier(0), BaseDb2.Date(rd.Entier(1), rd.Entier(2), rd.Entier(3)), rd.Texte(4)));
        // Factures dont le client est le donneur d'ordre, comme le WinDev ; supprimées (FDEDIT 'S') exclues
        var parRepresentant = representant is null ? "" : " AND FDREP = ?";
        await using (var rd = await Lire(cnx, $"""
            SELECT RNFAC, FDANNE, FDMOIS, FDJOUR, FDTYPE, FDMTN FROM {b}.FAC080
            WHERE RSOC = ? AND FDGEND = ? AND FDCLID = ? AND FDEDIT <> 'S'{parRepresentant}
            ORDER BY FDANNE DESC, FDMOIS DESC, FDJOUR DESC, RNFAC DESC FETCH FIRST {n} ROWS ONLY
            """, ct, [societe, general, client, .. representant is { } r ? new object?[] { r } : []]))
            while (await rd.ReadAsync(ct))
                if (BaseDb2.Date(rd.Entier(1), rd.Entier(2), rd.Entier(3)) is { } d)
                {
                    var avoir = rd.Texte(4) == "A";
                    factures.Add(new(rd.Entier(0), d, avoir, avoir ? -rd.Nombre(5) : rd.Nombre(5)));
                }
        return new(commandes, bl, factures);
    }

    // Montant d'une commande AB001 (alias A, unité AA00083 'UV' alias U) : prix × quantité / coefficient de l'unité, prix seul
    // pour « Le tout » (TNUM 999999999), une unité inconnue ou un coefficient nul (que le WinDev divisait)
    private const string MontantCommande =
        "CASE WHEN COALESCE(U.TNUM, 0) IN (0, 999999999) THEN DOUBLE(A.CCPXVE) ELSE DOUBLE(A.CCPXVE) * A.CCQTEC / U.TNUM END";

    public async Task<ResultatRecherche<ActionCommerciale>> LireActionsAsync(int societe, int general, int client, CancellationToken ct)
    {
        var b = Bib;
        var liste = new List<ActionCommerciale>();
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"""
            SELECT A.CHLIG, A.CREP, COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = A.RSOC AND R.RREPR = A.CREP AND R.ITAG <> '*'), ''),
                   A.CHDEV, A.CHVERS, A.CHTYPE, A.CHNOMC, A.CHTELP, A.CHTELX, A.CHTELC, A.CHDATP, A.CHDATT, A.CHACT,
                   COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = A.RSOC AND T.RTABLE = 'MO' AND T.RARG = A.CHACT
                             AND T.TTAG <> '*'), ''),
                   A.CHDES1, A.CHDES2, A.CHDES3, A.CHDES4
            FROM {b}.PRT052F A WHERE A.RSOC = ? AND A.RGEN = ? AND A.RCLI = ?
            ORDER BY A.CHDATP DESC, A.CHLIG DESC FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY
            """, ct, societe, general, client);
        while (await rd.ReadAsync(ct))
            liste.Add(new(rd.Entier(0), rd.Entier(1) == 0 ? CodeTiers.Vide : new(rd.Entier(1).ToString(), rd.Texte(2)), rd.Entier(3), rd.Entier(4),
                rd.Texte(5) == "A", rd.Texte(6), rd.Texte(7), rd.Texte(8), rd.Texte(9), BaseDb2.DateAAAAMMJJ(rd.Entier(10)),
                BaseDb2.DateAAAAMMJJ(rd.Entier(11)), rd.Texte(12) == "" ? CodeTiers.Vide : new(rd.Texte(12), rd.Texte(13)),
                string.Join("\n", Enumerable.Range(14, 4).Select(rd.Texte).Where(x => x != ""))));
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        return cnx;
    }

    private static async Task<DbDataReader> Lire(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return await cmd.ExecuteReaderAsync(ct);
    }
}
