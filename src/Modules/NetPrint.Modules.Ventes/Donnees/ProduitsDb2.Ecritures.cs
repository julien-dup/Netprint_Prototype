using System.Data.Odbc;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Écritures MOD010 (FEN_SaisieProduit, FEN_GestionProduits) : modification de la partie commerciale, clôture (MTAG = '*', R14) et
// réactivation. Une instruction par écriture ; seules les zones changées sont écrites, et seulement si les zones lues à
// l'ouverture n'ont pas changé (verrou optimiste dans le WHERE).
// =====================================================================
internal sealed partial class ProduitsDb2
{
    internal static IReadOnlyList<(string Colonne, Func<ModificationProduit, object?> Valeur)> ZonesModifiables { get; } =
    [
        ("MGEN", m => m.CompteGeneral ?? 0), ("MCLI", m => m.CompteClient ?? 0), ("MCAT", m => m.Categorie), ("MSCAT", m => m.SousCategorie),
        ("MDES1", m => m.Designation1), ("MDES2", m => m.Designation2), ("MLRFF", m => m.LargeurFini), ("MHAFF", m => m.HauteurFini),
        ("M3CFF", m => m.TroisiemeCote), ("MLRFA", m => m.LargeurOuvert), ("MHAFA", m => m.HauteurOuvert), ("MCODHT", m => m.Unite),
        ("MNCAH", m => m.CahiersFeuillets), ("MNEXL", m => m.ExemplairesLiasse), ("MSENS", m => m.SensEnroulement),
        ("MDEV", m => m.Devis ?? 0), ("MVERS", m => m.Version), ("MHYP", m => m.Hypothese), ("MNSPEC", m => m.FicheSpecification),
        ("MDESPE", m => m.SpecificationEnvoyee is { } d ? BaseDb2.AAAAMMJJ(d) : 0),
        ("MDVSPE", m => m.SpecificationValidee is { } d ? BaseDb2.AAAAMMJJ(d) : 0),
        ("MCSPEC", m => m.CommentaireSpecification), ("MMODLE", m => m.ModeleEtiquette), ("MINIT", m => m.Fabricant),
    ];

