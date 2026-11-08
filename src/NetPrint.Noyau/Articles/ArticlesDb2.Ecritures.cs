using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Articles;

// =====================================================================
// Écritures SPF010 (FEN_SaisieArticle, FEN_GestionArticles) : modification des zones d'identité et de vente, clôture et
// réactivation. Une seule instruction par écriture, sans transaction (comme le WinDev) ; la modification ne s'applique que si
// les zones lues à l'ouverture n'ont pas changé (conditions dans le WHERE : pas de fenêtre entre relecture et écriture).
// =====================================================================
internal sealed partial class ArticlesDb2
{
    // Zones modifiables, dans l'ordre : colonne SPF010 et valeur tirée de la saisie
    internal static IReadOnlyList<(string Colonne, Func<ModificationArticle, object?> Valeur)> ZonesModifiables { get; } = Zones();

    private static List<(string, Func<ModificationArticle, object?>)> Zones()
    {
        var zones = new List<(string, Func<ModificationArticle, object?>)>
        {
            ("ADES", m => m.Designation), ("ARFIMP", m => m.ReferenceImprimee), ("ARFCOL", m => m.ReferenceColorimetrie),
            ("AUNITE", m => m.Unite), ("APVENT", m => m.PrixVente), ("APRVT", m => m.PrixRevient),
            // Date du prix de revient : réécrite seulement si elle a été changée (une date invalide en base reste telle quelle)
            ("ADPRAA", m => DatePrix(m, d => d.Year, "ADPRAA")), ("ADPRMM", m => DatePrix(m, d => d.Month, "ADPRMM")),
            ("ADPRJJ", m => DatePrix(m, d => d.Day, "ADPRJJ")),
            ("ASTA1", m => m.CodeStat1), ("ASTA2", m => m.CodeStat2), ("ASTA3", m => m.CodeStat3),
            ("ACNORM", m => m.Norme), ("AEAN", m => m.Ean), ("AAUTCA", m => m.AutreCode), ("AHSCODE", m => m.CodeDouanier),
            ("ANOMARC", m => m.Marche),
        };
        for (var i = 0; i < 5; i++) { var n = i; zones.Add(($"AFORM{n + 1}", m => m.Classements[n])); }
        for (var i = 0; i < ModificationArticle.LignesDescription; i++)
        {
            var n = i;
            zones.Add((ColonnesCommerciales[n], m => Ligne(m.DescriptionCommerciale, n)));
            zones.Add((ColonnesTechniques[n], m => Ligne(m.DescriptionTechnique, n)));
        }
        return zones;
    }

    private static object? DatePrix(ModificationArticle m, Func<DateOnly, int> partie, string colonne) =>
        m.DatePrixRevient == m.DatePrixRevientLue ? m.Origine.GetValueOrDefault(colonne) : m.DatePrixRevient is { } d ? partie(d) : 0;

    // Codes, comparés sans tenir compte de la casse (la saisie est mise en majuscules) ; les textes libres gardent leur casse
    private static readonly HashSet<string> Codes = ["AUNITE", "ASTA1", "ASTA2", "ASTA3", "ACNORM"];

    // Zones dont la saisie diffère de la valeur lue (aux espaces de bord près ; à la casse près pour un code : la normalisation
    // d'une zone non touchée ne la réécrit pas)
    internal static List<(string Colonne, object? Valeur)> ZonesModifiees(ModificationArticle m)
    {
        var modifiees = new List<(string, object?)>();
        foreach (var (colonne, valeur) in ZonesModifiables)
        {
            var nouvelle = valeur(m);
            var origine = m.Origine.GetValueOrDefault(colonne);
            var identique = (nouvelle, origine) switch
            {
                (string n, string o) => n == o.Trim() || Codes.Contains(colonne) && n == o.Trim().ToUpperInvariant(),
                (string n, null) => n == "",
                (null, null) => true,
                (_, null) => Convert.ToDecimal(nouvelle) == 0,
                _ => Convert.ToDecimal(nouvelle) == Convert.ToDecimal(origine),
            };
            if (!identique) modifiees.Add((colonne, nouvelle));
        }
        return modifiees;
    }

    private static string Ligne(string texte, int n) => ModificationArticle.Lignes(texte) is var l && n < l.Count ? l[n].TrimEnd() : "";

