using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Tiers;

// Clients AA0003, prospects AX00F, libellés AA00081 (PY pays, DP département, RG règlement, NA nature, C1 à C3 codes
// statistiques), représentants B000F. Requêtes paramétrées (le WinDev concaténait les critères).
internal sealed class TiersDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<int?> RepresentantImposeAsync(int societe, string profil, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"SELECT RREPR, ILIMIT FROM {Bib}.B000F WHERE RSOC = ? AND IPROF = ? AND ITAG <> '*' FETCH FIRST 1 ROW ONLY",
            societe, profil.ToUpperInvariant());
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return rd.Texte(1) == "O" ? rd.Entier(0) : null;
    }

    public async Task<ResultatRecherche<TiersResume>> RechercherAsync(int societe, CriteresTiers c, CancellationToken ct)
    {
        var b = Bib;
        var requetes = new List<(string Sql, List<object?> Valeurs)>();
        if (c.Types != TypesTiers.Prospects) requetes.Add(Clients(b, societe, c));
        // Prospects : pas de compte général, codes statistiques, SIREN, type de commande ni qualité
        if (c.Types != TypesTiers.Clients && !TiersService.CritereClientSeul(c)) requetes.Add(Prospects(b, societe, c));

        var liste = new List<TiersResume>();
        await using var cnx = await OuvrirAsync(ct);
        foreach (var (sql, valeurs) in requetes)
        {
            await using var cmd = Commande(cnx, $"{sql} ORDER BY 4 FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY", [.. valeurs]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
                liste.Add(new(rd.Texte(0) == "P", rd.Entier(1), rd.Entier(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
                    rd.Texte(7), rd.Texte(8), rd.Entier(9), rd.Texte(10), rd.Entier(11) == 1, rd.Texte(12)));
        }
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    private static (string, List<object?>) Clients(string b, int societe, CriteresTiers c)
    {
        var w = new List<string> { "A.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }

        Mots(c.Texte, ["A.CNOM", "A.CMODIR", "A.CVILLE", "A.CTELEP", "A.CPOSTA"], Filtre);
        if (c.CompteGeneral is > 0) Filtre("A.RGEN = ?", c.CompteGeneral);
        if (c.Representant is > 0) Filtre("A.CREPRE = ?", c.Representant);
        if (c.CodeStat1 != "") Filtre("UPPER(A.CSTAT1) = ?", c.CodeStat1);
        if (c.CodeStat2 != "") Filtre("UPPER(A.CSTAT2) = ?", c.CodeStat2);
        if (c.CodeStat3 != "") Filtre("UPPER(A.CSTAT3) = ?", c.CodeStat3);
        if (c.Nature != "") Filtre("A.CNATCL = ?", c.Nature);
        if (c.Fabricant != "") Filtre("A.CINAT = ?", c.Fabricant);
        if (c.Pays != "") Filtre("A.CPAYS = ?", c.Pays);
        if (c.Departement != "") Filtre("A.CDEPT = ?", c.Departement);
        if (c.CodePostal != "") Filtre("A.CPOSTA LIKE ? ESCAPE '\\'", Echapper(c.CodePostal) + "%");
        if (c.Siren != "") Filtre("A.CSIREN = ?", c.Siren);
        if (c.TypeCommande != "") Filtre("A.CDTCDE = ?", c.TypeCommande);
        if (c.Qualite != "") Filtre("A.CQUACL = ?", c.Qualite);
        // Clôturé (R5) : date de fermeture ou tag de suppression
        if (c.Etat == EtatTiers.Actifs) w.Add("A.CDFERM = 0 AND A.CTAG <> '*'");
        if (c.Etat == EtatTiers.Clotures) w.Add("(A.CDFERM <> 0 OR A.CTAG = '*')");

        return ($"""
            SELECT 'C', A.RGEN, A.RCLI, A.CNOM, A.CMODIR, A.CPOSTA, A.CVILLE, A.CPAYS, A.CTELEP, A.CREPRE,
                   COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = A.RSOC AND R.RREPR = A.CREPRE AND A.CREPRE <> 0), ''),
                   CASE WHEN A.CDFERM <> 0 OR A.CTAG = '*' THEN 1 ELSE 0 END, A.CQUACL
            FROM {b}.AA0003 A WHERE {string.Join(" AND ", w)}
            """, v);
    }

    private static (string, List<object?>) Prospects(string b, int societe, CriteresTiers c)
    {
        var w = new List<string> { "P.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }

        Mots(c.Texte, ["P.DRS", "P.DMODIR", "P.DVILLE", "P.DTELEP", "P.DPOSTA"], Filtre);
        if (c.Representant is > 0) Filtre("P.DREPR = ?", c.Representant);
        if (c.Nature != "") Filtre("P.DNATCP = ?", c.Nature);
        if (c.Fabricant != "") Filtre("P.DINAT = ?", c.Fabricant);
        if (c.Pays != "") Filtre("P.DPAYS = ?", c.Pays);
        if (c.Departement != "") Filtre("P.DDEPT = ?", c.Departement);
        if (c.CodePostal != "") Filtre("P.DPOSTA LIKE ? ESCAPE '\\'", Echapper(c.CodePostal) + "%");
        // Prospect supprimé : DTAG = '*'
        if (c.Etat == EtatTiers.Actifs) w.Add("P.DTAG <> '*'");
        if (c.Etat == EtatTiers.Clotures) w.Add("P.DTAG = '*'");

        return ($"""
            SELECT 'P', 0, P.RPROSP, P.DRS, P.DMODIR, P.DPOSTA, P.DVILLE, P.DPAYS, P.DTELEP, P.DREPR,
                   COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = P.RSOC AND R.RREPR = P.DREPR AND P.DREPR <> 0), ''),
                   CASE WHEN P.DTAG = '*' THEN 1 ELSE 0 END, ''
            FROM {b}.AX00F P WHERE {string.Join(" AND ", w)}
            """, v);
    }

    // Chaque mot doit se trouver dans l'une des colonnes (R1)
    private static void Mots(string texte, string[] colonnes, Action<string, object?[]> filtre)
    {
        foreach (var mot in texte.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var motif = $"%{Echapper(mot.ToUpperInvariant())}%";
            filtre("(" + string.Join(" OR ", colonnes.Select(x => $"UPPER({x}) LIKE ? ESCAPE '\\'")) + ")", [.. colonnes.Select(_ => (object?)motif)]);
        }
    }

    // % et _ saisis sont des caractères, pas des jokers
    internal static string Echapper(string texte) => texte.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<FicheClient?> LireClientAsync(int societe, int general, int client, CancellationToken ct)
    {
        var b = Bib;
        string Libelle(string table, string colonne) =>
            $"COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = A.RSOC AND T.RTABLE = '{table}' AND T.RARG = A.{colonne}), '')";
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.CNOM, A.CMODIR, A.CFJ, A.CRUE1, A.CRUE2, A.CPOSTA, A.CVILLE, A.CPAYS, {Libelle("PY", "CPAYS")},
                   A.CDEPT, {Libelle("DP", "CDEPT")}, A.CTELEP, A.CTELEC, A.CEMAIL, A.CSIREN, A.CSIRET, A.ICAPE,
                   A.CMODE, {Libelle("RG", "CMODE")}, A.CNBJOU, A.CJOULE, A.CARRET, A.CFREX, A.CMON,
                   A.CREPRE, COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = A.RSOC AND R.RREPR = A.CREPRE), ''),
                   A.CINAT, A.CSTAT1, {Libelle("C1", "CSTAT1")}, A.CSTAT2, {Libelle("C2", "CSTAT2")}, A.CSTAT3, {Libelle("C3", "CSTAT3")},
                   A.CNATCL, {Libelle("NA", "CNATCL")}, A.CREVEN, A.CDCDO, A.CDCFAC, A.CQUACL, A.CDTCDE, A.CDOPT2, A.CDOPT3,
                   A.CNBFC, A.CDOP10, A.CTXCO, A.CDTOUV, A.CDFERM, A.CDDTPC, A.CDDTDC, A.CDDDOS, A.CDDCLE, A.COMENT, A.CTAG
            FROM {b}.AA0003 A WHERE A.RSOC = ? AND A.RGEN = ? AND A.RCLI = ?
            """, societe, general, client);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        CodeTiers Code(int i) => rd.Texte(i) == "" ? CodeTiers.Vide : new(rd.Texte(i), rd.Texte(i + 1));
        DateOnly? Date(int i) => BaseDb2.DateAAAAMMJJ(rd.Entier(i));
        return new(general, client, rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
            Code(7), Code(9), rd.Texte(11), rd.Texte(12), rd.Texte(13), rd.Texte(14), rd.Texte(15), rd.Texte(16),
            Code(17), rd.Entier(19), rd.Entier(20), rd.Entier(21), rd.Texte(22), rd.Texte(23),
            rd.Entier(24) == 0 ? CodeTiers.Vide : new(rd.Entier(24).ToString(), rd.Texte(25)),
            rd.Texte(26), Code(27), Code(29), Code(31), Code(33), rd.Texte(35) == "O", rd.Texte(36) == "O", rd.Texte(37) == "O",
            rd.Texte(38), rd.Texte(39), rd.Texte(40), rd.Texte(41), rd.Entier(42), rd.Texte(43), rd.Nombre(44),
            Date(45), Date(46), Date(47), Date(48), rd.Entier(49) == 0 ? "" : $"{rd.Entier(49):00000}/{rd.Texte(50)}", rd.Texte(51),
            Cloture: rd.Entier(46) != 0 || rd.Texte(52) == "*");
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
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
