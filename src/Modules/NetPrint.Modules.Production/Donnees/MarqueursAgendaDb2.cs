using System.Data.Odbc;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;
using static NetPrint.Modules.Production.Services.ReglesMarqueursAgenda;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Effets de l'enregistrement d'un en-tête de dossier (DOS500 SPVAL), réécrits sans appel IBM i, dans la transaction de
// l'en-tête (DIR100, EVE100, EVE105 sont journalisées) ; règles dans Services/ReglesMarqueursAgenda :
//   - marqueurs Direct Planning DIR100 (R39) : BAT, maquette (MAQ), BAT machine (BTM), une ligne de chaque à chaque
//     validation comme DOS500 ; statut BAT d'un OF calculé comme DIR200 d'après les lignes de BAG (AB009) ;
//   - agenda EVE100 / EVE105 (R48, programme EVE100 types 9001 BAT et 9002 maquette) pour une commande simple (type 1),
//     selon EVE005.EVABAG et le type d'événement DOS030 (heure, rappel, profils prévenus).
// =====================================================================
internal static class MarqueursAgendaDb2
{
    public static async Task MarqueursAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, EnteteDossierSaisie s, string cle,
        DateTime maintenant, CancellationToken ct)
    {
        Task Ecrire(string marqueur, string statut, string commentaire, int date1 = 0, int date2 = 0) =>
            EcrireMarqueurAsync(cnx, tx, b, societe, s.Numero, cle, marqueur, statut, commentaire, date1, date2, maintenant, ct);
        // BAG (AB009) ou maquette (ABMAQ) déjà saisis pour le dossier
        async Task<bool> Existe(string table)
        {
            await using var rd = await Db2Production.Lire(cnx, tx,
                $"SELECT 1 FROM {b}.{table} WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? FETCH FIRST 1 ROW ONLY", ct, societe, s.Numero, cle);
            return await rd.ReadAsync(ct);
        }

        if (s.Type == TypeDossier.CommandeSimple)
        {
            // Sans BAT : statut 1 ; BAT demandé et pas encore de BAG : statut 2 « Pour le … » ; sinon rien
            if (!s.Bat) await Ecrire("BAT", "1", "");
            else if (!await Existe("AB009")) await Ecrire("BAT", "2", Pour(s.DateBat));
        }
        else
            await MarqueurBatOfAsync(cnx, tx, b, societe, s.Numero, cle, s.Bat, maintenant, ct);

        if (!s.Maquette) await Ecrire("MAQ", "1", "");
        else if (!await Existe("ABMAQ")) await Ecrire("MAQ", "2", Pour(s.DateMaquette));

        await Ecrire("BTM", s.BatMachine ? "1" : "0", "");
    }

    // Marqueur Direct Planning (DIR100) : une ligne datée de maintenant
    public static async Task EcrireMarqueurAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        string marqueur, string statut, string commentaire, int date1, int date2, DateTime maintenant, CancellationToken ct)
    {
        var date = BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant));
        var heure = maintenant.Hour * 10000 + maintenant.Minute * 100 + maintenant.Second;
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            INSERT INTO {b}.DIR100 (RSOC, RDOSS, CCDCLE, MDMARQ, MDDATE, MDHEUR, MDSTAT, MDDAT1, MDDAT2, MDCOM, MDEXP)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ' ')
            """, [societe, numero, cle, marqueur, date, heure, statut, date1, date2, commentaire.Length > 30 ? commentaire[..30] : commentaire]);     // MDCOM : 30 caractères
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Statut BAT d'un OF recalculé d'après toutes ses lignes de BAG (DIR200), marqueur écrit s'il y a lieu
    public static async Task MarqueurBatOfAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle, bool batDemande,
        DateTime maintenant, CancellationToken ct)
    {
        var lignes = new List<LigneBag>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT F9ART, F9IND, F9DTRP, F9DTRR, F9DTEP, F9DTER, F9DTR, F9ACT FROM {b}.AB009
            WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? ORDER BY F9ART, F9IND, F9LIG
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
                lignes.Add(new(rd.Texte(0), rd.Texte(1), rd.Entier(2), rd.Entier(3), rd.Entier(4), rd.Entier(5), rd.Entier(6), rd.Texte(7)));
        if (StatutBatOf(lignes, batDemande) is { } st)
            await EcrireMarqueurAsync(cnx, tx, b, societe, numero, cle, "BAT", st.Statut, "", st.Date1, st.Date2, maintenant, ct);
    }

    // Paramètres de l'agenda lus une fois par enregistrement : null si l'agenda des BAG n'est pas géré (EVE005.EVABAG ≠ 'O')
    internal sealed record ContexteAgenda(string MotDirecteur, string ProfilFabricant);

    public static Task<ContexteAgenda?> ContexteAgendaAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe,
        EnteteDossierSaisie s, CancellationToken ct) =>
        ContexteAgendaAsync(cnx, tx, b, societe, "EVABAG", s.Fabricant, s.CompteGeneral, s.CompteClient, ct);

    // parametre : zone d'EVE005 qui active le type d'événement (EVABAG : 9001, 9002, 9013 ; EVARCD : 9012)
    public static async Task<ContexteAgenda?> ContexteAgendaAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string parametre,
        string fabricant, int compteGeneral, int compteClient, CancellationToken ct)
    {
        if (parametre is not ("EVABAG" or "EVARCD")) throw new ArgumentOutOfRangeException(nameof(parametre));
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT {parametre} FROM {b}.EVE005 WHERE RSOC = ?", ct, societe))
            if (!await rd.ReadAsync(ct) || rd.Texte(0) != "O") return null;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT c.CMODIR, i.RPRF FROM {b}.AA0003 c LEFT OUTER JOIN {b}.AI00F i ON i.ACINI = ? WHERE c.RSOC = ? AND c.RGEN = ? AND c.RCLI = ?
            """, ct, fabricant, societe, compteGeneral, compteClient))
            return await rd.ReadAsync(ct) ? new(rd.Texte(0), rd.Texte(1)) : new("", "");
    }

    // Agenda d'une commande simple (EVE100 SP9001) : date du BAT (9001) ou de la maquette (9002) passée de « ancienne » à
    // « nouvelle » (0 = pas de date) : suppression de l'événement du dossier, sinon mise à jour, ou création s'il n'existe pas.
    // ÉCART : la mise à jour est tentée même sans ancienne date (pas de second événement pour le même dossier) et seuls les
    // profils de l'événement du dossier (sans article) sont retirés avec lui
    public static Task AgendaAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, EnteteDossierSaisie s, string cle,
        ContexteAgenda contexte, string type, int ancienne, int nouvelle, string profil, DateTime maintenant, CancellationToken ct) =>
        AgendaObjetAsync(cnx, tx, b, societe, s.Numero, cle, "", "", contexte, type, ancienne, nouvelle,
            [TexteEvenement(contexte.MotDirecteur, s.Numero, cle, type), s.Designation1, s.Designation2, ""], true, profil, maintenant, ct);

    // Événement d'agenda d'un dossier (article à blanc) ou d'un article du dossier (BAG, DOS595) : date passée de « ancienne » à
    // « nouvelle » ; nouvelle date nulle : suppression si « supprimer » (9001, 9002 ; EVE100 ne supprime pas 9012 / 9013)
    public static async Task AgendaObjetAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        string article, string indice, ContexteAgenda contexte, string type, int ancienne, int nouvelle, string[] textes, bool supprimer,
        string profil, DateTime maintenant, CancellationToken ct)
    {
        if (ancienne == nouvelle) return;
        string[] profils;
        string gestionRappel, momentRappel, alimAgenda;
        decimal heureAgenda;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT TEPRF1, TEPRF2, TEPRF3, TEPRF4, TEPRF5, TEGRAP, TEMRAP, TEAGEN, TEHEUR FROM {b}.DOS030 WHERE RSOC = ? AND TETYPE = ?
            """, ct, societe, type))
        {
            if (!await rd.ReadAsync(ct)) return;   // type d'événement non paramétré : rien (comme EVE100)
            profils = [.. Enumerable.Range(0, 5).Select(rd.Texte)];
            (gestionRappel, momentRappel, alimAgenda, heureAgenda) = (rd.Texte(5), rd.Texte(6), rd.Texte(7), rd.Nombre(8));
        }

        object?[] cleEvt = [societe, type, numero, cle, article, indice];
        const string evenementDossier = "RSOC = ? AND EVTYPE = ? AND EVDOSS = ? AND EVDCLE = ? AND EVART = ? AND EVIND = ?";
        if (nouvelle == 0)
        {
            if (!supprimer) return;
            await Executer($"DELETE FROM {b}.EVE105 WHERE EVLIG IN (SELECT EVLIG FROM {b}.EVE100 WHERE {evenementDossier})", cleEvt);
            await Executer($"DELETE FROM {b}.EVE100 WHERE {evenementDossier}", cleEvt);
            return;
        }

        var (dateRappel, heureRappel) = Rappel(gestionRappel, momentRappel, nouvelle, heureAgenda);
        var t = textes.Select(x => Coupe(x, 50)).Concat(Enumerable.Repeat("", 4)).Take(4).Select(x => (object)(x == "" ? " " : x)).ToArray();
        var misAJour = await Executer($"""
            UPDATE {b}.EVE100 SET EVDATP = ?, EVHREP = ?, EVTXT1 = ?, EVTXT2 = ?, EVTXT3 = ?, EVDTRA = ?, EVHRRA = ?, EVTXT4 = ?
            WHERE {evenementDossier}
            """, [nouvelle, heureAgenda, t[0], t[1], t[2], dateRappel, heureRappel, t[3], .. cleEvt]);
        if (misAJour > 0) return;

        // Création : n° de ligne MAX + 1 (clé unique de EVE100, toutes sociétés) ; si un autre poste a pris le même n° entre-temps,
        // nouvel essai (l'échec d'une instruction n'annule pas la transaction), puis les profils prévenus (EVE105)
        for (var essai = 1; ; essai++)
        {
            long ligne = 1;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT COALESCE(MAX(EVLIG), 0) + 1 FROM {b}.EVE100", ct))
                if (await rd.ReadAsync(ct)) ligne = Convert.ToInt64(rd.GetValue(0));
            try
            {
                await Executer($"""
                    INSERT INTO {b}.EVE100 (EVLIG, RSOC, EVTYPE, EVDATE, EVTXT1, EVTXT2, EVTXT3, EVTXT4, EVPROF, EVDATP, EVHREP, EVAUTO, EVDOSS,
                        EVDCLE, EVMOD, EVCDC, EVCDCL, EVCDS, EVCDSL, EVCDPA, EVLGPA, EVCDMA, EVLGMA, EVDTRA, EVHRRA, EVDTFN, EVHRFN, EVART, EVIND, EVAGEN)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'O', ?, ?, 0, 0, 0, 0, 0, 0, 0, 0, 0, ?, ?, 0, 0, ?, ?, ?)
                    """, [ligne, societe, type, BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant)), t[0], t[1], t[2], t[3],
                        profil.ToUpperInvariant(), nouvelle, heureAgenda, numero, cle, dateRappel, heureRappel, article == "" ? " " : article,
                        indice == "" ? " " : indice, alimAgenda]);
            }
            catch (OdbcException ex) when (essai < 3 && ex.Errors.Count > 0 && ex.Errors[0].SQLState is "23000" or "23505")
            {
                continue;
            }
            foreach (var p in ProfilsPrevenus(profils, contexte.ProfilFabricant, profil.ToUpperInvariant()))
                await Executer($"INSERT INTO {b}.EVE105 (EVLIG, ELPPRF, ELPLRA, ELMAIE) VALUES (?, ?, 'N', 'N')", [ligne, p]);
            return;
        }

        async Task<int> Executer(string sql, object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static string Coupe(string v, int n) => v.Length > n ? v[..n] : v;
}