    // Saisie initialisée avec les valeurs en base ; null si l'article n'existe pas
    public async Task<ModificationArticle?> PreparerModificationAsync(int societe, string article, string indice, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"SELECT {string.Join(", ", ZonesModifiables.Select(z => z.Colonne))} FROM {Bib}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            [societe, article, indice]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        var origine = new Dictionary<string, object?>();
        for (var i = 0; i < rd.FieldCount; i++)
            origine[ZonesModifiables[i].Colonne] = rd.IsDBNull(i) ? null : rd.GetValue(i) is string s ? s.TrimEnd() : rd.GetValue(i);
        string T(string c) => Convert.ToString(origine[c])?.Trim() ?? "";
        decimal N(string c) => origine[c] is null ? 0 : Convert.ToDecimal(origine[c]);
        string Texte(string[] colonnes) => string.Join('\n', TexteSansFin([.. colonnes.Select(c => Convert.ToString(origine[c]) ?? "")]));
        var datePrix = BaseDb2.Date((int)N("ADPRAA"), (int)N("ADPRMM"), (int)N("ADPRJJ"));
        return new ModificationArticle
        {
            Article = article, Indice = indice, Origine = origine, DatePrixRevientLue = datePrix,
            Designation = T("ADES"), ReferenceImprimee = T("ARFIMP"), ReferenceColorimetrie = T("ARFCOL"), Unite = T("AUNITE"),
            PrixVente = N("APVENT"), PrixRevient = N("APRVT"),
            DatePrixRevient = datePrix,
            CodeStat1 = T("ASTA1"), CodeStat2 = T("ASTA2"), CodeStat3 = T("ASTA3"),
            Classements = [.. Enumerable.Range(1, 5).Select(i => T($"AFORM{i}"))],
            Norme = T("ACNORM"), Ean = T("AEAN"), AutreCode = T("AAUTCA"), CodeDouanier = T("AHSCODE"), Marche = T("ANOMARC"),
            DescriptionCommerciale = Texte(ColonnesCommerciales), DescriptionTechnique = Texte(ColonnesTechniques),
        };
    }

