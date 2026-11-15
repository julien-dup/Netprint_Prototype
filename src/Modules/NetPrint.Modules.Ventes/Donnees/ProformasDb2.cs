using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Proformas : PRO200 (en-tête, adresse de facturation figée), PRO200D (lignes), PRO200T (texte complémentaire par ligne, 19
// zones), PRO201 (pied) ; libellés AA00081 'RG', B200F ; TVA FAC020 (code TVA du code ligne) + FAC025 (taux daté).
// Requêtes de FEN_Proforma et Fen_SaisieProforma en SQL paramétré (le WinDev concaténait, A11).
// =====================================================================
internal sealed partial class ProformasDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<ResultatRecherche<ProformaResume>> RechercherAsync(int societe, CriteresProformas c, string profil, int? impose, CancellationToken ct)
    {
        var b = Bib;
        var w = new List<string> { "P.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }
        if (c.Numero is > 0) Filtre("P.RPROFO = ?", c.Numero);
        if (c.CompteClient is > 0) Filtre("P.RGEN = ? AND P.RCLI = ?", c.CompteGeneral, c.CompteClient);
        else if (c.CompteGeneral is > 0) Filtre("P.RGEN = ?", c.CompteGeneral);
        if (c.Prospect is > 0) Filtre("P.RPROSP = ?", c.Prospect);
        if (c.Du is { } du) Filtre("P.CCDATA * 10000 + P.CCDATM * 100 + P.CCDATJ >= ?", BaseDb2.AAAAMMJJ(du));
        if (c.Au is { } au) Filtre("P.CCDATA * 10000 + P.CCDATM * 100 + P.CCDATJ <= ?", BaseDb2.AAAAMMJJ(au));
        if (c.Article != "") Filtre($"EXISTS (SELECT 1 FROM {b}.PRO200D L WHERE L.RSOC = P.RSOC AND L.RPROFO = P.RPROFO AND L.DNART = ?)", c.Article);
        if (c.ReferenceCommande != "") Filtre("UPPER(P.CCREFC) LIKE ? ESCAPE '\\'", RequeteListeCommandes.Echapper(c.ReferenceCommande.ToUpperInvariant()) + "%");
        if (c.MesProformas) Filtre("P.CCPROF = ?", profil.ToUpperInvariant());
        if (c.SansPasseesEnCommande) w.Add("P.PRCDE <> 'O'");
        // Représentant imposé : proformas de ses clients (CREPRE) et de ses prospects (DREPR)
        if (impose is { } r)
            Filtre($"""
                (EXISTS (SELECT 1 FROM {b}.AA0003 K WHERE K.RSOC = P.RSOC AND K.RGEN = P.RGEN AND K.RCLI = P.RCLI AND P.RCLI <> 0 AND K.CREPRE = ?)
                 OR EXISTS (SELECT 1 FROM {b}.AX00F X WHERE X.RSOC = P.RSOC AND X.RPROSP = P.RPROSP AND P.RPROSP <> 0 AND X.DREPR = ?))
                """, r, r);

        var liste = new List<ProformaResume>();
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT P.RPROFO, P.CCDATA, P.CCDATM, P.CCDATJ, P.RGEN, P.RCLI, P.RPROSP, P.FDNOM, P.FDVILL, P.CCREFC,
                   COALESCE((SELECT SUM(L.DNMTHT) FROM {b}.PRO200D L WHERE L.RSOC = P.RSOC AND L.RPROFO = P.RPROFO), 0), P.CCPROF, P.PRCDE
            FROM {b}.PRO200 P WHERE {string.Join(" AND ", w)}
            ORDER BY P.RPROFO DESC FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY
            """, [.. v]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add(new(rd.Entier(0), BaseDb2.Date(rd.Entier(1), rd.Entier(2), rd.Entier(3)),
                rd.Entier(6) != 0 ? $"prospect {rd.Entier(6):00000}" : $"{rd.Entier(4)} {rd.Entier(5)}", rd.Texte(7), rd.Texte(8), rd.Texte(9),
                rd.Nombre(10), rd.Texte(11), rd.Texte(12) == "O"));
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    public async Task<FicheProforma?> LireAsync(int societe, int numero, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        object?[] cle = [societe, numero];
        async Task<List<T>> Lire<T>(string sql, Func<DbDataReader, T> ligne)
        {
            await using var cmd = Commande(cnx, sql, cle);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            return liste;
        }
        static string Brut(DbDataReader rd, int i) => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.TrimEnd();
        static IReadOnlyList<string> SansFin(List<string> lignes)
        {
            var n = lignes.Count;
            while (n > 0 && lignes[n - 1] == "") n--;
            return lignes[..n];
        }

        // Textes complémentaires des lignes (PRO200T), puis lignes
        // PRO200T a pour clé la proforma et le n° de ligne
        var textes = (await Lire($"SELECT DNNLIG, {string.Join(", ", Colonnes19())} FROM {b}.PRO200T WHERE RSOC = ? AND RPROFO = ?",
                rd => (Ligne: rd.Entier(0), Texte: SansFin([.. Enumerable.Range(1, 19).Select(i => Brut(rd, i))]))))
            .ToDictionary(t => t.Ligne, t => t.Texte);
        var lignes = await Lire($"""
            SELECT DNNLIG, DNCLIG, DNART, DNIND, DNDESA, DNQTEC, DNPUS, DNUV, DNMTHT, DNOPT2 FROM {b}.PRO200D
            WHERE RSOC = ? AND RPROFO = ? ORDER BY DNNLIG
            """, rd => new LigneProforma(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), (long)rd.Nombre(5), rd.Nombre(6), rd.Texte(7),
                rd.Nombre(8), rd.Texte(9) == "O", textes.GetValueOrDefault(rd.Entier(0)) ?? []));
        var pied = SansFin(await Lire($"SELECT FDTXT FROM {b}.PRO201 WHERE RSOC = ? AND RPROFO = ? ORDER BY FDTLIG", rd => Brut(rd, 0)));

        await using var cmd = Commande(cnx, $"""
            SELECT P.RPROFO, P.RGEN, P.RCLI, P.RPROSP,
                   COALESCE((SELECT MAX(K.CNOM) FROM {b}.AA0003 K WHERE K.RSOC = P.RSOC AND K.RGEN = P.RGEN AND K.RCLI = P.RCLI AND P.RCLI <> 0),
                            (SELECT MAX(X.DRS) FROM {b}.AX00F X WHERE X.RSOC = P.RSOC AND X.RPROSP = P.RPROSP AND P.RPROSP <> 0), ''),
                   P.CCDATA, P.CCDATM, P.CCDATJ, P.CCREFC, P.CCDENA, P.CCDENM, P.CCDENJ,
                   P.CCMOD, COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = P.RSOC AND T.RTABLE = 'RG' AND T.RARG = P.CCMOD), ''),
                   P.CCECH, P.CCLE, P.CCART, P.CCESC,
                   P.HTRAN, COALESCE((SELECT MAX(T.MNOM) FROM {b}.B200F T WHERE T.RSOC = P.RSOC AND T.RTRANS = P.HTRAN AND P.HTRAN <> 0), ''),
                   P.HTYPP, P.HOBSIN, P.PRMENTIONR, P.FDFJ, P.FDNOM, P.FDRUE1, P.FDRUE2, P.FDRUE3, P.FDRUE4, P.FDPOST, P.FDVILL, P.FDPAYS,
                   P.FDCDEV, P.FDCOURD, P.CCPROF, P.PRCDE,
                   COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = P.RSOC AND T.RTABLE = 'PY' AND T.RARG = P.FDPAYS), '')
            FROM {b}.PRO200 P WHERE P.RSOC = ? AND P.RPROFO = ?
            """, cle);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        var date = BaseDb2.Date(rd.Entier(5), rd.Entier(6), rd.Entier(7));
        var tiers = rd.Entier(3) != 0 ? CleTiers.DuProspect(rd.Entier(3)) : CleTiers.Client(rd.Entier(1), rd.Entier(2));
        var adresse = new[] { $"{rd.Texte(23)} {rd.Texte(24)}".Trim(), rd.Texte(25), rd.Texte(26), rd.Texte(27), rd.Texte(28), $"{rd.Texte(29)} {rd.Texte(30)}".Trim() }
            .Where(x => x != "").ToList();
        var fiche = new FicheProforma(rd.Entier(0), tiers, rd.Texte(4), date, rd.Texte(8), BaseDb2.Date(rd.Entier(9), rd.Entier(10), rd.Entier(11)),
            rd.Texte(12) == "" ? CodeTiers.Vide : new(rd.Texte(12), rd.Texte(13)), rd.Entier(14), rd.Entier(15), rd.Entier(16), rd.Nombre(17),
            rd.Entier(18) == 0 ? CodeTiers.Vide : new(rd.Entier(18).ToString(), rd.Texte(19)), rd.Texte(20), rd.Texte(21), rd.Texte(22), adresse,
            rd.Texte(31) == "" ? "" : rd.Texte(36) == "" ? rd.Texte(31) : $"{rd.Texte(31)} · {rd.Texte(36)}", rd.Texte(32), rd.Nombre(33), rd.Texte(34), rd.Texte(35) == "O", lignes, pied, TotauxProforma.Calculer(0, 0));
        await rd.DisposeAsync();

        // Taux de la 1ʳᵉ ligne qui porte un code ligne de vente (une ligne de texte ou gratuite peut ne pas en avoir)
        var code = lignes.FirstOrDefault(l => l.CodeLigne != "")?.CodeLigne;
        var taux = code is null ? 0m : await TauxTvaAsync(cnx, societe, code, date ?? DateOnly.FromDateTime(DateTime.Today), ct);
        return fiche with { Totaux = TotauxProforma.Calculer(lignes.Sum(l => l.Montant), taux) };
    }

    // R9 : taux du code TVA (FAC020.LTVA) d'un code ligne de vente (LTYPE 'V'), comme la facturation : CTTVA2 à partir de CTDAT2
    // s'il est renseigné, sinon CTXTVA ; code absent ou supprimé : 0
    internal async Task<decimal> TauxTvaAsync(OdbcConnection cnx, int societe, string codeLigne, DateOnly date, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, $"""
            SELECT CASE WHEN V.CTTVA2 <> 0 AND V.CTDAT2 <> 0 AND V.CTDAT2 <= CAST(? AS DECIMAL(8, 0)) THEN V.CTTVA2 ELSE V.CTXTVA END
            FROM {Bib}.FAC020 T JOIN {Bib}.FAC025 V ON V.RSOC = T.RSOC AND V.CTVA = T.LTVA AND V.CTAG <> '*'
            WHERE T.RSOC = ? AND T.RLIGNE = ? AND T.LTYPE = 'V' FETCH FIRST 1 ROW ONLY
            """, [BaseDb2.AAAAMMJJ(date), societe, codeLigne]);
        return await cmd.ExecuteScalarAsync(ct) is { } t and not DBNull ? Convert.ToDecimal(t) : 0m;
    }

    // Tiers de la proforma pour le contrôle d'accès : prospect et client s'ils sont renseignés (vide si elle n'existe pas)
    public async Task<List<CleTiers>> LireTiersAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT RGEN, RCLI, RPROSP FROM {Bib}.PRO200 WHERE RSOC = ? AND RPROFO = ?", [societe, numero]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var cles = new List<CleTiers>();
        if (!await rd.ReadAsync(ct)) return cles;
        if (rd.Entier(1) != 0) cles.Add(CleTiers.Client(rd.Entier(0), rd.Entier(1)));
        if (rd.Entier(2) != 0) cles.Add(CleTiers.DuProspect(rd.Entier(2)));
        return cles;
    }

    internal static IEnumerable<string> Colonnes19() =>
        [.. Enumerable.Range(1, 9).Select(i => $"DNTXT{i}"), .. Enumerable.Range(10, 10).Select(i => $"DNTX{i}")];

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
