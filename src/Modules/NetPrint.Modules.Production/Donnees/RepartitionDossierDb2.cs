using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Répartition des articles par planche (DOSREP) : ABREPE / ABREPD, articles AB0020 + SPF010, paramètres DOS005 / AA0009 / AA0002,
// étude ETU010E / ETU010D (et celle du devis, D5000F), textes de process ABPRC ; enregistrée en une transaction
internal sealed class RepartitionDossierDb2(IConfiguration config)
{
    private const int N = RepartitionDossierService.Planches;
    private string Bib => BaseDb2.Bibliotheque(config);

    // Noms des colonnes par planche n (1 à 15) : LRPOS1…LRPOS9 puis LRPO10…LRPO15 ; LRCO01…LRCO15
    internal static string Col(string court, string long9, int n) => n <= 9 ? $"{long9}{n}" : $"{court}{n}";
    internal static string Col2(string prefixe, int n) => $"{prefixe}{n:00}";

    internal sealed record EtudeImposition(bool Soldee, int Dossier, string CleDossier, bool ArticleInexistant,
        IReadOnlyList<PlancheRepartition> Planches, IReadOnlyDictionary<string, int[]> Poses);

    public async Task<RepartitionLue?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return await LireDansAsync(cnx, null, Bib, societe, numero, cle, representant, ct);
    }

    internal static async Task<RepartitionLue?> LireDansAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        int? representant, CancellationToken ct)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        string designation, categorie;
        bool solde;
        int devis, version, hypothese;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT a.CCDES1, a.CCTAGS, a.CCAT, a.CCDEV, a.CCVERS, a.CCHYP FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (designation, solde, categorie, devis, version, hypothese) = (rd.Texte(0), rd.Texte(1) != "", rd.Texte(2), rd.Entier(3), rd.Entier(4), rd.Entier(5));
        }

        async Task<string?> Texte(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
            return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
        }
        async Task<int> Entier(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
            return await rd.ReadAsync(ct) ? rd.Entier(0) : 0;
        }

        // Paramètres : DOS005 (process, matière ignorée), TPOPT1 du type de produit de la catégorie (catégorie, sinon blanche)
        bool avecProcess = false, ignorerMatiere = false;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PPROCES, PIGNOR FROM {b}.DOS005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (avecProcess, ignorerMatiere) = (rd.Texte(0) == "O", rd.Texte(1) == "O");
        var options = "";
        if (await Texte($"SELECT TTYPDT FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ?", societe, categorie) is { } typeProduit)
            options = await Texte($"SELECT TPOPT1 FROM {b}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT = ?", societe, typeProduit, categorie)
                      ?? await Texte($"SELECT TPOPT1 FROM {b}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT = ?", societe, typeProduit, " ") ?? "";
        options = options.PadRight(9);
        var controleBox = await Texte($"SELECT PUBOX FROM {b}.DOS006 WHERE RSOC = ?", societe) == "1";
        var parametres = new ParametresRepartition(avecProcess, options[7] == 'O', options[8] == '1', !ignorerMatiere, controleBox);

        var etudeDevis = devis == 0 ? 0 : await Entier($"""
            SELECT DEETUD FROM {b}.D5000F WHERE RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ?
            """, societe, devis, version, hypothese);
        int? etude = null;
        var exportee = false;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT RETUDE, ETEXP FROM {b}.ETU010E WHERE RSOC = ? AND ETDOSS = ? AND ETDCLE = ? ORDER BY RETUDE FETCH FIRST 1 ROW ONLY
            """, ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) (etude, exportee) = (rd.Entier(0), rd.Texte(1) == "O");
        var textes = new HashSet<int>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT DISTINCT FPROCESS FROM {b}.ABPRC WHERE RSOC = ? AND RDOSS = ? AND FDCLE = ?",
                         ct, societe, numero, cle))
            while (await rd.ReadAsync(ct)) textes.Add(rd.Entier(0));

        var saisie = new SaisieRepartition { Etude = etude };
        var colonnes = string.Join(", ", Enumerable.Range(1, N).Select(n =>
            $"{Col("LRPO", "LRPOS", n)}, {Col2("LRCO", n)}, {Col2("LRFD", n)}, {Col2("LPRC", n)}"));
        var reservation = 0;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT {colonnes}, LRRESM FROM {b}.ABREPE WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?",
                         ct, societe, numero, cle))
            if (await rd.ReadAsync(ct))
            {
                reservation = rd.Entier(4 * N);
                for (var n = 0; n < N; n++)
                    saisie.Planches[n] = new PlancheRepartition
                    {
                        Poses = Nul(rd.Entier(4 * n)), Code = rd.Texte(4 * n + 1), Forme = Nul(rd.Entier(4 * n + 2)), Process = Nul(rd.Entier(4 * n + 3)),
                    };
            }

        // Articles en stock du dossier, regroupés par article + indice sur leur 1re ligne (SPCHAR)
        var parArticle = new Dictionary<string, LigneRepartition>();
        var matieres = new Dictionary<int, (int Matiere, int Emballage)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT l.LALIG, TRIM(l.LAART), TRIM(l.LAIND), l.LAQTEC, COALESCE(TRIM(s.ADES), ''), COALESCE(TRIM(s.ARFIMP), ''), s.AMATUC, s.AEMBP
            FROM {b}.AB0020 l JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ASTK = 'O' AND s.AOPT6 <> 'O'
            WHERE l.RSOC = ? AND l.RDOSS = ? AND l.LADCLE = ? AND l.LAQTEC > 0 ORDER BY l.LALIG
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
            {
                var cleArticle = RepartitionDossierService.CleArticle(rd.Texte(1), rd.Texte(2));
                if (parArticle.TryGetValue(cleArticle, out var deja)) { deja.Quantite += (long)rd.Nombre(3); continue; }
                var l = new LigneRepartition
                {
                    Ligne = rd.Entier(0), Article = rd.Texte(1), Indice = rd.Texte(2), Quantite = (long)rd.Nombre(3), Designation = rd.Texte(4),
                    ReferenceImprimee = rd.Texte(5),
                };
                matieres[l.Ligne] = (rd.Entier(6), rd.Entier(7));
                parArticle[cleArticle] = l;
                saisie.Lignes.Add(l);
            }
        var poses = string.Join(", ", Enumerable.Range(1, N).Select(n => Col("LDPO", "LDPOS", n)));
        var repartition = new Dictionary<int, (int Matiere, int Emballage, int[] Poses)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT LALIG, LDMATU, LDEMBP, {poses} FROM {b}.ABREPD WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
                repartition[rd.Entier(0)] = (rd.Entier(1), rd.Entier(2), [.. Enumerable.Range(0, N).Select(n => rd.Entier(3 + n))]);
        foreach (var l in saisie.Lignes)
        {
            var (matiereArticle, emballageArticle) = matieres[l.Ligne];
            var r = repartition.TryGetValue(l.Ligne, out var lue) ? lue : (Matiere: 0, Emballage: 0, Poses: new int[N]);
            l.MatiereUc = ignorerMatiere ? RepartitionDossierService.SansForme : r.Matiere != 0 ? r.Matiere : matiereArticle;
            l.EmballagePar = r.Emballage != 0 ? r.Emballage : emballageArticle;
            for (var n = 0; n < N; n++) l.Poses[n] = Nul(r.Poses[n]);
        }
        // Réservation d'emballage : lignes entamées ou soldées figées ; libellés des matières
        if (!ignorerMatiere)
        {
            if (reservation != 0)
                await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT RDLIG FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ? AND (RDQSOR <> 0 OR RDSOLD = 'S')",
                                 ct, societe, reservation))
                    while (await rd.ReadAsync(ct))
                        if (saisie.Lignes.FirstOrDefault(x => x.Ligne == rd.Entier(0)) is { } figee) figee.ReservationFigee = true;
            var codes = saisie.Lignes.Where(l => l.MatiereUc is > 0 and not RepartitionDossierService.MatiereIgnoree).Select(l => l.MatiereUc).Distinct().ToList();
            var noms = new Dictionary<int, string>();
            foreach (var lot in codes.Chunk(200))
                await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT RMATIE, TRIM(GNOM) FROM {b}.C000F WHERE RSOC = ? AND RMATIE IN ({string.Join(", ", lot.Select(_ => "?"))})",
                                 ct, [societe, .. lot.Cast<object?>()]))
                    while (await rd.ReadAsync(ct)) noms[rd.Entier(0)] = rd.Texte(1);
            foreach (var l in saisie.Lignes) l.LibelleMatiere = noms.GetValueOrDefault(l.MatiereUc, "");
        }
        var importDisponible = await Texte($"SELECT 'O' FROM {b}.TABREPE WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? FETCH FIRST 1 ROW ONLY",
            societe, numero, cle) is not null;
        return new RepartitionLue(numero, cle, designation, solde, false, parametres, etudeDevis == 0 ? null : etudeDevis, exportee, textes, saisie, "",
            importDisponible);
    }

    private static int? Nul(int v) => v == 0 ? null : v;

    // Matières connues (C000F)
    public async Task<IReadOnlySet<int>> MatieresAsync(int societe, IEnumerable<int> matieres, CancellationToken ct)
    {
        var connues = new HashSet<int>();
        var codes = matieres.Distinct().ToList();
        if (codes.Count == 0) return connues;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        foreach (var lot in codes.Chunk(200))
        {
            await using var rd = await Db2Production.Lire(cnx, null, $"SELECT RMATIE FROM {Bib}.C000F WHERE RSOC = ? AND RMATIE IN ({string.Join(", ", lot.Select(_ => "?"))})",
                ct, [societe, .. lot.Cast<object?>()]);
            while (await rd.ReadAsync(ct)) connues.Add(rd.Entier(0));
        }
        return connues;
    }

    // BOX de la fiche de composition de chaque ligne du dossier (AFC020, la plus récente) et liens forme / BOX (FDD020) des formes
    public async Task<(IReadOnlyDictionary<int, string>, IReadOnlySet<(string Box, int Forme)>)> BoxAsync(int societe, int numero, string cle,
        IEnumerable<int> formes, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var boxes = new Dictionary<int, string>();
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT f.LALIG, TRIM(f.FCBOX) FROM {Bib}.AFC020 f
            JOIN {Bib}.AB0020 l ON l.RSOC = f.RSOC AND l.RDOSS = f.FCDOSS AND l.LADCLE = f.FCDCLE AND l.LALIG = f.LALIG
            JOIN {Bib}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ANFICO = f.RNFICO
            WHERE f.RSOC = ? AND f.FCDOSS = ? AND f.FCDCLE = ? ORDER BY f.FDCREA
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct)) boxes[rd.Entier(0)] = rd.Texte(1);
        var liens = new HashSet<(string, int)>();
        var codes = formes.Distinct().ToList();
        foreach (var lot in codes.Chunk(200))
        {
            await using var rd = await Db2Production.Lire(cnx, null, $"SELECT TRIM(FLBOX), FDFORME FROM {Bib}.FDD020 WHERE RSOC = ? AND FDFORME IN ({string.Join(", ", lot.Select(_ => "?"))})",
                ct, [societe, .. lot.Cast<object?>()]);
            while (await rd.ReadAsync(ct)) liens.Add((rd.Texte(0), rd.Entier(1)));
        }
        return (boxes, liens);
    }

    // Répartition préparée (TABREPE / TABREPD, SPCHA2) appliquée aux lignes du dossier : planches de l'en-tête, poses des lignes de
    // même n° (LALIG) ; une ligne préparée qui n'est pas la 1re ligne d'un article affiché est ignorée (le prototype regroupe les articles)
    public async Task<SaisieRepartition?> ImportAsync(int societe, int numero, string cle, SaisieRepartition actuelle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var s = actuelle.Copier();
        var colonnes = string.Join(", ", Enumerable.Range(1, N).Select(n => $"{Col("LRPO", "LRPOS", n)}, {Col2("LRCO", n)}, {Col2("LRFD", n)}"));
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT {colonnes} FROM {b}.TABREPE WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?",
                         ct, societe, numero, cle))
        {
            if (!await rd.ReadAsync(ct)) return null;
            for (var n = 0; n < N; n++)
                (s.Planches[n].Poses, s.Planches[n].Code, s.Planches[n].Forme) = (Nul(rd.Entier(3 * n)), rd.Texte(3 * n + 1), Nul(rd.Entier(3 * n + 2)));
        }
        // Comme SPCHA2, seules les lignes préparées portent des poses : les autres repartent de zéro
        foreach (var l in s.Lignes) l.Poses = new int?[N];
        var poses = string.Join(", ", Enumerable.Range(1, N).Select(n => Col("LDPO", "LDPOS", n)));
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT LALIG, LDMATU, LDEMBP, {poses} FROM {b}.TABREPD WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? ORDER BY LALIGXL
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
            {
                if (s.Lignes.FirstOrDefault(l => l.Ligne == rd.Entier(0)) is not { } l) continue;
                if (!l.ReservationFigee && rd.Entier(1) != 0) (l.MatiereUc, l.EmballagePar) = (rd.Entier(1), rd.Entier(2));
                for (var n = 0; n < N; n++) l.Poses[n] = Nul(rd.Entier(3 + n));
            }
        s.DepuisImport = true;
        return s;
    }

    public async Task<EtudeImposition?> EtudeAsync(int societe, int etude, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var colonnes = string.Join(", ", Enumerable.Range(1, N).Select(n => $"{Col("ETPO", "ETPOS", n)}, {Col2("ETCO", n)}, {Col2("ETFD", n)}"));
        EtudeImposition e;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT ETSOLD, ETDOSS, ETDCLE, {colonnes} FROM {b}.ETU010E WHERE RSOC = ? AND RETUDE = ?
            """, ct, societe, etude))
        {
            if (!await rd.ReadAsync(ct)) return null;
            e = new EtudeImposition(rd.Texte(0) == "O", rd.Entier(1), rd.Texte(2), false,
                [.. Enumerable.Range(0, N).Select(n => new PlancheRepartition
                {
                    Poses = Nul(rd.Entier(3 + 3 * n)), Code = rd.Texte(4 + 3 * n), Forme = Nul(rd.Entier(5 + 3 * n)),
                })], new Dictionary<string, int[]>());
        }
        var poses = new Dictionary<string, int[]>();
        var inexistant = false;
        var colonnesD = string.Join(", ", Enumerable.Range(1, N).Select(n => Col("EDPO", "EDPOS", n)));
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT TRIM(EDART), TRIM(EDIND), EDAINEX, {colonnesD} FROM {b}.ETU010D WHERE RSOC = ? AND RETUDE = ? ORDER BY EDLIG
            """, ct, societe, etude))
            while (await rd.ReadAsync(ct))
            {
                inexistant |= rd.Texte(2) == "O";
                poses.TryAdd(RepartitionDossierService.CleArticle(rd.Texte(0), rd.Texte(1)), [.. Enumerable.Range(0, N).Select(n => rd.Entier(3 + n))]);   // 1re ligne, comme SPCHGETU
            }
        return e with { ArticleInexistant = inexistant, Poses = poses };
    }

    public async Task<IReadOnlyDictionary<int, FormeDecoupe>> FormesAsync(int societe, IEnumerable<int> formes, CancellationToken ct)
    {
        var codes = formes.Distinct().ToList();
        var lues = new Dictionary<int, FormeDecoupe>();
        if (codes.Count == 0) return lues;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT FDFORME, FDDATD, FDPOSES FROM {Bib}.FDD010 WHERE RSOC = ? AND FDFORME IN ({string.Join(", ", codes.Select(_ => "?"))})
            """, ct, [societe, .. codes.Cast<object?>()]);
        while (await rd.ReadAsync(ct)) lues[rd.Entier(0)] = new FormeDecoupe(rd.Entier(1) > 0, rd.Entier(2));
        return lues;
    }

    public async Task<IReadOnlySet<int>> ProcessAsync(int societe, IEnumerable<int> process, CancellationToken ct)
    {
        var codes = process.Distinct().ToList();
        var connus = new HashSet<int>();
        if (codes.Count == 0) return connus;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT RPROCESS FROM {Bib}.PRC100 WHERE RSOC = ? AND RPROCESS IN ({string.Join(", ", codes.Select(_ => "?"))})
            """, ct, [societe, .. codes.Cast<object?>()]);
        while (await rd.ReadAsync(ct)) connus.Add(rd.Entier(0));
        return connus;
    }

    public Task EnregistrerAsync(int societe, int numero, string cle, SaisieRepartition saisie, TotauxRepartition totaux, IReadOnlySet<int> processRetires,
        string empreinte, Func<SaisieRepartition, string> empreinteDe, int? representant, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) =>
            EnregistrerDansAsync(cnx, tx, Bib, societe, numero, cle, saisie, totaux, processRetires, empreinte, empreinteDe, ct, representant), ct);

    // Enregistrement dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        SaisieRepartition saisie, TotauxRepartition totaux, IReadOnlySet<int> processRetires, string empreinte, Func<SaisieRepartition, string> empreinteDe,
        CancellationToken ct, int? representant = null)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "sa répartition ne peut plus être modifiée", ct);
        var actuelle = await LireDansAsync(cnx, tx, b, societe, numero, cle, representant, ct)
                       ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        if (empreinteDe(actuelle.Saisie) != empreinte)
            throw new RegleMetierException("La répartition a été modifiée par un autre utilisateur depuis son ouverture : rechargez-la.");

        // Ligne dont la réservation a été entamée depuis l'ouverture : sa matière et son emballage ne changent plus
        foreach (var a in actuelle.Saisie.Lignes.Where(a => a.ReservationFigee))
            if (saisie.Lignes.FirstOrDefault(l => l.Ligne == a.Ligne) is { } l && (l.MatiereUc != a.MatiereUc || l.EmballagePar != a.EmballagePar))
                throw new RegleMetierException($"La réservation de l'article {a.Article} vient d'être entamée : sa matière et son emballage ne se modifient plus.");

        // Nouvelle étude : toujours libre (ou déjà à ce dossier) au moment d'écrire
        if (saisie.Etude is { } nouvelle && nouvelle != actuelle.Saisie.Etude)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT ETDOSS, ETDCLE, ETSOLD FROM {b}.ETU010E WHERE RSOC = ? AND RETUDE = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
                """, ct, societe, nouvelle);
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"L'étude {nouvelle} n'existe plus.");
            if (rd.Texte(2) == "O") throw new RegleMetierException($"L'étude {nouvelle} est soldée.");
            if (rd.Entier(0) != 0 && (rd.Entier(0) != numero || rd.Texte(1) != cle))
                throw new RegleMetierException($"L'étude {nouvelle} vient d'être rattachée au dossier {rd.Entier(0):00000}/{rd.Texte(1)}.");
        }

        // Textes des process retirés (DOSREP05)
        foreach (var p in processRetires)
            await Executer($"DELETE FROM {b}.ABPRC WHERE RSOC = ? AND RDOSS = ? AND FDCLE = ? AND FPROCESS = ?", societe, numero, cle, p);

        // En-tête : 15 planches avec exemplaires et feuilles ; n° de réservation gardé
        var entete = new Dictionary<string, object?>();
        for (var n = 1; n <= N; n++)
        {
            var p = saisie.Planches[n - 1];
            entete[Col("LRPO", "LRPOS", n)] = p.Poses ?? 0;
            entete[Col2("LRCO", n)] = p.Code == "" ? " " : p.Code;
            entete[Col2("LRFD", n)] = p.Forme ?? 0;
            entete[Col2("LPRC", n)] = p.Process ?? 0;
            entete[Col("LRNE", "LRNEX", n)] = totaux.Exemplaires[n - 1];
            entete[Col("LRNF", "LRNFL", n)] = totaux.Feuilles[n - 1];
        }
        if (await Executer($"""
                UPDATE {b}.ABREPE SET {string.Join(", ", entete.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?
                """, [.. entete.Values, societe, numero, cle]) == 0)
            await TablesDb2.InsererAsync(cnx, tx, b, "ABREPE",
                new Dictionary<string, object?>(entete) { ["RSOC"] = societe, ["RDOSS"] = numero, ["LADCLE"] = cle }, ct);

        // Lignes : toutes effacées puis réécrites
        await Executer($"DELETE FROM {b}.ABREPD WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?", societe, numero, cle);
        foreach (var l in saisie.Lignes)
        {
            var ligne = new Dictionary<string, object?>
            {
                ["RSOC"] = societe, ["RDOSS"] = numero, ["LADCLE"] = cle, ["LALIG"] = l.Ligne, ["LDMATU"] = l.MatiereUc, ["LDEMBP"] = l.EmballagePar,
            };
            for (var n = 1; n <= N; n++) ligne[Col("LDPO", "LDPOS", n)] = l.Poses[n - 1] ?? 0;
            await TablesDb2.InsererAsync(cnx, tx, b, "ABREPD", ligne, ct);
        }

        // Réservation de la matière d'emballage (DOSREP R12) si la société ne l'ignore pas
        if (actuelle.Parametres.MatiereEditable)
            await ReservationEmballageDb2.ReserverAsync(cnx, tx, b, societe, numero, cle, saisie.Lignes, DateTime.Now, ct);
        // Répartition préparée reprise : supprimée (R5)
        if (saisie.DepuisImport)
        {
            await Executer($"DELETE FROM {b}.TABREPD WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?", societe, numero, cle);
            await Executer($"DELETE FROM {b}.TABREPE WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?", societe, numero, cle);
        }

        // Étude : l'ancienne détachée, la nouvelle rattachée
        if (saisie.Etude != actuelle.Saisie.Etude)
        {
            // Toutes les études qui pointent vers le dossier (il ne devrait y en avoir qu'une)
            await Executer($"UPDATE {b}.ETU010E SET ETDOSS = 0, ETDCLE = ' ' WHERE RSOC = ? AND ETDOSS = ? AND ETDCLE = ?", societe, numero, cle);
            if (saisie.Etude is { } rattachee)
                await Executer($"UPDATE {b}.ETU010E SET ETDOSS = ?, ETDCLE = ? WHERE RSOC = ? AND RETUDE = ?", numero, cle, societe, rattachee);
        }
    }
}
