using System.Data.Odbc;
using NetPrint.Noyau.Papier;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Recopie du détail technique d'un devis client dans un dossier de fabrication (DOS500 SPValDev), dans la transaction de
// l'ouverture du dossier (lot P2b ; tables du détail journalisées le 14/11, script db/db2/20261114-1200). Le devis est marqué « passé en commande » (DETAG = '*').
//   - texte technique D50002 (DETXT1-6) → AB0011 (CCTXT1-6) ;
//   - constantes de fabrication AB007 (type de produit de la catégorie, emballage du devis en « carton par ») ;
//   - éléments D60001 → AB003, outil D6001C → AB003C, nombre de plaques → AB003B (matières de type M de l'élément dont la
//     référence est une plaque de la section, AA000J.MTPLQ1-4), coloris D60003 → AB0031 si DOS005.PDMODC = '1' ;
//     quantité de papier : feuilles (tours + gâche, par nombre de feuilles au format de tirage) ou mètres linéaires, convertis
//     dans l'unité de stock du papier (B7000F.FSUS, STO141B → ConversionsPapier) ;
//   - matières D60002 de type M → AB002, regroupées par référence ; une matière codée n'est reprise que si C000F.GREDOS = 'O' ;
//   - sous-traitances D60002 de type S → AB006 ;
//   - texte libre D50004 → AB0014.
// Le plan de livraison du devis (D50001 → EXP020) n'est recopié par DOS500 que pour une création depuis un devis client
// (origine D), pas pour l'ouverture d'un OF demandé : il ne l'est pas ici.
// Écarts (le RPG gardait la valeur de l'élément ou de la matière précédente) : quantité de papier d'un élément dont la
// conversion n'est pas prévue = quantité en feuilles ou en mètres ; matière non codée toujours reprise, une ligne par
// ligne de devis avec son libellé ; indicateurs « à réserver / à commander » à N sauf papier de provenance S.
// =====================================================================
internal static class RecopieDevisDb2
{
    internal sealed record Devis(int Numero, int Version, int Hypothese);

    // Tables du détail technique d'un dossier
    internal static readonly string[] TablesDetail =
        ["AB007", "AB0071", "AB003", "AB003C", "AB0031", "AB003B", "AB002", "AB006", "AB0014", "AB0015", "AB008", "ABETI"];
    private static readonly Dictionary<string, string> ColonneCle = new()
    {
        ["AB007"] = "F7DCLE", ["AB003"] = "F3DCLE", ["AB003C"] = "F3DCLE", ["AB0031"] = "F3DCLE", ["AB003B"] = "F3DCLE", ["AB002"] = "F2DCLE",
        ["AB006"] = "F6DCLE", ["AB0014"] = "F14CLE", ["AB0071"] = "F7DCLE", ["AB0015"] = "F15CLE", ["AB008"] = "F8DCLE", ["ABETI"] = "DEDCLE",
    };