    // Seules les zones modifiées sont écrites ; false : l'article a été modifié par un autre poste depuis l'ouverture (ou n'existe plus)
    public async Task<bool> ModifierAsync(int societe, ModificationArticle m, IReadOnlyList<(string Colonne, object? Valeur)> modifiees, CancellationToken ct)
    {
        if (ZonesModifiables.Any(z => !m.Origine.ContainsKey(z.Colonne)))
            throw new InvalidOperationException("La saisie doit venir de PreparerModificationAsync (valeurs d'origine absentes).");
        if (modifiees.Count == 0) return true;
        var valeurs = new List<object?>();
        var set = new List<string>();
        foreach (var (colonne, valeur) in modifiees) { set.Add($"{colonne} = ?"); valeurs.Add(valeur); }
        valeurs.AddRange([societe, m.Article, m.Indice]);
        // Verrou optimiste : chaque zone a encore sa valeur d'origine (une zone nulle à l'origine doit l'être restée)
        var where = new List<string>();
        foreach (var (colonne, _) in ZonesModifiables)
        {
            if (m.Origine.GetValueOrDefault(colonne) is { } v) { where.Add($"{colonne} = ?"); valeurs.Add(v); }
            else where.Add($"{colonne} IS NULL");
        }
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"UPDATE {Bib}.SPF010 SET {string.Join(", ", set)} WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? AND {string.Join(" AND ", where)}",
            [.. valeurs]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // R10 : stock, réservation ou quantité commandée sur un type de stock de nature N ou C (AK00F + AG00F), ou composant (SPFNOM)
    public async Task<(bool Stock, bool Composant)> EmpechementsClotureAsync(int societe, string article, string indice, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT (SELECT COUNT(*) FROM {Bib}.AK00F K JOIN {Bib}.AG00F G ON G.RSOC = K.RSOC AND G.TSTSTO = K.PRTSTO AND G.TSPOUM IN ('N', 'C')
                    WHERE K.RSOC = ? AND K.PRREF = ? AND K.PRIND = ? AND (K.PRQENT > 0 OR K.PRQRES > 0 OR K.PRQCDE > 0)),
                   (SELECT COUNT(*) FROM {Bib}.SPFNOM N WHERE N.RSOC = ? AND N.ANCOMPA = ? AND N.ANCOMPI = ?)
            FROM SYSIBM.SYSDUMMY1
            """, [societe, article, indice, societe, article, indice]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        await rd.ReadAsync(ct);
        return (rd.Entier(0) > 0, rd.Entier(1) > 0);
    }

    // Passe le statut de « de » à « vers » ; false si l'article n'a pas (plus) le statut attendu
    public async Task<bool> ChangerStatutAsync(int societe, string article, string indice, string[] de, string vers, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"UPDATE {Bib}.SPF010 SET AREMPL = ? WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? AND AREMPL IN ({string.Join(", ", de.Select(_ => "?"))})",
            [vers, societe, article, indice, .. de]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // Codes inconnus parmi les zones modifiées : unité de vente (AA00083 'UV'), codes stat (AA00081 A1 à A3, non supprimés),
    // norme (NOR010F) ; un code déjà en base et non touché n'est pas recontrôlé
    public async Task<List<string>> CodesInconnusAsync(int societe, ModificationArticle m, ISet<string> modifiees, CancellationToken ct)
    {
        var b = Bib;
        var inconnus = new List<string>();
        await using var cnx = await OuvrirAsync(ct);
        async Task Verifier(string colonne, string valeur, string sql, string message, params object?[] valeurs)
        {
            if (valeur == "" || !modifiees.Contains(colonne)) return;
            await using var cmd = Commande(cnx, sql, valeurs);
            if (await cmd.ExecuteScalarAsync(ct) is null) inconnus.Add(message);
        }
        await Verifier("AUNITE", m.Unite, $"SELECT 1 FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND RARG = ?",
            "L'unité de vente n'existe pas.", societe, m.Unite);
        foreach (var (colonne, code, table) in new[] { ("ASTA1", m.CodeStat1, "A1"), ("ASTA2", m.CodeStat2, "A2"), ("ASTA3", m.CodeStat3, "A3") })
            await Verifier(colonne, code, $"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = ? AND RARG = ? AND TTAG <> '*'",
                $"Le code statistique {code} n'existe pas.", societe, table, code);
        await Verifier("ACNORM", m.Norme, $"SELECT 1 FROM {b}.NOR010F WHERE RSOC = ? AND NOCOD = ? FETCH FIRST 1 ROW ONLY",
            "La norme n'existe pas.", societe, m.Norme);
        return inconnus;
    }

    // DOS006.PACONT = 'O' : codes utilisés comme noms de fichier ; PANOMP '1' article et indice, '2' référence imprimée (R5)
    public async Task<(bool Controle, string Zone)> NomsDeFichierAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT PACONT, PANOMP FROM {Bib}.DOS006 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", [societe]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.Texte(0) == "O", rd.Texte(1)) : (false, "");
    }

    // PRT000P1 du programme SPF010 pour le profil, sinon pour son groupe (AI00F) ; null : aucun paramétrage
    public async Task<IReadOnlyList<string>?> OptionsDroitsAsync(string profil, CancellationToken ct)
    {
        profil = profil.ToUpperInvariant();
        const string options = "AOPT01, AOPT02, AOPT03, AOPT04";
        await using var cnx = await OuvrirAsync(ct);
        static async Task<List<string>?> Lire(OdbcCommand cmd, CancellationToken ct)
        {
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            return await rd.ReadAsync(ct) ? [.. Enumerable.Range(0, 4).Select(rd.Texte)] : null;
        }
        await using (var cmd = Commande(cnx, $"SELECT {options} FROM {Bib}.PRT000P1 WHERE APGM = 'SPF010' AND AUSR = ? FETCH FIRST 1 ROW ONLY", [profil]))
            if (await Lire(cmd, ct) is { } u) return u;
        string groupe;
        await using (var cmd = Commande(cnx, $"SELECT AGROUP FROM {Bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY", [profil]))
            groupe = Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
        if (groupe == "") return null;
        await using (var cmd = Commande(cnx, $"SELECT {options} FROM {Bib}.PRT000P1 WHERE APGM = 'SPF010' AND AGROUP = ? FETCH FIRST 1 ROW ONLY", [groupe]))
            return await Lire(cmd, ct);
    }
}