    // Saisie initialisée avec le produit ; null s'il n'existe pas. Cloture : produit clôturé (non modifiable)
    public async Task<(ModificationProduit Saisie, bool Cloture)?> PreparerModificationAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"SELECT {string.Join(", ", ZonesModifiables.Select(z => z.Colonne))}, MTAG FROM {Bib}.MOD010 WHERE RSOC = ? AND RMODEL = ?", [societe, numero]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        var o = new Dictionary<string, object?>();
        for (var i = 0; i < ZonesModifiables.Count; i++)
            o[ZonesModifiables[i].Colonne] = rd.IsDBNull(i) ? null : rd.GetValue(i) is string s ? s.TrimEnd() : rd.GetValue(i);
        string T(string c) => Convert.ToString(o[c])?.Trim() ?? "";
        decimal N(string c) => o[c] is null ? 0 : Convert.ToDecimal(o[c]);
        int E(string c) => (int)N(c);
        var saisie = new ModificationProduit
        {
            Numero = numero, Origine = o,
            CompteGeneral = E("MGEN") == 0 ? null : E("MGEN"), CompteClient = E("MCLI") == 0 ? null : E("MCLI"),
            Categorie = T("MCAT"), SousCategorie = T("MSCAT"), Designation1 = T("MDES1"), Designation2 = T("MDES2"),
            LargeurFini = N("MLRFF"), HauteurFini = N("MHAFF"), TroisiemeCote = N("M3CFF"), LargeurOuvert = N("MLRFA"), HauteurOuvert = N("MHAFA"),
            Unite = T("MCODHT"), CahiersFeuillets = E("MNCAH"), ExemplairesLiasse = E("MNEXL"), SensEnroulement = T("MSENS"),
            Devis = E("MDEV") == 0 ? null : E("MDEV"), Version = E("MVERS"), Hypothese = E("MHYP"), FicheSpecification = T("MNSPEC"),
            SpecificationEnvoyee = BaseDb2.DateAAAAMMJJ(E("MDESPE")), SpecificationValidee = BaseDb2.DateAAAAMMJJ(E("MDVSPE")),
            CommentaireSpecification = T("MCSPEC"), ModeleEtiquette = T("MMODLE"), Fabricant = T("MINIT"),
        };
        return (saisie, rd.Texte(ZonesModifiables.Count) == "*");
    }

    // Codes, comparés sans tenir compte de la casse (la saisie est mise en majuscules) ; les textes libres gardent leur casse
    private static readonly HashSet<string> Codes = ["MCAT", "MSCAT", "MCODHT", "MSENS", "MINIT"];

    // Zones dont la saisie diffère de la valeur lue (aux espaces de bord près ; à la casse près pour un code). Une date en base
    // invalide (lue nulle) n'est réécrite que si l'utilisateur en saisit une.
    internal static List<(string Colonne, object? Valeur)> ZonesModifiees(ModificationProduit m)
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
                (_, null) => Convert.ToDecimal(nouvelle) == 0,
                // Date non saisie (0) alors qu'une valeur invalide est en base : laissée telle quelle
                (int date, _) when date == 0 && colonne is "MDESPE" or "MDVSPE"
                    && BaseDb2.DateAAAAMMJJ((int)Convert.ToDecimal(origine)) is null => true,
                _ => Convert.ToDecimal(nouvelle) == Convert.ToDecimal(origine),
            };
            if (!identique) modifiees.Add((colonne, nouvelle));
        }
        return modifiees;
    }

    // false : le produit a été modifié par un autre poste depuis l'ouverture, ou clôturé entre-temps
    public async Task<bool> ModifierAsync(int societe, ModificationProduit m, IReadOnlyList<(string Colonne, object? Valeur)> modifiees, CancellationToken ct)
    {
        if (ZonesModifiables.Any(z => !m.Origine.ContainsKey(z.Colonne)))
            throw new InvalidOperationException("La saisie doit venir de PreparerModificationAsync (valeurs d'origine absentes).");
        if (modifiees.Count == 0) return true;
        var valeurs = new List<object?>();
        var set = new List<string>();
        foreach (var (colonne, valeur) in modifiees) { set.Add($"{colonne} = ?"); valeurs.Add(valeur); }
        valeurs.AddRange([societe, m.Numero]);
        var where = new List<string>();
        foreach (var (colonne, _) in ZonesModifiables)
        {
            if (m.Origine.GetValueOrDefault(colonne) is { } v) { where.Add($"{colonne} = ?"); valeurs.Add(v); }
            else where.Add($"{colonne} IS NULL");
        }
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"UPDATE {Bib}.MOD010 SET {string.Join(", ", set)} WHERE RSOC = ? AND RMODEL = ? AND MTAG <> '*' AND {string.Join(" AND ", where)}",
            [.. valeurs]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // MTAG : '*' clôturé, blanc actif ; false si le produit n'a pas (plus) l'état attendu
    public async Task<bool> ChangerEtatAsync(int societe, int numero, bool cloturer, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"UPDATE {Bib}.MOD010 SET MTAG = ? WHERE RSOC = ? AND RMODEL = ? AND {(cloturer ? "MTAG <> '*'" : "MTAG = '*'")}",
            [cloturer ? "*" : " ", societe, numero]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // Contrôles d'existence des zones changées (FEN_SaisieProduit.Controle) ; premier message d'erreur, ou null
    public async Task<string?> ControlerReferencesAsync(int societe, ModificationProduit m, ISet<string> modifiees, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        async Task<bool> Existe(string sql, params object?[] valeurs)
        {
            await using var cmd = Commande(cnx, sql, valeurs);
            return await cmd.ExecuteScalarAsync(ct) is not null;
        }
        if ((modifiees.Contains("MGEN") || modifiees.Contains("MCLI"))
            && !await Existe($"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND CTAG <> '*'", societe, m.CompteGeneral, m.CompteClient))
            return "Le client n'existe pas.";
        if (modifiees.Contains("MCAT") && !await Existe($"SELECT 1 FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ? AND TTAG <> '*'", societe, m.Categorie))
            return "La catégorie n'existe pas.";
        if ((modifiees.Contains("MCAT") || modifiees.Contains("MSCAT"))
            && !await Existe($"SELECT 1 FROM {b}.AE0003 WHERE RSOC = ? AND RCAT = ? AND RSCAT = ? AND TTAG <> '*'", societe, m.Categorie, m.SousCategorie))
            return "La sous-catégorie n'existe pas.";
        if (modifiees.Contains("MINIT") && m.Fabricant != ""
            && !await Existe($"SELECT 1 FROM {b}.AI00F WHERE ACINI = ? AND ACFAB = 'O' FETCH FIRST 1 ROW ONLY", m.Fabricant))
            return "Le fabricant n'existe pas.";
        if (modifiees.Contains("MMODLE") && m.ModeleEtiquette != ""
            && !await Existe($"SELECT 1 FROM {b}.ETI010 WHERE RSOC = ? AND EMMODL = ? FETCH FIRST 1 ROW ONLY", societe, m.ModeleEtiquette))
            return "Ce modèle d'étiquette n'existe pas.";
        if (modifiees.Contains("MSENS") && m.SensEnroulement != ""
            && !await Existe($"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'LS' AND RARG = ?", societe, m.SensEnroulement))
            return "Le sens d'enroulement n'existe pas.";
        if ((modifiees.Contains("MDEV") || modifiees.Contains("MVERS") || modifiees.Contains("MHYP")) && m.Devis is > 0
            && !await Existe($"SELECT 1 FROM {b}.D5000F WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? FETCH FIRST 1 ROW ONLY",
                societe, m.Devis, m.Version, m.Hypothese))
            return "Le n° de devis n'existe pas.";
        return null;
    }

    // Nature de fabrication d'une catégorie (AA0009.TNATD) ; vide si la catégorie n'existe pas
    public async Task<string> NatureFabricationAsync(int societe, string categorie, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT TNATD FROM {Bib}.AA0009 WHERE RSOC = ? AND RCAT = ?", [societe, categorie]);
        return Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
    }

    // PRT000P1 du programme MOD500 pour le profil, sinon pour son groupe (AI00F) ; null : aucun paramétrage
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
        await using (var cmd = Commande(cnx, $"SELECT {options} FROM {Bib}.PRT000P1 WHERE APGM = 'MOD500' AND AUSR = ? FETCH FIRST 1 ROW ONLY", [profil]))
            if (await Lire(cmd, ct) is { } u) return u;
        string groupe;
        await using (var cmd = Commande(cnx, $"SELECT AGROUP FROM {Bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY", [profil]))
            groupe = Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
        if (groupe == "") return null;
        await using (var cmd = Commande(cnx, $"SELECT {options} FROM {Bib}.PRT000P1 WHERE APGM = 'MOD500' AND AGROUP = ? AND AUSR = ' ' FETCH FIRST 1 ROW ONLY", [groupe]))
            return await Lire(cmd, ct);
    }
}
