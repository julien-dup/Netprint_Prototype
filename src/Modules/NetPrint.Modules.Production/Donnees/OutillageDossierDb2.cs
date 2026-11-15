using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Outillage d'un dossier (DOSAFC) : AB001 (désignation, interlocuteur CCNINT), DOS006.PUBOX, contact PRT051F, ABCONTB, lignes
// AB0020 d'articles stockés + SPF010 + AFC020 (historique), AFC010 (fiche existante), SPF025 + FOU010 (outils de l'article) ;
// enregistrement AFC020 / ABCONTB en une transaction
internal sealed class OutillageDossierDb2(IConfiguration config)
{
    private const int Outils = LigneOutillage.OutilsMax;
    private string Bib => BaseDb2.Bibliotheque(config);

    private static readonly string ColonnesHistorique =
        "FCBOX, FCREFC, " + string.Join(", ", Enumerable.Range(1, Outils).Select(i => $"FCFAD{i}")) + ", "
        + string.Join(", ", Enumerable.Range(1, Outils).Select(i => $"FCGAU{i}")) + ", FC1FF, FC2FF, FC3FF, FCDBAD";

    public sealed record OutilFou(string Destination, string Designation);

    public async Task<OutillageLu?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return await LireDansAsync(cnx, null, b, societe, numero, cle, representant, ct);
    }

    internal static async Task<OutillageLu?> LireDansAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        int? representant, CancellationToken ct)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        string designation, interlocuteur;
        bool solde;
        int rgen, rcli;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT TRIM(a.CCDES1), a.CCTAGS, TRIM(a.CCNINT), a.RGEN, a.RCLI FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (designation, solde, interlocuteur, rgen, rcli) = (rd.Texte(0), rd.Texte(1) != "", rd.Texte(2), rd.Entier(3), rd.Entier(4));
        }
        async Task<string?> Texte(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
            return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
        }

        // PUBOX : « 2 » (article) par défaut, sinon la valeur de DOS006 (SPENV)
        var pubox = await Texte($"SELECT PUBOX FROM {b}.DOS006 WHERE RSOC = ?", societe) is { Length: > 0 } p ? p : "2";
        var parFiche = pubox == "1";

        // E-mail du contact du dossier : interlocuteur sur son nom complet, sinon sur la partie après le 1er blanc
        var emailContact = "";
        if (interlocuteur != "")
        {
            const string sql = "SELECT TRIM(CNEMAI) FROM {0}.PRT051F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND RPROSP = 0 AND CNNOM = ?";
            static string Nom(string n) => n.Length > 34 ? n[..34].TrimEnd() : n;     // CNNOM : 34 caractères (KCONT)
            emailContact = await Texte(string.Format(sql, b), societe, rgen, rcli, Nom(interlocuteur))
                           ?? (interlocuteur.IndexOf(' ') is var i and > 0
                               ? await Texte(string.Format(sql, b), societe, rgen, rcli, Nom(interlocuteur[(i + 1)..].Trim())) : null) ?? "";
        }
        var saisie = new SaisieOutillage();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT CBMAIL1, CBMAIL2, CBMAIL3, CBMAIL4 FROM {b}.ABCONTB WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                         ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) saisie.Emails = [.. Enumerable.Range(0, SaisieOutillage.EmailsMax).Select(rd.Texte)];

        // Une ligne par article + indice stocké (1re ligne AB0020), avec son historique AFC020 de la même ligne
        var pasEncoreLues = new List<LigneOutillage>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT a.LALIG, TRIM(a.LAART), TRIM(a.LAIND), TRIM(c.ADES), c.ANFICO,
                   CASE WHEN (SELECT COUNT(*) FROM {b}.AFC010 f WHERE f.RSOC = c.RSOC AND f.RNFICO = c.ANFICO) > 0 THEN 1 ELSE 0 END,
                   CASE WHEN h.LALIG IS NULL THEN 0 ELSE 1 END, {Prefixer("h.", ColonnesHistorique)}
            FROM {b}.SPF010 c JOIN {b}.AB0020 a ON c.RSOC = a.RSOC AND c.AARTIC = a.LAART AND c.AINDIC = a.LAIND
            LEFT OUTER JOIN {b}.AFC020 h ON h.RSOC = a.RSOC AND h.FCDOSS = a.RDOSS AND h.FCDCLE = a.LADCLE AND h.LALIG = a.LALIG
                AND h.FDCREA = (SELECT MAX(x.FDCREA) FROM {b}.AFC020 x WHERE x.RSOC = a.RSOC AND x.FCDOSS = a.RDOSS AND x.FCDCLE = a.LADCLE AND x.LALIG = a.LALIG)
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.LADCLE = ? AND c.ASTK = 'O'
            ORDER BY a.LALIG
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
            {
                var (article, indice) = (rd.Texte(1), rd.Texte(2));
                if (saisie.Lignes.Any(l => l.Article == article && l.Indice == indice)) continue;
                var l = new LigneOutillage
                {
                    Ligne = rd.Entier(0), Article = article, Indice = indice, Designation = rd.Texte(3), Fiche = rd.Entier(4),
                    FicheExiste = rd.Entier(5) == 1, Historique = rd.Entier(6) == 1,
                };
                if (l.Historique) Remplir(l, rd, 7); else pasEncoreLues.Add(l);
                saisie.Lignes.Add(l);
            }
        foreach (var l in pasEncoreLues) await PreRemplirAsync(cnx, tx, b, societe, numero, l, parFiche, ct);

        var outils = await OutilsDansAsync(cnx, tx, b, societe, saisie.Lignes.SelectMany(l => l.Fers.Concat(l.Gaufrages)), ct);
        return new OutillageLu(numero, cle, designation, solde, false, parFiche, emailContact, saisie.Emails,
            outils.ToDictionary(o => o.Key, o => o.Value.Designation), saisie, "");
    }

    private static string Prefixer(string alias, string colonnes) => string.Join(", ", colonnes.Split(", ").Select(c => alias + c));

    // Box, réf. client, 5 fers, 5 gaufrages, 3 cotes, date du BAT découpe (colonnes de ColonnesHistorique à partir de « debut »)
    private static void Remplir(LigneOutillage l, DbDataReader rd, int debut)
    {
        static decimal? Cote(decimal v) => v == 0 ? null : v;
        l.Box = rd.Texte(debut);
        l.ReferenceClient = rd.Texte(debut + 1);
        l.Fers = [.. Enumerable.Range(debut + 2, Outils).Select(rd.Texte)];
        l.Gaufrages = [.. Enumerable.Range(debut + 2 + Outils, Outils).Select(rd.Texte)];
        (l.Format1, l.Format2, l.Format3) = (Cote(rd.Nombre(debut + 12)), Cote(rd.Nombre(debut + 13)), Cote(rd.Nombre(debut + 14)));
        l.DateBat = BaseDb2.DateAAAAMMJJ(rd.Entier(debut + 15));
    }

    // RechDossier : PUBOX = 2 depuis l'article (outils SPF025) ; PUBOX = 1 depuis le dernier historique de la même fiche et du même
    // article (VUE2), à défaut de la même fiche sur un autre dossier (VUEssArt ; le RPG y oubliait le fer 3)
    private static async Task PreRemplirAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, LigneOutillage l, bool parFiche,
        CancellationToken ct)
    {
        if (!parFiche)
        {
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT TRIM(ANBOX), TRIM(ARFIMP), ALRFF, AHAFF, A3COTE FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?
                """, ct, societe, l.Article, l.Indice))
                if (await rd.ReadAsync(ct))
                {
                    (l.Box, l.ReferenceClient) = (rd.Texte(0), rd.Texte(1));
                    (l.Format1, l.Format2, l.Format3) = (Nul(rd.Nombre(2)), Nul(rd.Nombre(3)), Nul(rd.Nombre(4)));
                }
            var codes = new List<string>();
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT TRIM(AOOUT) FROM {b}.SPF025 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? ORDER BY AOOUT",
                             ct, societe, l.Article, l.Indice))
                while (await rd.ReadAsync(ct)) codes.Add(rd.Texte(0));
            var outils = await OutilsDansAsync(cnx, tx, b, societe, codes, ct);
            (l.Fers, l.Gaufrages) = OutillageDossierService.OutilsArticle(codes, outils.ToDictionary(o => o.Key, o => o.Value.Destination));
            return;
        }
        if (l.Fiche == 0) return;
        foreach (var sql in new[]
        {
            $"""
            SELECT {Prefixer("h.", ColonnesHistorique)} FROM {b}.AB0020 a JOIN {b}.AFC020 h ON h.RSOC = a.RSOC AND h.FCDOSS = a.RDOSS AND h.FCDCLE = a.LADCLE
                AND h.LALIG = a.LALIG
            WHERE a.RSOC = ? AND h.RNFICO = ? AND a.LAART = ? AND a.LAIND = ? ORDER BY h.FDCREA DESC FETCH FIRST 1 ROW ONLY
            """,
            $"""
            SELECT {Prefixer("h.", ColonnesHistorique)} FROM {b}.AFC020 h WHERE h.RSOC = ? AND h.RNFICO = ? AND h.FCDOSS <> ?
            ORDER BY h.FDCREA DESC FETCH FIRST 1 ROW ONLY
            """,
        })
        {
            object?[] valeurs = sql.Contains("LAART") ? [societe, l.Fiche, l.Article, l.Indice] : [societe, l.Fiche, numero];
            await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
            if (!await rd.ReadAsync(ct)) continue;
            Remplir(l, rd, 0);
            return;
        }
    }

    private static decimal? Nul(decimal v) => v == 0 ? null : v;

    public async Task<IReadOnlyDictionary<string, OutilFou>> OutilsAsync(int societe, IEnumerable<string> codes, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return await OutilsDansAsync(cnx, null, Bib, societe, codes, ct);
    }

    private static async Task<Dictionary<string, OutilFou>> OutilsDansAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe,
        IEnumerable<string> codes, CancellationToken ct)
    {
        var outils = new Dictionary<string, OutilFou>();
        foreach (var lot in codes.Where(c => c != "").Distinct().Chunk(200))
        {
            await using var rd = await Db2Production.Lire(cnx, tx,
                $"SELECT TRIM(DGOUT), TRIM(DGDEST), TRIM(DGDES) FROM {b}.FOU010 WHERE RSOC = ? AND DGOUT IN ({string.Join(", ", lot.Select(_ => "?"))})",
                ct, [societe, .. lot]);
            while (await rd.ReadAsync(ct)) outils[rd.Texte(0)] = new OutilFou(rd.Texte(1), rd.Texte(2));
        }
        return outils;
    }

    public Task EnregistrerAsync(int societe, int numero, string cle, SaisieOutillage s, string empreinte, Func<SaisieOutillage, string> empreinteDe,
        int? representant, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, numero, cle, s, empreinte, empreinteDe,
            DateOnly.FromDateTime(DateTime.Today), representant, ct), ct);

    // SPVAL : ABCONTB si les e-mails changent ; une ligne proposée (sans historique, comme le RPG qui l'enregistre) ou modifiée
    // remplace son historique AFC020 (fiche actuelle, date du jour) ; une ligne enregistrée et inchangée n'est pas réécrite
    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        SaisieOutillage s, string empreinte, Func<SaisieOutillage, string> empreinteDe, DateOnly jour, int? representant, CancellationToken ct)
    {
        await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "son outillage ne peut plus être modifié", ct);
        var actuel = await LireDansAsync(cnx, tx, b, societe, numero, cle, representant, ct)
                     ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus.");
        if (empreinteDe(actuel.Saisie) != empreinte)
            throw new RegleMetierException("L'outillage a été modifié par un autre utilisateur depuis son ouverture : rechargez le dossier.");

        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        static object Blanc(string v) => v == "" ? " " : v;

        if (!s.Emails.SequenceEqual(actuel.Saisie.Emails))
        {
            object?[] emails = [.. s.Emails.Select(Blanc)];
            if (await Executer($"UPDATE {b}.ABCONTB SET CBMAIL1 = ?, CBMAIL2 = ?, CBMAIL3 = ?, CBMAIL4 = ? WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                    [.. emails, societe, numero, cle]) == 0)
                await TablesDb2.InsererAsync(cnx, tx, b, "ABCONTB", new Dictionary<string, object?>
                {
                    ["RSOC"] = societe, ["RDOSS"] = numero, ["CCDCLE"] = cle,
                    ["CBMAIL1"] = emails[0], ["CBMAIL2"] = emails[1], ["CBMAIL3"] = emails[2], ["CBMAIL4"] = emails[3],
                }, ct);
        }
        var avant = actuel.Saisie.Lignes.ToDictionary(l => l.Ligne);
        foreach (var l in s.Lignes)
        {
            if (avant.TryGetValue(l.Ligne, out var a) && a.Historique && OutillageDossierService.EmpreinteLigne(a) == OutillageDossierService.EmpreinteLigne(l))
                continue;
            await Executer($"DELETE FROM {b}.AFC020 WHERE RSOC = ? AND FCDOSS = ? AND FCDCLE = ? AND LALIG = ?", societe, numero, cle, l.Ligne);
            var zones = new Dictionary<string, object?>
            {
                ["RSOC"] = societe, ["RNFICO"] = l.Fiche, ["FCDOSS"] = numero, ["FCDCLE"] = cle, ["LALIG"] = l.Ligne,
                ["FCBOX"] = Blanc(l.Box), ["FCREFC"] = Blanc(l.ReferenceClient),
                ["FDCREA"] = BaseDb2.AAAAMMJJ(jour), ["FC1FF"] = l.Format1 ?? 0, ["FC2FF"] = l.Format2 ?? 0, ["FC3FF"] = l.Format3 ?? 0,
                ["FCDBAD"] = l.DateBat is { } d ? BaseDb2.AAAAMMJJ(d) : 0,
            };
            for (var n = 0; n < Outils; n++)
                (zones[$"FCFAD{n + 1}"], zones[$"FCGAU{n + 1}"]) = (Blanc(l.Fers[n]), Blanc(l.Gaufrages[n]));
            await TablesDb2.InsererAsync(cnx, tx, b, "AFC020", zones, ct);
        }
    }
}
