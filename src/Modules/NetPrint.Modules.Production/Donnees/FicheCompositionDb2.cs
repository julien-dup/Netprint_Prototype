using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Fiche de composition (AFC010) d'un article d'un dossier : fiche de l'article (SPF010.ANFICO), paramètres DOS005.PDDEVT (table
// du statut) et DOS006.PACTP (noms de CTP), dernier dossier de la fiche (AFC020 + AB001.CCOPT6) ; création ou mise à jour en
// une transaction
internal sealed class FicheCompositionDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string Colonnes = "FGEN, FCLI, FSTAT, FRECTOS, FCTPR, FCTPV, FCTPRF, FCTPVF, FFICOREF, FDECOU, FDES1, FDES2, FOBS1, FOBS2, FOBS3, FOBS4, FOBS5, FOBS6";

    // null : dossier inaccessible, article absent du dossier ou sans fiche de composition
    public async Task<FicheCompositionLue?> LireAsync(int societe, int numero, string cle, string article, string indice, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        bool solde;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT a.CCTAGS FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}", ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            solde = rd.Texte(0) != "";
        }
        async Task<string?> Texte(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, null, sql, ct, valeurs);
            return await rd.ReadAsync(ct) ? Convert.ToString(rd.GetValue(0))?.TrimEnd() ?? "" : null;
        }
        if (await Texte($"SELECT 'O' FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LAART = ? AND LAIND = ? FETCH FIRST 1 ROW ONLY",
                societe, numero, cle, article, indice) is null)
            return null;

        int fiche, gen, cli;
        string designation, statut1, statut2, statut3;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT ANFICO, TRIM(ADES), AGEN, ACLI, TRIM(ASTA1), TRIM(ASTA2), TRIM(ASTA3) FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?
            """, ct, societe, article, indice))
        {
            if (!await rd.ReadAsync(ct) || rd.Entier(0) == 0) return null;
            (fiche, designation, gen, cli, statut1, statut2, statut3) = (rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Entier(3), rd.Texte(4), rd.Texte(5), rd.Texte(6));
        }
        var device = (await Texte($"SELECT PDDEVT FROM {b}.DOS005 WHERE RSOC = ?", societe) ?? "").PadRight(8)[7];
        var table = device switch { '2' => "A2", '3' => "A3", _ => "A1" };
        var ctpFichiers = await Texte($"SELECT PACTP FROM {b}.DOS006 WHERE RSOC = ?", societe) == "O";

        var s = new SaisieFicheComposition();
        var existe = false;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT {Colonnes} FROM {b}.AFC010 WHERE RSOC = ? AND RNFICO = ?", ct, societe, fiche))
            if (await rd.ReadAsync(ct)) (existe, s) = (true, LireSaisie(rd));
        if (!existe)
            (s.CompteGeneral, s.CompteClient, s.Statut) = (gen == 0 ? null : gen, cli == 0 ? null : cli, table switch { "A2" => statut2, "A3" => statut3, _ => statut1 });
        // Noms de CTP proposés pour une nouvelle fiche d'après le dernier dossier de la fiche en type de production 7 (le RPG les
        // reproposait aussi sur une fiche existante, écrasant les noms saisis)
        if (ctpFichiers && !existe)
            await using (var rd = await Db2Production.Lire(cnx, null, $"""
                SELECT h.FCDOSS, h.FCDCLE FROM {b}.AFC020 h JOIN {b}.AB001 a ON a.RSOC = h.RSOC AND a.RDOSS = h.FCDOSS AND a.CCDCLE = h.FCDCLE
                WHERE h.RSOC = ? AND h.RNFICO = ? AND a.CCOPT6 = '7' ORDER BY h.FDCREA DESC FETCH FIRST 1 ROW ONLY
                """, ct, societe, fiche))
                if (await rd.ReadAsync(ct))
                    (s.CtpRectoFichier, s.CtpVersoFichier) = FicheCompositionService.NomsCtp(fiche, rd.Entier(0), rd.Texte(1));
        var nomClient = s.CompteGeneral is > 0 && s.CompteClient is > 0
            ? await Texte($"SELECT TRIM(CMODIR) FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, s.CompteGeneral, s.CompteClient) ?? ""
            : "";
        return new FicheCompositionLue(fiche, article, indice, designation, existe, solde, false, ctpFichiers, table, nomClient, s, "");
    }

    // Ligne AFC010 lue dans l'ordre de Colonnes (lecture de l'écran et relecture sous verrou : même empreinte)
    private static SaisieFicheComposition LireSaisie(System.Data.Common.DbDataReader rd) => new()
    {
        CompteGeneral = rd.Entier(0), CompteClient = rd.Entier(1), Statut = rd.Texte(2), RectoSeul = rd.Texte(3) == "O",
        CtpRecto = rd.Texte(4), CtpVerso = rd.Texte(5), CtpRectoFichier = rd.Texte(6), CtpVersoFichier = rd.Texte(7),
        FicheReference = rd.Entier(8) is > 0 and var r ? r : null, Decoupe = rd.Texte(9), Designation1 = rd.Texte(10), Designation2 = rd.Texte(11),
        Observation = [.. Enumerable.Range(12, SaisieFicheComposition.Observations).Select(rd.Texte)],
    };

    public async Task<ReferencesFiche> VerifierAsync(int societe, string table, SaisieFicheComposition s, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        async Task<bool> Existe(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, null, sql, ct, valeurs);
            return await rd.ReadAsync(ct);
        }
        return new ReferencesFiche(
            s.CompteGeneral is > 0 && s.CompteClient is > 0
                && await Existe($"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, s.CompteGeneral, s.CompteClient),
            s.Statut != "" && await Existe($"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = ? AND RARG = ?", societe, table, s.Statut),
            s.FicheReference is not > 0 || await Existe($"SELECT 1 FROM {b}.AFC010 WHERE RSOC = ? AND RNFICO = ?", societe, s.FicheReference));
    }

    public Task EnregistrerAsync(int societe, int fiche, SaisieFicheComposition s, bool ctpFichiers, string empreinte,
        Func<(SaisieFicheComposition Saisie, bool Existe), string> empreinteDe, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, fiche, s, ctpFichiers, empreinte, empreinteDe, ct), ct);

    // Mise à jour de la paire de noms de CTP du paramètre (FCTPR / FCTPV, ou FCTPRF / FCTPVF avec PACTP = O), comme SPVAL
    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int fiche, SaisieFicheComposition s,
        bool ctpFichiers, string empreinte, Func<(SaisieFicheComposition Saisie, bool Existe), string> empreinteDe, CancellationToken ct)
    {
        var actuelle = new SaisieFicheComposition();
        var existe = false;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT {Colonnes} FROM {b}.AFC010 WHERE RSOC = ? AND RNFICO = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, societe, fiche))
            if (await rd.ReadAsync(ct)) (existe, actuelle) = (true, LireSaisie(rd));
        // Fiche créée entre-temps, ou modifiée : refus (une fiche absente à l'ouverture n'a que l'indicateur « existe » à comparer)
        if (existe && empreinteDe((actuelle, true)) != empreinte || !existe && empreinte.StartsWith("True|"))
            throw new RegleMetierException($"La fiche de composition {fiche} a été modifiée par un autre utilisateur depuis son ouverture : rechargez-la.");

        static object Blanc(string v) => v == "" ? " " : v;
        var zones = new Dictionary<string, object?>
        {
            ["FGEN"] = s.CompteGeneral ?? 0, ["FCLI"] = s.CompteClient ?? 0, ["FSTAT"] = Blanc(s.Statut), ["FRECTOS"] = s.RectoSeul ? "O" : "N",
            ["FFICOREF"] = s.FicheReference ?? 0, ["FDECOU"] = Blanc(s.Decoupe), ["FDES1"] = Blanc(s.Designation1), ["FDES2"] = Blanc(s.Designation2),
        };
        for (var n = 0; n < SaisieFicheComposition.Observations; n++) zones[$"FOBS{n + 1}"] = Blanc(s.Observation[n]);
        if (ctpFichiers) (zones["FCTPRF"], zones["FCTPVF"]) = (Blanc(s.CtpRectoFichier), Blanc(s.CtpVersoFichier));
        else (zones["FCTPR"], zones["FCTPV"]) = (Blanc(s.CtpRecto), Blanc(s.CtpVerso));
        if (existe)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, $"""
                UPDATE {b}.AFC010 SET {string.Join(", ", zones.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RNFICO = ?
                """, [.. zones.Values, societe, fiche]);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        else
        {
            // Création : refus si un autre poste vient de créer la même fiche (rien à verrouiller tant que la ligne n'existe pas)
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT 1 FROM {b}.AFC010 WHERE RSOC = ? AND RNFICO = ?", ct, societe, fiche))
                if (await rd.ReadAsync(ct))
                    throw new RegleMetierException($"La fiche de composition {fiche} vient d'être créée par un autre utilisateur : rechargez-la.");
            try
            {
                await TablesDb2.InsererAsync(cnx, tx, b, "AFC010", new Dictionary<string, object?>(zones) { ["RSOC"] = societe, ["RNFICO"] = fiche }, ct);
            }
            catch (OdbcException ex) when (ex.Errors.Count > 0 && ex.Errors[0].SQLState is "23000" or "23505")
            {
                throw new RegleMetierException($"La fiche de composition {fiche} vient d'être créée par un autre utilisateur : rechargez-la.");
            }
        }
    }
}
