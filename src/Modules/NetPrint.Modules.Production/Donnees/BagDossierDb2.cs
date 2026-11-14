using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using static NetPrint.Modules.Production.Services.ReglesMarqueursAgenda;

namespace NetPrint.Modules.Production.Donnees;

// BAG d'un article sur un dossier (DOS595) : AB001, SPF010 (désignation, observations BAG de l'article), AB009 (cycles), ABCONTB
// (interlocuteurs), PRT051F / AI00F (e-mails) ; enregistrement AB009, AB001, ABCONTB, EVE100 / EVE105, AB0019, DIR100, DOS040
// en une transaction
internal sealed class BagDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string Colonnes = "F9LIG, F9DTRP, F9DTRR, F9DTEP, F9DTER, F9DTL, F9NJRL, F9DTR, F9OBS, F9ACT, F9OBSBG1, F9OBSBG2";

    public async Task<BagLu?> LireAsync(int societe, int numero, string cle, string article, string indice, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        return await LireDansAsync(cnx, null, Bib, societe, numero, cle, article, indice, representant, ct);
    }

    internal static async Task<BagLu?> LireDansAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        string article, string indice, int? representant, CancellationToken ct)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        TypeDossier type;
        string designation, interlocuteur;
        bool solde;
        int rgen, rcli;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT a.CCTYPC, TRIM(a.CCDES1), a.CCTAGS, TRIM(a.CCNINT), a.RGEN, a.RCLI FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (type, designation, solde, interlocuteur, rgen, rcli) = (rd.Texte(0) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple, rd.Texte(1),
                rd.Texte(2) != "", rd.Texte(3), rd.Entier(4), rd.Entier(5));
        }
        async Task<string?> Texte(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
            return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
        }

        // Un article doit être sur le dossier (AB0020) ou y avoir déjà un BAG
        if (article != "" && await Texte($"""
                SELECT 'O' FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LAART = ? AND LAIND = ?
                UNION SELECT 'O' FROM {b}.AB009 WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? AND F9ART = ? AND F9IND = ?
                FETCH FIRST 1 ROW ONLY
                """, societe, numero, cle, article, indice, societe, numero, cle, article, indice) is null)
            return null;

        // Article : désignation, réf. imprimée, observations BAG de la fiche (en lecture)
        string designationArticle = designation, reference = "";
        var observationsArticle = new List<string>();
        if (article != "")
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT TRIM(ADES), TRIM(ARFIMP), TRIM(AOBSBAG1), TRIM(AOBSBAG2) FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?
                """, ct, societe, article, indice))
                if (await rd.ReadAsync(ct))
                {
                    (designationArticle, reference) = (rd.Texte(0), rd.Texte(1));
                    observationsArticle.AddRange(new[] { rd.Texte(2), rd.Texte(3) }.Where(o => o != ""));
                }

        var saisie = new SaisieBag();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT {Colonnes} FROM {b}.AB009 WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? AND F9ART = ? AND F9IND = ? ORDER BY F9LIG
            """, ct, societe, numero, cle, article, indice))
            while (await rd.ReadAsync(ct))
            {
                saisie.Cycles.Add(new CycleBag
                {
                    Ligne = rd.Entier(0), DocumentsPrevus = Date(rd, 1), DocumentsRecus = Date(rd, 2), EnvoiPrevu = Date(rd, 3), EnvoiReel = Date(rd, 4),
                    Relance = Date(rd, 5), JoursRelance = rd.Entier(6) is > 0 and var j ? j : null, Retour = Date(rd, 7), Observation = rd.Texte(8),
                    Action = rd.Texte(9),
                });
                (saisie.Observation1, saisie.Observation2) = (rd.Texte(10), rd.Texte(11));     // celles de la dernière ligne (R3)
            }

        // Interlocuteurs BAG : ceux du dossier, sinon l'interlocuteur du dossier et le mode web si le client a le « BAG web » (CDOPT8)
        var avecInterlocuteurs = false;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT F1ENVOI, TRIM(F1SUIVI), TRIM(F1NINT), CBMAIL1, CBMAIL2, CBMAIL3, CBMAIL4 FROM {b}.ABCONTB WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, ct, societe, numero, cle))
            if (await rd.ReadAsync(ct))
            {
                avecInterlocuteurs = true;
                (saisie.ModeEnvoi, saisie.SuiviPar, saisie.Interlocuteur) = (rd.Texte(0) is { Length: > 0 } m ? m : "1", rd.Texte(1), rd.Texte(2));
                saisie.Emails = [.. Enumerable.Range(3, SaisieBag.EmailsMax).Select(rd.Texte)];
            }
        if (!avecInterlocuteurs)
        {
            saisie.Interlocuteur = interlocuteur;
            saisie.ModeEnvoi = await Texte($"SELECT CDOPT8 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, rgen, rcli) == "O" ? "2" : "1";
        }
        var emailInterlocuteur = await EmailContactAsync(saisie.Interlocuteur);
        var emailSuivi = saisie.SuiviPar == "" ? "" : await Texte($"SELECT TRIM(ACMELE) FROM {b}.AI00F WHERE RPRF = ?", saisie.SuiviPar) ?? "";
        return new BagLu(numero, cle, type, designation, article, indice, designationArticle, reference, observationsArticle, solde, false,
            emailInterlocuteur, emailSuivi, saisie, "");

        // Contact du client : nom complet (34 caractères), sinon ce qui suit le 1er blanc
        async Task<string> EmailContactAsync(string nom)
        {
            if (nom == "") return "";
            const string sql = "SELECT TRIM(CNEMAI) FROM {0}.PRT051F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND RPROSP = 0 AND CNNOM = ?";
            static string Coupe(string n) => n.Length > 34 ? n[..34].TrimEnd() : n;
            return await Texte(string.Format(sql, b), societe, rgen, rcli, Coupe(nom))
                   ?? (nom.IndexOf(' ') is var i and > 0 ? await Texte(string.Format(sql, b), societe, rgen, rcli, Coupe(nom[(i + 1)..].Trim())) : null) ?? "";
        }
    }

    private static DateOnly? Date(DbDataReader rd, int i) => BaseDb2.DateAAAAMMJJ(rd.Entier(i));
    private static int Jour(DateOnly? d) => d is { } x ? BaseDb2.AAAAMMJJ(x) : 0;

    public Task EnregistrerAsync(int societe, string profil, int numero, string cle, string article, string indice, SaisieBag s, string empreinte,
        Func<SaisieBag, string> empreinteDe, int? representant, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, article, indice, s, empreinte,
            empreinteDe, DateTime.Now, representant, ct), ct);

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        string article, string indice, SaisieBag s, string empreinte, Func<SaisieBag, string> empreinteDe, DateTime maintenant, int? representant,
        CancellationToken ct)
    {
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "son BAG ne peut plus être modifié", ct);
        var actuel = await LireDansAsync(cnx, tx, b, societe, numero, cle, article, indice, representant, ct)
                     ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus.");
        if (empreinteDe(actuel.Saisie) != empreinte)
            throw new RegleMetierException("Le BAG a été modifié par un autre utilisateur depuis son ouverture : rechargez-le.");
        var commandeSimple = actuel.Type == TypeDossier.CommandeSimple;
        // Rien de changé : rien n'est écrit (ni marqueur ni historique)
        if (empreinteDe(s) == empreinte) return;
        s = s.Copier();
        s.Cycles = [.. s.Cycles.Where(c => !c.Vide)];

        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        static object Blanc(string v) => v == "" ? " " : v;
        object?[] cleArticle = [societe, numero, cle, Blanc(article), Blanc(indice)];
        const string ouArticle = "RSOC = ? AND RDOSS = ? AND F9DCLE = ? AND F9ART = ? AND F9IND = ?";

        // 1. Cycles AB009 : supprimés, modifiés sur place, nouveaux numérotés à la suite
        var anciens = actuel.Saisie.Cycles.ToDictionary(c => c.Ligne);
        var gardes = s.Cycles.Where(c => c.Ligne > 0).Select(c => c.Ligne).ToHashSet();
        foreach (var l in anciens.Keys.Where(l => !gardes.Contains(l)))
            await Executer($"DELETE FROM {b}.AB009 WHERE {ouArticle} AND F9LIG = ?", [.. cleArticle, l]);
        var suivant = anciens.Keys.DefaultIfEmpty(0).Max() + 1;
        foreach (var c in s.Cycles)
        {
            var zones = new Dictionary<string, object?>
            {
                ["F9DTRP"] = Jour(c.DocumentsPrevus), ["F9DTRR"] = Jour(c.DocumentsRecus), ["F9DTEP"] = Jour(c.EnvoiPrevu), ["F9DTER"] = Jour(c.EnvoiReel),
                ["F9DTL"] = Jour(c.Relance), ["F9NJRL"] = c.JoursRelance ?? 0, ["F9DTR"] = Jour(c.Retour), ["F9OBS"] = Blanc(c.Observation),
                ["F9ACT"] = Blanc(c.Action), ["F9OBSBG1"] = Blanc(s.Observation1), ["F9OBSBG2"] = Blanc(s.Observation2), ["F9DTCD"] = dateDossier,
            };
            if (c.Ligne > 0 && anciens.ContainsKey(c.Ligne))
                await Executer($"UPDATE {b}.AB009 SET {string.Join(", ", zones.Keys.Select(k => k + " = ?"))} WHERE {ouArticle} AND F9LIG = ?",
                    [.. zones.Values, .. cleArticle, c.Ligne]);
            else
            {
                c.Ligne = suivant++;
                await TablesDb2.InsererAsync(cnx, tx, b, "AB009", new Dictionary<string, object?>(zones)
                {
                    ["RSOC"] = societe, ["RDOSS"] = numero, ["F9DCLE"] = cle, ["F9ART"] = Blanc(article), ["F9IND"] = Blanc(indice), ["F9LIG"] = c.Ligne,
                }, ct);
            }
        }

        // 2. Dossier « avec BAT » ; 3. interlocuteurs BAG
        // (le RPG le forçait même sans cycle : on ne revient pas à « sans BAT », mais on ne le pose pas sur un BAG vidé)
        if (s.Cycles.Count > 0)
            await Executer($"UPDATE {b}.AB001 SET CCBAT = 'O', CCTBAT = 'C' WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, numero, cle);
        var a = actuel.Saisie;
        if (s.ModeEnvoi != a.ModeEnvoi || s.SuiviPar != a.SuiviPar || s.Interlocuteur != a.Interlocuteur || !s.Emails.SequenceEqual(a.Emails))
        {
            object?[] valeurs = [Blanc(s.ModeEnvoi), Blanc(s.SuiviPar), Blanc(s.Interlocuteur), .. s.Emails.Select(Blanc)];
            if (await Executer($"""
                    UPDATE {b}.ABCONTB SET F1ENVOI = ?, F1SUIVI = ?, F1NINT = ?, CBMAIL1 = ?, CBMAIL2 = ?, CBMAIL3 = ?, CBMAIL4 = ?
                    WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
                    """, [.. valeurs, societe, numero, cle]) == 0)
                await TablesDb2.InsererAsync(cnx, tx, b, "ABCONTB", new Dictionary<string, object?>
                {
                    ["RSOC"] = societe, ["RDOSS"] = numero, ["CCDCLE"] = cle, ["F1ENVOI"] = valeurs[0], ["F1SUIVI"] = valeurs[1], ["F1NINT"] = valeurs[2],
                    ["CBMAIL1"] = valeurs[3], ["CBMAIL2"] = valeurs[4], ["CBMAIL3"] = valeurs[5], ["CBMAIL4"] = valeurs[6],
                }, ct);
        }

        // 4. Agenda (EVE100) : 9001 envoi prévu sans envoi réel, 9012 réception prévue sans réception réelle (EVARCD), 9013 relance
        // sans retour ; 5. événements du dossier (AB0019) : RBAT au retour, EEPR à l'envoi réel
        string fabricant;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT CCINAT FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", ct, societe, numero, cle))
            fabricant = await rd.ReadAsync(ct) ? rd.Texte(0) : "";
        var agendaBag = await MarqueursAgendaDb2.ContexteAgendaAsync(cnx, tx, b, societe, "EVABAG", fabricant, compteGeneral, compteClient, ct);
        var agendaDocs = await MarqueursAgendaDb2.ContexteAgendaAsync(cnx, tx, b, societe, "EVARCD", fabricant, compteGeneral, compteClient, ct);
        string[] Textes(MarqueursAgendaDb2.ContexteAgenda contexte, string type) => article == ""
            ? [TexteEvenement(contexte.MotDirecteur, numero, cle, type), actuel.DesignationDossier, "", ""]
            : [TexteEvenement(contexte.MotDirecteur, numero, cle, type), $"{article} {indice}".TrimEnd(), actuel.DesignationArticle, actuel.ReferenceImprimee];
        foreach (var c in s.Cycles)
        {
            var avant = anciens.GetValueOrDefault(c.Ligne) ?? new CycleBag();
            if (agendaBag is { } ab && c.EnvoiPrevu != avant.EnvoiPrevu && c.EnvoiReel is null)
                await MarqueursAgendaDb2.AgendaObjetAsync(cnx, tx, b, societe, numero, cle, article, indice, ab, "9001", Jour(avant.EnvoiPrevu),
                    Jour(c.EnvoiPrevu), Textes(ab, "9001"), true, profil, maintenant, ct);
            if (agendaDocs is { } ad && c.DocumentsPrevus != avant.DocumentsPrevus && c.DocumentsRecus is null)
                await MarqueursAgendaDb2.AgendaObjetAsync(cnx, tx, b, societe, numero, cle, article, indice, ad, "9012", Jour(avant.DocumentsPrevus),
                    Jour(c.DocumentsPrevus), Textes(ad, "9012"), false, profil, maintenant, ct);
            if (agendaBag is { } ar && c.Relance is not null && c.Relance != avant.Relance && c.Retour is null)
                await MarqueursAgendaDb2.AgendaObjetAsync(cnx, tx, b, societe, numero, cle, article, indice, ar, "9013", Jour(avant.Relance),
                    Jour(c.Relance), Textes(ar, "9013"), false, profil, maintenant, ct);
            if (c.Retour is { } retour && c.Retour != avant.Retour)
                await EvenementAsync("RBAT", retour, c);
            if (c.EnvoiReel is { } envoi && c.EnvoiReel != avant.EnvoiReel)
                await EvenementAsync("EEPR", envoi, c);
        }

        // 6. Marqueur BAT : commande simple, une ligne par cycle envoyé (3 envoyé, 4 retourné) ; OF, statut consolidé (DIR200)
        if (commandeSimple)
        {
            var rang = 0;
            foreach (var c in s.Cycles)
            {
                rang++;
                var avant = anciens.GetValueOrDefault(c.Ligne);
                if (c.EnvoiReel is null || avant is not null && avant.EnvoiReel == c.EnvoiReel && avant.Retour == c.Retour) continue;
                await MarqueursAgendaDb2.EcrireMarqueurAsync(cnx, tx, b, societe, numero, cle, "BAT", c.Retour is null ? "3" : "4",
                    $"N° {rang} {c.Observation}".TrimEnd(), Jour(c.EnvoiReel), Jour(c.Retour), maintenant, ct);
            }
        }
        else
        {
            var batDemande = s.Cycles.Count > 0;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT CCBAT FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", ct, societe, numero, cle))
                if (await rd.ReadAsync(ct) && rd.Texte(0) == "O") batDemande = true;
            await MarqueursAgendaDb2.MarqueurBatOfAsync(cnx, tx, b, societe, numero, cle, batDemande, maintenant, ct);
        }

        // 7. Historique du dossier
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "BT", dateDossier, maintenant, ct);

        async Task EvenementAsync(string type, DateOnly date, CycleBag c)
        {
            var (texte1, texte2) = BagDossierService.TexteEvenement(type, date, c.Action, commandeSimple, article, indice, c.Observation);
            var ligne = 1;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT COALESCE(MAX(FALIG), 0) + 1 FROM {b}.AB0019 WHERE RSOC = ? AND RDOSS = ? AND FADCLE = ?",
                             ct, societe, numero, cle))
                if (await rd.ReadAsync(ct)) ligne = rd.Entier(0);
            await TablesDb2.InsererAsync(cnx, tx, b, "AB0019", new Dictionary<string, object?>
            {
                ["RSOC"] = societe, ["RDOSS"] = numero, ["FADCLE"] = cle, ["FALIG"] = ligne, ["FATE"] = type,
                ["FADATE"] = BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant)), ["FATXT1"] = Blanc(texte1.Length > 50 ? texte1[..50] : texte1),
                ["FATXT2"] = Blanc(texte2.Length > 200 ? texte2[..200] : texte2), ["FAPROF"] = Blanc(profil.ToUpperInvariant()), ["FAPGM"] = "O", ["FAMATR"] = 0,
            }, ct);
        }
    }
}