    // Détail déjà présent pour ce n° et cette clé (reste d'un ancien dossier) : l'ouverture est refusée plutôt que de le mélanger.
    // Une seule requête (la demande est verrouillée pendant ce temps) ; rend la première table concernée.
    public static async Task<string?> DetailExistantAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var sql = string.Join(" UNION ALL ", TablesDetail.Select(t =>
            $"SELECT '{t}' FROM {b}.{t} WHERE RSOC = ? AND RDOSS = ? AND {ColonneCle[t]} = ?"));
        await using var rd = await Db2Production.Lire(cnx, tx, sql + " FETCH FIRST 1 ROW ONLY", ct,
            [.. TablesDetail.SelectMany(_ => new object?[] { societe, numero, cle })]);
        return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
    }

    // Recopie complète : devis passé en commande, texte technique, constantes, éléments, matières, sous-traitances, texte libre
    public static async Task RecopierAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle, string categorie,
        Devis devis, CancellationToken ct)
    {
        await RecopierTexteTechniqueAsync(cnx, tx, b, societe, numero, cle, devis, ct);
        await RecopierDetailAsync(cnx, tx, b, societe, numero, cle, categorie, devis, ct);
    }

    // Devis passé en commande (DETAG = '*' : DEV100 refuse alors de le modifier)
    public static async Task PasserEnCommandeAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, Devis devis, CancellationToken ct)
    {
        await using var cmd = Db2Production.Commande(cnx, tx,
            $"UPDATE {b}.D5000F SET DETAG = '*' WHERE RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ?",
            [societe, devis.Numero, devis.Version, devis.Hypothese]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Devis passé en commande, texte technique
    private static async Task RecopierTexteTechniqueAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        Devis devis, CancellationToken ct)
    {
        object?[] cleDevis = [societe, devis.Numero, devis.Version, devis.Hypothese];
        const string filtreDevis = "RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ?";
        await PasserEnCommandeAsync(cnx, tx, b, societe, devis, ct);

        // Texte technique : les six lignes du devis dans les six premières du dossier
        await using (var rd = await Lire($"SELECT DETXT1, DETXT2, DETXT3, DETXT4, DETXT5, DETXT6 FROM {b}.D50002 WHERE {filtreDevis}", cleDevis))
            if (await rd.ReadAsync(ct))
            {
                object?[] textes = [.. Enumerable.Range(0, 6).Select(i => (object?)Brut(rd, i))];
                await Executer($"""
                    INSERT INTO {b}.AB0011 (RSOC, RDOSS, CCDCLE, CCTXT1, CCTXT2, CCTXT3, CCTXT4, CCTXT5, CCTXT6, CCTXT7, CCTXT8, CCIARC, CCIBL, CCIFAC)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ' ', ' ', 'N', 'N', 'N')
                    """, [societe, numero, cle, .. textes]);
            }

        async Task<System.Data.Common.DbDataReader> Lire(string sql, object?[] valeurs) => await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
        async Task Executer(string sql, object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // Constantes, éléments, matières, sous-traitances, texte libre
    private static async Task RecopierDetailAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        string categorie, Devis devis, CancellationToken ct)
    {
        object?[] cleDevis = [societe, devis.Numero, devis.Version, devis.Hypothese];
        const string filtreDevis = "RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ?";

        // Constantes de fabrication : type de produit de la catégorie, emballage du devis
        string typeProduit = "";
        decimal emballage = 0;
        await using (var rd = await Lire($"SELECT TTYPDT FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ?", [societe, categorie]))
            if (await rd.ReadAsync(ct)) typeProduit = rd.Texte(0);
        await using (var rd = await Lire($"SELECT DEEMBP FROM {b}.D5000F WHERE {filtreDevis}", cleDevis))
            if (await rd.ReadAsync(ct)) emballage = rd.Nombre(0);
        await Executer($"""
            INSERT INTO {b}.AB007 (RSOC, RDOSS, F7DCLE, F7TYPD, F7EMBP, F7KRAF, F7THER, F7CART, F7PALT, F7DIV, F7PDSU)
            SELECT CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), CAST(? AS CHAR(1)), 0, 'N', 'N',
                   CAST(? AS NUMERIC(8, 0)), 'N', ' ', 0
            FROM SYSIBM.SYSDUMMY1
            WHERE NOT EXISTS (SELECT 1 FROM {b}.AB007 WHERE RSOC = ? AND RDOSS = ? AND F7DCLE = ?)
            """, [societe, numero, cle, typeProduit, emballage, societe, numero, cle]);

        await RecopierElementsAsync(cnx, tx, b, societe, numero, cle, devis, "C", true, ct);
        await RecopierMatieresAsync(cnx, tx, b, societe, numero, cle, devis, "C", ct);
        await RecopierSousTraitancesAsync(cnx, tx, b, societe, numero, cle, devis, "C", ct);

        // Texte libre
        await Executer($"""
            INSERT INTO {b}.AB0014 (RSOC, RDOSS, F14CLE, F14LIG, F14TXT, F14DB)
            SELECT RSOC, CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), F14LIG, F14TXT, F14DB FROM {b}.D50004 WHERE {filtreDevis}
            """, [numero, cle, .. cleDevis]);

        // ------------------------------------------------------------------
        async Task<System.Data.Common.DbDataReader> Lire(string sql, object?[] valeurs) => await Db2Production.Lire(cnx, tx, sql, ct, valeurs);

        async Task Executer(string sql, object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // Matières D60002 de type M → AB002, regroupées par référence (création du dossier, rechargement : lot R3)
    internal static async Task RecopierMatieresAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        Devis devis, string typeCout, CancellationToken ct)
    {
        object?[] cleDevis = [societe, typeCout, devis.Numero, devis.Version, devis.Hypothese];
        const string filtreDevis = "RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?";
        var lignes = new List<(string Ref, decimal Qte, string Libelle)>();
        await using (var rd = await Lire($"""
            SELECT DDREF, DDRSQT, DDLBRF FROM {b}.D60002 WHERE {filtreDevis} AND DDTYPL = 'M' AND DDRSQT <> 0 ORDER BY DDREF, RELMT, DDLIG
            """, cleDevis))
            while (await rd.ReadAsync(ct)) lignes.Add((rd.Texte(0), rd.Nombre(1), rd.Texte(2)));

        var gredos = new Dictionary<string, bool>();
        var ligne = 0;
        foreach (var groupe in RegrouperMatieres(lignes))
        {
            if (groupe.Matiere != 999999)
            {
                if (!gredos.TryGetValue(groupe.Reference, out var reprise))
                {
                    await using var rd = await Lire($"SELECT GREDOS FROM {b}.C000F WHERE RSOC = ? AND RMATIE = ?", [societe, groupe.Matiere]);
                    reprise = await rd.ReadAsync(ct) && rd.Texte(0) == "O";
                    gredos[groupe.Reference] = reprise;
                }
                if (!reprise) continue;
            }
            ligne++;
            await Executer($"""
                INSERT INTO {b}.AB002 (RSOC, RDOSS, F2DCLE, F2LIG, F2LTXT, F2TSTO, F2DEP, F2MAT, F2LIB, F2FRN, F2TXT, F2QTE, F2WRES, F2RES,
                    F2AARE, F2MMRE, F2JJRE)
                VALUES (?, ?, ?, ?, 'N', ' ', 0, ?, ?, 0, ' ', ?, ?, 0, 0, 0, 0)
                """, [societe, numero, cle, ligne, groupe.Matiere, groupe.Matiere == 999999 ? Coupe(groupe.Libelle, 30) : " ", T3(groupe.Quantite),
                    groupe.Matiere == 999999 ? "N" : "O"]);
        }

        async Task<System.Data.Common.DbDataReader> Lire(string sql, object?[] valeurs) => await Db2Production.Lire(cnx, tx, sql, ct, valeurs);

        async Task Executer(string sql, object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // Sous-traitances D60002 de type S → AB006 (création du dossier, rechargement : lot R3)
    internal static async Task RecopierSousTraitancesAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        Devis devis, string typeCout, CancellationToken ct)
    {
        object?[] cleDevis = [societe, typeCout, devis.Numero, devis.Version, devis.Hypothese];
        const string filtreDevis = "RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?";
        var ligne = 0;
        var lignes = new List<(string Ref, decimal Qte, string Libelle)>();
        await using (var rd = await Lire($"""
            SELECT DDREF, DDRSQT, DDLBRF FROM {b}.D60002 WHERE {filtreDevis} AND DDTYPL = 'S' AND DDRSQT <> 0 ORDER BY RELMT, DDLIG
            """, cleDevis))
            while (await rd.ReadAsync(ct)) lignes.Add((rd.Texte(0), rd.Nombre(1), rd.Texte(2)));
        foreach (var (reference, qte, libelle) in lignes)
        {
            var (fournisseur, operation) = FournisseurOperation(reference);
            ligne++;
            await Executer($"""
                INSERT INTO {b}.AB006 (RSOC, RDOSS, F6DCLE, F6LIG, F6LTXT, F6FRN, F6OPE, F6LBF, F6LBO, F6TXT, F6QTE)
                VALUES (?, ?, ?, ?, 'N', ?, ?, ?, ?, ' ', ?)
                """, [societe, numero, cle, ligne, fournisseur, operation, fournisseur == 999 ? Coupe(libelle, 25) : " ",
                    operation == 999 ? Coupe(libelle, 25) : " ", Math.Truncate(qte)]);
        }

        async Task<System.Data.Common.DbDataReader> Lire(string sql, object?[] valeurs) => await Db2Production.Lire(cnx, tx, sql, ct, valeurs);

        async Task Executer(string sql, object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // Éléments du devis → AB003, outils AB003C, plaques AB003B, coloris AB0031 (si avecColoris et DOS005.PDMODC = '1') ; n° de ligne
    // = n° d'élément du devis (création du dossier, rechargement depuis le devis : DOS510 F17, lot R2)
    internal static async Task RecopierElementsAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        Devis devis, string typeCout, bool avecColoris, CancellationToken ct)
    {
        object?[] cleDevis = [societe, typeCout, devis.Numero, devis.Version, devis.Hypothese];
        const string filtreDevis = "RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?";
        var coloris = false;
        if (avecColoris)
            await using (var rd = await Lire($"SELECT PDMODC FROM {b}.DOS005 WHERE RSOC = ?", [societe]))
                if (await rd.ReadAsync(ct)) coloris = rd.Texte(0) == "1";

        var elements = new List<Dictionary<string, object?>>();
        await using (var rd = await Lire($"""
            SELECT e.*, o.DDNOUT AS O_NOUT, o.DDNOU1 AS O_NOU1, o.DDNOU2 AS O_NOU2, p.FSUS AS P_FSUS,
                   CASE WHEN p.RPAPIE IS NULL THEN 0 ELSE 1 END AS P_TROUVE
            FROM {b}.D60001 e
            LEFT OUTER JOIN {b}.D6001C o ON o.RSOC = e.RSOC AND o.RCOUT = e.RCOUT AND o.RDEV = e.RDEV AND o.RVERS = e.RVERS
                 AND o.RHYPO = e.RHYPO AND o.RELMT = e.RELMT
            LEFT OUTER JOIN {b}.B7000F p ON p.RSOC = e.RSOC AND p.RPAPIE = e.DDPAPI
            WHERE e.RSOC = ? AND e.RCOUT = ? AND e.RDEV = ? AND e.RVERS = ? AND e.RHYPO = ?
            ORDER BY e.RELMT
            """, cleDevis))
            while (await rd.ReadAsync(ct))
                elements.Add(Enumerable.Range(0, rd.FieldCount).ToDictionary(rd.GetName, i => rd.IsDBNull(i) ? null : rd.GetValue(i),
                    StringComparer.OrdinalIgnoreCase));

        foreach (var e in elements)
        {
            string T(string c) => Convert.ToString(e[c])?.TrimEnd() ?? "";
            decimal N(string c) => e[c] is null ? 0 : Convert.ToDecimal(e[c]);
            var element = (int)N("RELMT");
            var feuille = T("DDFOUB") == "F";
            var (quantite, unite, qteFeuilles, qteMetres, nbMetres) = Papier(feuille, N("DDNTR"), N("DDNTRG"), N("DDNBFT"), N("DDNML"),
                (int)N("DDPAPI"), N("P_TROUVE") == 1, T("P_FSUS"), T("DDFOUB"), (int)N("DDLRFP"), (int)N("DDHAFP"), (int)N("DDGRAM"));
            var reserver = (int)N("DDPAPI") != 999999 && N("P_TROUVE") == 1 && T("DDPROV") == "S" ? "O" : "N";

            var colonnes = new List<(string, object?)>
            {
                ("RSOC", societe), ("RDOSS", numero), ("F3DCLE", cle), ("F3LIG", element), ("F3TSTO", " "), ("F3DEP", 0),
                ("F3PAP", N("DDPAPI")), ("F3QTE", quantite), ("F3US", unite), ("F3WRES", reserver), ("F3WCDE", reserver), ("F3RES", 0),
                ("F3AARE", 0), ("F3MMRE", 0), ("F3JJRE", 0), ("F3FOU", N("DDFRN")), ("F3CDE", 0), ("F3AACD", 0), ("F3MMCD", 0), ("F3JJCD", 0),
                ("F3LRFT", N("DDLRFT")), ("F3HAFT", N("DDHAFT")), ("F3QTML", qteMetres), ("F3QTNF", qteFeuilles), ("F3DESI", T("DDDESI")),
                ("F3SORT", T("DDSORT")), ("F3SSOR", T("DDSSOR")), ("F3FOUB", T("DDFOUB")), ("F3BCK", T("DDBCK")), ("F3GRAM", N("DDGRAM")),
                ("F3COUL", T("DDCOUL")), ("F3PROV", T("DDPROV")), ("F3STK", " "), ("F3LRFP", N("DDLRFP")), ("F3HAFP", N("DDHAFP")),
                ("F3CRO", N("DDCRO")), ("F3CVO", N("DDCVO")), ("F3CBAS", N("DDCBAS")), ("F3SECP", T("DDSECT")), ("F3POSE", N("DDPOSE")),
                ("F3IDEM", N("DDIDEM")), ("F3PAGE", N("DDPAGE")), ("F3PLI", T("DDPLI")), ("F3GACV", N("DDGACV")), ("F3LRFO", N("DDLRFO")),
                ("F3HAFO", N("DDHAFO")), ("F3LRFF", N("DDLRFF")), ("F3HAFF", N("DDHAFF")), ("F3QTEE", N("DDQTEE")), ("F3DOUG", T("DDDOUG")),
                ("F3TDG", N("DDTDG")), ("F3FOND", T("DDFOND")), ("F3TFON", N("DDTFON")), ("F3SENS", T("DDSENS")), ("F3PQDF", N("DDPQDF")),
                ("F3CLDF", N("DDCLDF")), ("F3CAGL", N("DDCAGL")), ("F3CAGD", T("DDCAGD")), ("F3CADL", N("DDCADL")), ("F3CADD", T("DDCADD")),
                ("F3UA", T("DDUA")), ("F3PA", 0), ("F3CO", T("DDCO")), ("F3NBFT", N("DDNBFT")), ("F3NTR", N("DDNTR")), ("F3NTRM", N("DDNTRM")),
                ("F3NTRG", N("DDNTRG")), ("F3NML", nbMetres), ("F3LOUH", T("DDLOUH")), ("F3POSL", N("DDPOSL")), ("F3POSH", N("DDPOSH")),
                ("F3TYBA", T("DDTYBA")), ("F3BOFL", N("DDBOFL")), ("F3PRPI", N("DDPRPI")), ("F3FIPR", N("DDFIPR")), ("F3CCR", T("DDCCR")),
                ("F3CCV", T("DDCCV")), ("F3LRFA", N("DDLRFA")), ("F3HAFA", N("DDHAFA")), ("F33CFF", N("DD3CFF")), ("F3EPAIS", N("DDEPAIS")),
                ("F3UNEPAI", T("DDUNEPAI")),
            };
            await Executer($"INSERT INTO {b}.AB003 ({string.Join(", ", colonnes.Select(c => c.Item1))}) VALUES ({string.Join(", ", colonnes.Select(_ => "?"))})",
                [.. colonnes.Select(c => c.Item2)]);

            // Outil de l'élément
            await Executer($"INSERT INTO {b}.AB003C (RSOC, RDOSS, F3DCLE, F3LIG, F3NOUT, F3NOU1, F3NOU2) VALUES (?, ?, ?, ?, ?, ?, ?)",
                [societe, numero, cle, element, N("O_NOUT"), N("O_NOU1"), N("O_NOU2")]);

            // Coloris d'impression (DOS005.PDMODC = '1')
            if (coloris)
                await Executer($"""
                    INSERT INTO {b}.AB0031 (RSOC, RDOSS, F3DCLE, F3LIG, F3COR1, F3LOR1, F3COR2, F3LOR2, F3COR3, F3LOR3, F3COR4, F3LOR4, F3COR5, F3LOR5,
                        F3COR6, F3LOR6, F3COR7, F3LOR7, F3COR8, F3LOR8, F3COV1, F3LOV1, F3COV2, F3LOV2, F3COV3, F3LOV3, F3COV4, F3LOV4, F3COV5,
                        F3LOV5, F3COV6, F3LOV6, F3COV7, F3LOV7, F3COV8, F3LOV8, F3LBR1, F3LBR2, F3LBV1, F3LBV2)
                    SELECT RSOC, CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), RELMT, DDCOR1, DDLOR1, DDCOR2, DDLOR2, DDCOR3, DDLOR3, DDCOR4,
                        DDLOR4, DDCOR5, DDLOR5, DDCOR6, DDLOR6, DDCOR7, DDLOR7, DDCOR8, DDLOR8, DDCOV1, DDLOV1, DDCOV2, DDLOV2, DDCOV3, DDLOV3,
                        DDCOV4, DDLOV4, DDCOV5, DDLOV5, DDCOV6, DDLOV6, DDCOV7, DDLOV7, DDCOV8, DDLOV8, ' ', ' ', ' ', ' '
                    FROM {b}.D60003 WHERE {filtreDevis} AND RELMT = ?
                    """, [numero, cle, .. cleDevis, element]);

            // Plaques : matières M de l'élément dont la référence est une plaque de la section (AA000J)
            decimal plaques = 0;
            await using (var rd = await Lire($"""
                SELECT COALESCE(SUM(m.DDRSQT), 0) FROM {b}.D60002 m
                JOIN {b}.AA000J s ON s.RSOC = m.RSOC AND s.RSECT = ?
                WHERE m.RSOC = ? AND m.RCOUT = ? AND m.RDEV = ? AND m.RVERS = ? AND m.RHYPO = ? AND m.RELMT = ?
                  AND m.DDTYPL = 'M' AND m.DDRSQT > 0
                  AND SUBSTR(m.DDREF, 1, 6) IN (DIGITS(s.MTPLQ1), DIGITS(s.MTPLQ2), DIGITS(s.MTPLQ3), DIGITS(s.MTPLQ4))
                """, [T("DDSECT"), .. cleDevis, element]))
                if (await rd.ReadAsync(ct)) plaques = rd.Nombre(0);
            await Executer($"INSERT INTO {b}.AB003B (RSOC, RDOSS, F3DCLE, F3LIG, F3PLQ) VALUES (?, ?, ?, ?, ?)",
                [societe, numero, cle, element, plaques]);
        }

        async Task<System.Data.Common.DbDataReader> Lire(string sql, object?[] valeurs) => await Db2Production.Lire(cnx, tx, sql, ct, valeurs);

        async Task Executer(string sql, object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static string Brut(System.Data.Common.DbDataReader rd, int i) => rd.IsDBNull(i) ? " " : Convert.ToString(rd.GetValue(i))!.TrimEnd() is var t && t != "" ? t : " ";
    private static string Coupe(string v, int n) => v.Length > n ? v[..n] : v == "" ? " " : v;
    internal static decimal T3(decimal v) => Math.Truncate(v * 1000m) / 1000m;

    // Quantité de papier d'un élément : feuilles (tours + gâche fixe, divisées par le nombre de feuilles au format de tirage,
    // tronquées au millième) ou mètres linéaires (bobine), puis convertie dans l'unité de stock du papier s'il est codé et connu
    internal static (decimal Quantite, string Unite, decimal QteFeuilles, decimal QteMetres, decimal NbMetres) Papier(bool feuille, decimal tours,
        decimal gacheFixe, decimal nbFeuilles, decimal metres, int papier, bool papierConnu, string uniteStock, string foub, int largeur, int hauteur,
        int grammage)
    {
        decimal qteFeuilles = 0, qteMetres = 0, nbMetres = 0, quantite;
        string unite;
        if (feuille)
        {
            qteFeuilles = tours + gacheFixe;
            if (nbFeuilles > 1) qteFeuilles = T3(qteFeuilles / nbFeuilles);
            (quantite, unite) = (qteFeuilles, "UN");
        }
        else
        {
            (qteMetres, nbMetres) = (metres, metres);
            (quantite, unite) = (qteMetres, "ML");
        }
        if (papier != 999999 && papierConnu && ConversionsPapier.Convertir(quantite, unite, uniteStock, foub, largeur, hauteur, grammage) is { } converti)
            (quantite, unite) = (T3(converti), uniteStock);
        return (quantite, unite, qteFeuilles, qteMetres, nbMetres);
    }

    // Matières regroupées par référence (rupture L7 de DOS500, lignes lues par référence) ; référence vide, « 000000 » ou
    // « 999999 » = non codée (999999), une ligne par ligne de devis avec son libellé
    internal static IEnumerable<(string Reference, int Matiere, decimal Quantite, string Libelle)> RegrouperMatieres(
        IEnumerable<(string Ref, decimal Qte, string Libelle)> lignes)
    {
        string? courante = null;
        decimal total = 0;
        foreach (var l in lignes)
        {
            var reference = l.Ref.Trim();
            if (NonCodee(reference))
            {
                if (courante is not null) { yield return (courante, Matiere(courante), total, ""); courante = null; }
                yield return (reference, 999999, l.Qte, l.Libelle);
                continue;
            }
            if (courante is not null && courante != reference) { yield return (courante, Matiere(courante), total, ""); courante = null; }
            if (courante is null) (courante, total) = (reference, 0);
            total += l.Qte;
        }
        if (courante is not null) yield return (courante, Matiere(courante), total, "");

        static int Matiere(string r) => int.Parse(r[..Math.Min(6, r.Length)]);
        static bool NonCodee(string r) => r is "" or "000000" or "999999" || !int.TryParse(r[..Math.Min(6, r.Length)], out _);
    }

    // Sous-traitance : référence « FFFOOO » = fournisseur (3 premiers chiffres) et opération (3 derniers)
    internal static (int Fournisseur, int Operation) FournisseurOperation(string reference)
    {
        var r = reference.PadRight(6)[..6];
        return (int.TryParse(r[..3], out var f) ? f : 0, int.TryParse(r[3..6], out var o) ? o : 0);
    }
}
