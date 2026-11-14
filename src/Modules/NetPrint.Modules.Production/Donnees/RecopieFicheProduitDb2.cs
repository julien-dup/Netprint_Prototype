using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Recopie de la fiche produit (MOD010 et ses tables) dans un OF ouvert, dans la transaction de l'ouverture (DOS500 SPValMod,
// création depuis un dossier temporaire avec une fiche produit ; lot P2c) :
//   - données variables MOD071 → AB0071 ; constantes MOD070 → AB007 (type de produit de la catégorie) ;
//   - texte du produit MOD031 → texte libre AB0014, une ligne par ligne du texte, coupée à 74 caractères ;
//   - éléments MOD020 → AB003 (papier, formats, couleurs, outil, pages au moins 1, fond / dégradé / provenance par défaut
//     du type de produit AA0002), libellés de coloris → AB0031, outils → AB003C. Avec un outil (FOU001) : section de l'outil
//     si l'élément n'en a pas, poses = poses en laize × poses au développé, laize de tirage = laize utile + 2 bords (AA000J),
//     hauteur de tirage = poses au développé × pas. Si un devis accompagne la fiche, gâches de ses éléments (D60001).
//   Les éléments sont ensuite recalculés pour la quantité de l'OF (SPRECE, RecalculElementsDb2).
// ÉCARTS (le RPG gardait les valeurs de l'élément précédent, zones non alimentées) : idem, pliage, sens, épaisseur repris de la
// fiche (idem 1 s'il est nul, sinon 0 tour au recalcul) ; unité de stock du papier (B7000F.FSUS) pour que la quantité soit
// calculée ; section de chaque élément, pas celle du premier ; sans outil trouvé, poses et formats de tirage à 0.
// =====================================================================
internal static class RecopieFicheProduitDb2
{
    public static async Task RecopierAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int fiche, int numero, string cle,
        string categorie, (int Numero, int Version, int Hypothese)? devis, CancellationToken ct)
    {
        Task<System.Data.Common.DbDataReader> Lire(string sql, params object?[] valeurs) => Db2Production.Lire(cnx, tx, sql, ct, valeurs);
        Dictionary<string, object?> Ligne(params (string, object?)[] v) =>
            new(v.Select(x => KeyValuePair.Create(x.Item1, x.Item2)).Concat([KeyValuePair.Create<string, object?>("RSOC", societe),
                KeyValuePair.Create<string, object?>("RDOSS", numero)]));

        // Données variables
        await using (var rd = await Lire($"SELECT {string.Join(", ", Enumerable.Range(1, 24).Select(i => $"M7LB{i:00}"))} FROM {b}.MOD071 WHERE RSOC = ? AND RMODEL = ?",
                         societe, fiche))
            if (await rd.ReadAsync(ct))
            {
                var l = Ligne(("F7DCLE", cle));
                for (var i = 0; i < 24; i++) l[$"F7LB{i + 1:00}"] = rd.Texte(i);
                await TablesDb2.InsererAsync(cnx, tx, b, "AB0071", l, ct);
            }

        // Constantes de fabrication
        var typeProduit = "";
        await using (var rd = await Lire($"SELECT TTYPDT FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ?", societe, categorie))
            if (await rd.ReadAsync(ct)) typeProduit = rd.Texte(0);
        await using (var rd = await Lire($"SELECT M7EMBP, M7KRAF, M7THER, M7CART, M7PALT, M7DIV, M7PDSU FROM {b}.MOD070 WHERE RSOC = ? AND RMODEL = ?", societe, fiche))
            if (await rd.ReadAsync(ct))
                await TablesDb2.InsererAsync(cnx, tx, b, "AB007", Ligne(("F7DCLE", cle), ("F7TYPD", typeProduit), ("F7EMBP", rd.Nombre(0)),
                    ("F7KRAF", rd.Texte(1)), ("F7THER", rd.Texte(2)), ("F7CART", rd.Nombre(3)), ("F7PALT", rd.Texte(4)), ("F7DIV", rd.Texte(5)),
                    ("F7PDSU", rd.Nombre(6))), ct);

        // Texte du produit → texte libre
        string? texte = null;
        await using (var rd = await Lire($"SELECT M3TXT FROM {b}.MOD031 WHERE RSOC = ? AND RMODEL = ?", societe, fiche))
            if (await rd.ReadAsync(ct)) texte = rd.Texte(0);
        var n = 0;
        foreach (var ligne in DecouperTexte(texte ?? ""))
            await TablesDb2.InsererAsync(cnx, tx, b, "AB0014", Ligne(("F14CLE", cle), ("F14LIG", ++n), ("F14TXT", ligne)), ct);

        // Valeurs par défaut du type de produit (catégorie, sinon catégorie blanche)
        string fond = "", degrade = "", provenance = "";
        decimal tauxFond = 0, tauxDegrade = 0;
        await using (var rd = await Lire($"""
            SELECT VDFONP, VDDG, VDTFON, VDPROV, VDTDG FROM {b}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT IN (?, ' ')
            ORDER BY CASE WHEN RCAT = ? THEN 0 ELSE 1 END FETCH FIRST 1 ROW ONLY
            """, societe, typeProduit, categorie, categorie))
            if (await rd.ReadAsync(ct)) (fond, degrade, tauxFond, provenance, tauxDegrade) = (rd.Texte(0), rd.Texte(1), rd.Nombre(2), rd.Texte(3), rd.Nombre(4));

        decimal gacheDevis = 0;
        if (devis is { } d)
            await using (var rd = await Lire($"SELECT DETXGA FROM {b}.D5000F WHERE RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ?",
                             societe, d.Numero, d.Version, d.Hypothese))
                if (await rd.ReadAsync(ct)) gacheDevis = rd.Nombre(0);

        // Éléments, avec l'outil et la section de chacun
        var elements = new List<Dictionary<string, object?>>();
        // Outil : la première fiche de ce n° dans l'ordre d'écriture (CHAIN du RPG) ; bord de la section retenue ; gâches de l'élément
        // de même n° du devis éventuel. Éléments seulement (n° < 31, comme la lecture de la fiche par les devis).
        await using (var rd = await Lire($"""
            SELECT e.*, p.FSUS AS P_FSUS, o.OMAC AS O_MAC, o.OPOLZE AS O_POLZE, o.OPODVL AS O_PODVL, o.OLZUTI AS O_LZUTI, o.OPAS AS O_PAS,
                   CASE WHEN o.ONOUT IS NULL THEN 0 ELSE 1 END AS O_TROUVE, COALESCE(s.MTBOFL, 0) AS S_BORD,
                   COALESCE(g.DDGACV, 0) AS G_GACV, COALESCE(g.DDNTRG, 0) AS G_NTRG
            FROM {b}.MOD020 e
            LEFT OUTER JOIN {b}.B7000F p ON p.RSOC = e.RSOC AND p.RPAPIE = e.M2PAP
            LEFT OUTER JOIN LATERAL (SELECT f.OMAC, f.OPOLZE, f.OPODVL, f.OLZUTI, f.OPAS, f.ONOUT FROM {b}.FOU001P f
                                     WHERE f.RSOC = e.RSOC AND f.ONOUT = e.M2NOUT AND e.M2NOUT > 0 ORDER BY RRN(f) FETCH FIRST 1 ROW ONLY) o ON 1 = 1
            LEFT OUTER JOIN {b}.AA000J s ON s.RSOC = e.RSOC AND o.ONOUT IS NOT NULL
                 AND s.RSECT = CASE WHEN e.M2SECT <> ' ' THEN e.M2SECT ELSE o.OMAC END
            LEFT OUTER JOIN {b}.D60001 g ON g.RSOC = e.RSOC AND g.RCOUT = 'C' AND g.RDEV = ? AND g.RVERS = ? AND g.RHYPO = ? AND g.RELMT = e.M2LIG
            WHERE e.RSOC = ? AND e.RMODEL = ? AND e.M2LIG < 31 ORDER BY e.M2LIG
            """, devis?.Numero ?? 0, devis?.Version ?? 0, devis?.Hypothese ?? 0, societe, fiche))
            while (await rd.ReadAsync(ct))
                elements.Add(Enumerable.Range(0, rd.FieldCount).ToDictionary(rd.GetName, i => rd.IsDBNull(i) ? null : rd.GetValue(i),
                    StringComparer.OrdinalIgnoreCase));

        foreach (var e in elements)
        {
            string T(string c) => Convert.ToString(e[c])?.TrimEnd() ?? "";
            decimal N(string c) => e[c] is null ? 0 : Convert.ToDecimal(e[c]);
            var element = (int)N("M2LIG");
            var outil = N("O_TROUVE") == 1;
            var section = T("M2SECT") != "" ? T("M2SECT") : outil ? T("O_MAC") : "";
            var (poses, laize, hauteur) = outil ? Outil(N("O_POLZE"), N("O_PODVL"), N("O_LZUTI"), N("O_PAS"), N("S_BORD")) : (0m, 0m, 0m);
            decimal gache = 0, gacheFixe = 0;
            if (devis is not null)
            {
                (gache, gacheFixe) = (N("G_GACV"), N("G_NTRG"));
                if (gache == 0 && gacheDevis > 0) gache = gacheDevis;
            }

            await TablesDb2.InsererAsync(cnx, tx, b, "AB003", Ligne(
                ("F3DCLE", cle), ("F3LIG", element), ("F3PAP", N("M2PAP")), ("F3US", T("P_FSUS")), ("F3WRES", "N"), ("F3WCDE", "N"),
                ("F3DESI", T("M2DESI")), ("F3SORT", T("M2SORT")), ("F3SSOR", T("M2SSOR")), ("F3COUL", T("M2COUL")), ("F3GRAM", N("M2GRAM")),
                ("F3LRFP", N("M2LRFP")), ("F3HAFP", N("M2HAFP")), ("F3FOUB", N("M2HAFP") > 0 ? "F" : "B"), ("F3BCK", T("M2BCK")),
                ("F3CRO", N("M2CRO")), ("F3CVO", N("M2CVO")), ("F3CBAS", N("M2CBAS")), ("F3CCR", T("M2CCR")), ("F3CCV", T("M2CCV")),
                ("F3LRFF", N("M2LRFF")), ("F33CFF", N("M23CFF")), ("F3HAFF", N("M2HAFF")), ("F3PAGE", N("M2PAGE") == 0 ? 1 : N("M2PAGE")),
                ("F3IDEM", N("M2IDEM") > 0 ? N("M2IDEM") : 1), ("F3PLI", T("M2PLI")), ("F3SENS", T("M2SENS")), ("F3EPAIS", N("M2EPAIS")), ("F3UNEPAI", T("M2UNEPAI")),
                ("F3FOND", fond), ("F3DOUG", degrade), ("F3TFON", tauxFond), ("F3PROV", provenance), ("F3TDG", tauxDegrade), ("F3VIR", "N"),
                ("F3SECP", section), ("F3POSE", poses), ("F3LRFT", laize), ("F3HAFT", hauteur), ("F3GACV", gache), ("F3NTRG", gacheFixe)), ct);
            await TablesDb2.InsererAsync(cnx, tx, b, "AB0031", Ligne(("F3DCLE", cle), ("F3LIG", element), ("F3LBR1", T("M2LBR1")),
                ("F3LBR2", T("M2LBR2")), ("F3LBV1", T("M2LBV1")), ("F3LBV2", T("M2LBV2"))), ct);
            await TablesDb2.InsererAsync(cnx, tx, b, "AB003C", Ligne(("F3DCLE", cle), ("F3LIG", element), ("F3NOUT", N("M2NOUT")),
                ("F3NOU1", N("M2NOU1")), ("F3NOU2", N("M2NOU2"))), ct);
        }
    }

    // Outil : poses = en laize × au développé (3,0) ; laize de tirage = laize utile + 2 bords (4,0) ; hauteur = développé × pas (4,0)
    internal static (decimal Poses, decimal Laize, decimal Hauteur) Outil(decimal posesLaize, decimal posesDeveloppe, decimal laizeUtile, decimal pas,
        decimal bord) =>
        (posesLaize * posesDeveloppe % 1000, (laizeUtile + 2 * bord) % 10000, Math.Truncate(posesDeveloppe * pas) % 10000);

    // Texte du produit (lignes séparées par CR LF) → lignes de texte libre : lignes vides ignorées, coupées à 74 caractères (SPTXTPR)
    internal static IEnumerable<string> DecouperTexte(string texte)
    {
        foreach (var brute in texte.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u0085', '\n').Split('\n'))
        {
            var ligne = brute.TrimEnd();
            for (var i = 0; i < ligne.Length; i += 74)
                yield return ligne.Substring(i, Math.Min(74, ligne.Length - i));
        }
    }
}
