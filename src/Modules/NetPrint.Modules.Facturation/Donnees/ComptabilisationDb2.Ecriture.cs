using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Facturation.Donnees;

// Pièce à écrire : facture (clé FAC080 : n°, date ; règlement, relevé, représentant), société comptable et écritures calculées
// (comptabilisables)
internal sealed record PieceAEcrire(EnteteEcritures Facture, int SocieteComptable, PieceComptable Piece);

// Pièce écrite dans le sas : n° interne RINT de la pièce (avec RWS = « EB », il l'identifie pour la comptabilité) ; Remplacee :
// regénération d'une pièce qui était encore dans le sas
internal sealed record PieceEcrite(int Numero, DateOnly Date, int SocieteComptable, long NumeroInterne, int Lignes, bool Remplacee);

// =====================================================================
// Comptabilisation (FAC212 marquage + FAC21C, PTYPEC 15), en une transaction (corrige A2 : le RPG marquait la facture avant
// d'écrire le sas) :
//  - FAC080 : FDCOMP = O, date de comptabilisation FDCODA / M / J, seulement si la facture n'est pas déjà comptabilisée (un
//    passage concurrent ou un écran resté ouvert est refusé, sans rien écrire) ;
//  - sas de la comptabilité (ANA230 de Db2:BibliothequeCompta, ANA11F par défaut) : une ligne par écriture, comme FAC21C sans
//    centralisation (folio PRT, RWS EB, monnaie E, RLIGNE / RNUMF de 1 à n, un n° interne par pièce).
// Une comptabilisation à la fois par société comptable : verrou PRTLCK « COMPTA » + société, inséré puis supprimé DANS la
// transaction (jamais validé, donc jamais orphelin ; une autre transaction qui l'insère attend la fin de celle-ci) : deux passages
// ne peuvent pas prendre les mêmes n° internes. (Un LOCK TABLE sur ANA230 n'est pas libéré au commit : il reste attaché à la
// connexion du pool.)
// N° interne RINT : horodatage AAMMJJhhmmss (format des pièces récentes d'ANA200), sans l'attente active du RPG (A12) : une
// seconde de MOINS par pièce à partir de maintenant, en sautant les n° déjà pris pour la société (sas, chronologue ANA220,
// historique ANA200). En remontant le temps, un lot ne prend aucun n° qu'un passage de FAC21C (qui part de l'heure courante)
// pourrait prendre ensuite.
// Pièce déjà en comptabilité (même société comptable, folio PRT, code EB, n° de pièce et date, quel que soit le journal : une
// pièce passée sous un ancien journal est reconnue) : vérifiée de nouveau sous verrou ; la comptabilisation refuse une pièce
// présente dans le sas ou intégrée (ANA220 / ANA200), la regénération (factures déjà comptabilisées, FDCOMP = O) supprime les
// lignes de la pièce encore dans le sas avant de la réécrire (refus si elle n'y est plus : intégrée entre-temps) et refuse une
// pièce intégrée ; elle garde la date de comptabilisation d'origine (FDCODA / M / J). Pièces centralisées de FAC21C (PCENT = O,
// sans n° de pièce) : non reconnues, la centralisation n'est pas reprise.
// Le sas et FAC080 sont journalisés (ANAJRN / NP11JRN) : une seule transaction. Écritures groupées par paquets de factures.
// =====================================================================
internal sealed partial class ComptabilisationDb2
{
    private const int Paquet = 50;
    private const int ValeursParLigne = 20, LignesParInsert = 200;

    private string BibCompta => BaseDb2.Bibliotheque(string.IsNullOrWhiteSpace(config["Db2:BibliothequeCompta"]) ? "ANA11F" : config["Db2:BibliothequeCompta"]);

    private delegate Task<int> Execution(string sql, IEnumerable<object?> valeurs);

    private static Execution Executeur(OdbcConnection cnx, OdbcTransaction tx, CancellationToken ct) => async (sql, v) =>
    {
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var x in v) cmd.Parameters.Valeur(x is string t && t == "" ? " " : x);
        return await cmd.ExecuteNonQueryAsync(ct);
    };

    public async Task<List<PieceEcrite>> EcrireAsync(int societe, IReadOnlyList<PieceAEcrire> pieces, bool regeneration, DateTime maintenant,
        CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var executer = Executeur(cnx, tx, ct);
        var valide = false;
        try
        {
            var societesComptables = await VerrouillerAsync(executer, pieces);
            var etats = await EtatsAsync(cnx, tx, pieces, ct);
            EtatEnComptabilite Etat(PieceAEcrire p) => etats.GetValueOrDefault((p.Facture.Numero, p.Facture.Date));
            if (pieces.FirstOrDefault(p => JournalComptable.Ecartee(Etat(p), regeneration)) is { } deja)
                throw new RegleMetierException($"La pièce {deja.Piece.Piece} de la facture {deja.Facture.Numero} est arrivée en comptabilité depuis la "
                    + "préparation : préparez à nouveau. Rien n'a été écrit.");
            var internes = new Dictionary<int, Queue<long>>();
            foreach (var g in pieces.GroupBy(p => p.SocieteComptable))
                internes[g.Key] = new(await NumerosInternesAsync(cnx, tx, g.Key, maintenant, g.Count(), ct));

            var ecrites = new List<PieceEcrite>();
            var jour = DateOnly.FromDateTime(maintenant);
            foreach (var paquet in pieces.Chunk(Paquet))
            {
                await MarquerAsync(executer, societe, paquet, regeneration, jour);

                // Regénération : lignes encore dans le sas de chaque pièce, supprimées avant d'être réécrites ; plus aucune ligne : la
                // pièce vient d'être intégrée par la comptabilité (qui ne pose pas le verrou), refus
                foreach (var p in paquet.Where(p => Etat(p) == EtatEnComptabilite.DansLeSas))
                    if (await executer($"""
                            DELETE FROM {BibCompta}.ANA230 WHERE RSOC = ? AND RFOLIO = 'PRT' AND RWS = 'EB' AND RPIECE = ?
                            AND RDATA = ? AND RDATM = ? AND RDATJ = ?
                            """, [p.SocieteComptable, p.Piece.Piece, p.Piece.Date.Year, p.Piece.Date.Month, p.Piece.Date.Day]) == 0)
                        throw new RegleMetierException($"La pièce {p.Piece.Piece} de la facture {p.Facture.Numero} vient d'être intégrée en comptabilité : "
                            + "préparez à nouveau. Rien n'a été écrit.");

                var valeurs = new List<object?>();
                foreach (var p in paquet)
                {
                    var (f, e) = (p.Facture, p.Piece);
                    var rint = internes[p.SocieteComptable].Dequeue();
                    for (var i = 0; i < e.Ecritures.Count; i++)
                    {
                        var l = e.Ecritures[i];
                        valeurs.AddRange([p.SocieteComptable, e.Date.Year, e.Date.Month, e.Date.Day, e.Journal, i + 1, i + 1, e.Piece,
                            l.Compte.General, l.Compte.Auxiliaire, e.Libelle, l.Montant, l.Sens.ToString(), BaseDb2.AAAAMMJJ(e.Echeance),
                            e.Date.Day * 1000000 + e.Date.Month * 10000 + e.Date.Year, l.CodeTva, f.Reglement, f.Releve,
                            f.Representant.ToString("D3"), rint]);
                    }
                    ecrites.Add(new PieceEcrite(f.Numero, f.Date, p.SocieteComptable, rint, e.Ecritures.Count, Etat(p) == EtatEnComptabilite.DansLeSas));
                }
                // Au plus LignesParInsert lignes par INSERT (nombre de marqueurs borné, quelle que soit la taille des factures)
                foreach (var bloc in valeurs.Chunk(ValeursParLigne * LignesParInsert))
                    await executer($"""
                        INSERT INTO {BibCompta}.ANA230 (RSOC, RDATA, RDATM, RDATJ, RFOLIO, RJAL, RLIGNE, RNUMF, RPIECE, RGEN, RAUX, RLIB, RMONT,
                            RMEUR, RSENS, RDECH, RDATO, RGENC, RAUXC, RTVA, RRGLT, RRELE, RREP, RWS, RINT, RMORI)
                        VALUES {string.Join(", ", Enumerable.Repeat("(?, ?, ?, ?, 'PRT', ?, ?, ?, ?, ?, ?, ?, 0, ?, ?, ?, ?, 0, 0, ?, ?, ?, ?, 'EB', ?, 'E')", bloc.Length / ValeursParLigne))}
                        """, bloc);
            }
            await DeverrouillerAsync(executer, societesComptables);
            await tx.CommitAsync(ct);
            valide = true;
            return ecrites;
        }
        finally
        {
            if (!valide) try { await tx.RollbackAsync(CancellationToken.None); } catch (OdbcException) { }
        }
    }

    // Verrou PRTLCK « COMPTA » de chaque société comptable des pièces, dans la transaction (voir l'en-tête)
    private async Task<List<int>> VerrouillerAsync(Execution executer, IReadOnlyList<PieceAEcrire> pieces)
    {
        var societesComptables = pieces.Select(p => p.SocieteComptable).Distinct().Order().ToList();
        foreach (var s in societesComptables)
        {
            try { await executer($"INSERT INTO {Bib}.PRTLCK (PLFIC, PLCLE, PLPROF) VALUES ('COMPTA', ?, 'NETPRINT')", [$"{s:0000}"]); }
            // Verrou tenu par une autre comptabilisation (SQL0913 au bout du délai d'attente) ou validé par erreur (clé en double)
            catch (OdbcException ex) when (ex.Message.Contains("SQL0913") || ex.Errors.Count > 0 && ex.Errors[0].SQLState is "23505" or "23000")
            {
                throw new RegleMetierException($"Une comptabilisation est déjà en cours pour la société comptable {s} : réessayez dans un moment. Rien n'a été écrit.");
            }
        }
        return societesComptables;
    }

    private async Task DeverrouillerAsync(Execution executer, IEnumerable<int> societesComptables)
    {
        foreach (var s in societesComptables)
            await executer($"DELETE FROM {Bib}.PRTLCK WHERE PLFIC = 'COMPTA' AND PLCLE = ?", [$"{s:0000}"]);
    }

    // Factures du paquet marquées comptabilisées (FDCOMP = O et date du jour ; regénération : déjà comptabilisées, date d'origine
    // gardée) : toutes, sinon refus
    private async Task MarquerAsync(Execution executer, int societe, IReadOnlyCollection<PieceAEcrire> paquet, bool regeneration, DateOnly jour)
    {
        var cles = string.Join(" OR ", paquet.Select(_ => "(RNFAC = ? AND FDANNE = ? AND FDMOIS = ? AND FDJOUR = ?)"));
        var facturesPaquet = paquet.SelectMany(p => new object[] { p.Facture.Numero, p.Facture.Date.Year, p.Facture.Date.Month, p.Facture.Date.Day });
        var marquees = regeneration
            ? await executer($"""
                UPDATE {Bib}.FAC080 SET FDCOMP = 'O'
                WHERE RSOC = ? AND FDEDT = 'O' AND FDEDIT <> 'S' AND FDCOMP = 'O' AND ({cles})
                """, [societe, .. facturesPaquet])
            : await executer($"""
                UPDATE {Bib}.FAC080 SET FDCOMP = 'O', FDCODA = ?, FDCODM = ?, FDCODJ = ?
                WHERE RSOC = ? AND FDEDT = 'O' AND FDEDIT <> 'S' AND FDCOMP <> 'O' AND ({cles})
                """, [jour.Year, jour.Month, jour.Day, societe, .. facturesPaquet]);
        if (marquees != paquet.Count)
            throw new RegleMetierException("Des factures viennent d'être comptabilisées ou modifiées : préparez à nouveau la comptabilisation. Rien n'a été écrit.");
    }

    // Pièce de chaque facture en comptabilité (factures absentes du dictionnaire : pièce absente)
    public async Task<Dictionary<(int Numero, DateOnly Date), EtatEnComptabilite>> EtatsAsync(IReadOnlyList<PieceAEcrire> pieces, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return await EtatsAsync(cnx, null, pieces, ct);
    }

    private async Task<Dictionary<(int Numero, DateOnly Date), EtatEnComptabilite>> EtatsAsync(OdbcConnection cnx, OdbcTransaction? tx,
        IReadOnlyList<PieceAEcrire> pieces, CancellationToken ct)
    {
        // (société comptable, n° de pièce, date AAAAMMJJ) → état trouvé ; intégrée l'emporte sur « dans le sas »
        var trouves = new Dictionary<(int, string, int), EtatEnComptabilite>();
        foreach (var g in pieces.GroupBy(p => p.SocieteComptable))
            foreach (var paquet in g.Select(p => p.Piece.Piece).Distinct().Chunk(100))
            {
                var dans = string.Join(", ", paquet.Select(_ => "?"));
                await using var rd = await Lecteur.ExecuterAsync(cnx, tx, $"""
                    SELECT DISTINCT RPIECE, RDATA * 10000 + RDATM * 100 + RDATJ, 'S' FROM {BibCompta}.ANA230
                    WHERE RSOC = ? AND RFOLIO = 'PRT' AND RWS = 'EB' AND RPIECE IN ({dans})
                    UNION SELECT DISTINCT QPIEC, QDATO, 'I' FROM {BibCompta}.ANA220
                    WHERE RSOC = ? AND QFOLIO = 'PRT' AND QECR = 'EB' AND QPIEC IN ({dans})
                    UNION SELECT DISTINCT MPIEC, MDATO, 'I' FROM {BibCompta}.ANA200
                    WHERE RSOC = ? AND MFOLIO = 'PRT' AND MECR = 'EB' AND MPIEC IN ({dans})
                    """, ct, [g.Key, .. paquet, g.Key, .. paquet, g.Key, .. paquet]);
                while (await rd.ReadAsync(ct))
                {
                    var cle = (g.Key, rd.Texte(0), rd.Entier(1));
                    var etat = rd.Texte(2) == "I" ? EtatEnComptabilite.Integree : EtatEnComptabilite.DansLeSas;
                    if (etat == EtatEnComptabilite.Integree || !trouves.ContainsKey(cle)) trouves[cle] = etat;
                }
            }
        var etats = new Dictionary<(int Numero, DateOnly Date), EtatEnComptabilite>();
        foreach (var p in pieces)
            if (trouves.TryGetValue((p.SocieteComptable, p.Piece.Piece, BaseDb2.AAAAMMJJ(p.Piece.Date)), out var etat))
                etats[(p.Facture.Numero, p.Facture.Date)] = etat;
        return etats;
    }

    // N° interne de la pièce de chaque facture déjà en comptabilité (sas, chronologue ANA220 ou historique ANA200 ; le plus récent
    // si la pièce a été regénérée) : messages inter-sociétés refaits sans réécrire le sas
    public async Task<Dictionary<(int Numero, DateOnly Date), long>> NumerosInternesDesPiecesAsync(IReadOnlyList<PieceAEcrire> pieces,
        CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var trouves = new Dictionary<(int, string, int), long>();
        foreach (var g in pieces.GroupBy(p => p.SocieteComptable))
            foreach (var paquet in g.Select(p => p.Piece.Piece).Distinct().Chunk(100))
            {
                var dans = string.Join(", ", paquet.Select(_ => "?"));
                await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
                    SELECT DISTINCT RPIECE, RDATA * 10000 + RDATM * 100 + RDATJ, RINT FROM {BibCompta}.ANA230
                    WHERE RSOC = ? AND RFOLIO = 'PRT' AND RWS = 'EB' AND RPIECE IN ({dans})
                    UNION SELECT DISTINCT QPIEC, QDATO, QINT FROM {BibCompta}.ANA220
                    WHERE RSOC = ? AND QFOLIO = 'PRT' AND QECR = 'EB' AND QPIEC IN ({dans})
                    UNION SELECT DISTINCT MPIEC, MDATO, MINT FROM {BibCompta}.ANA200
                    WHERE RSOC = ? AND MFOLIO = 'PRT' AND MECR = 'EB' AND MPIEC IN ({dans})
                    """, ct, [g.Key, .. paquet, g.Key, .. paquet, g.Key, .. paquet]);
                while (await rd.ReadAsync(ct))
                {
                    var cle = (g.Key, rd.Texte(0), rd.Entier(1));
                    var interne = (long)rd.Nombre(2);
                    if (!trouves.TryGetValue(cle, out var deja) || interne > deja) trouves[cle] = interne;
                }
            }
        var internes = new Dictionary<(int Numero, DateOnly Date), long>();
        foreach (var p in pieces)
            if (trouves.TryGetValue((p.SocieteComptable, p.Piece.Piece, BaseDb2.AAAAMMJJ(p.Piece.Date)), out var interne))
                internes[(p.Facture.Numero, p.Facture.Date)] = interne;
        return internes;
    }

    // N° internes libres pour la société comptable (RWS / MECR = « EB »), en remontant le temps à partir de maintenant ; les n° pris
    // sont lus par fenêtre, et la fenêtre suivante est lue tant qu'il en manque
    private async Task<List<long>> NumerosInternesAsync(OdbcConnection cnx, OdbcTransaction tx, int societeComptable, DateTime depart,
        int nombre, CancellationToken ct)
    {
        var resultat = new List<long>();
        var haut = depart;
        while (resultat.Count < nombre)
        {
            var bas = haut.AddSeconds(-(2 * (nombre - resultat.Count) + 600));
            var (du, au) = (NumeroInterne(bas), NumeroInterne(haut));
            var pris = new HashSet<long>();
            await using (var rd = await Lecteur.ExecuterAsync(cnx, tx, $"""
                SELECT RINT FROM {BibCompta}.ANA230 WHERE RSOC = ? AND RWS = 'EB' AND RINT BETWEEN ? AND ?
                UNION SELECT QINT FROM {BibCompta}.ANA220 WHERE RSOC = ? AND QECR = 'EB' AND QINT BETWEEN ? AND ?
                UNION SELECT MINT FROM {BibCompta}.ANA200 WHERE RSOC = ? AND MECR = 'EB' AND MINT BETWEEN ? AND ?
                """, ct, societeComptable, du, au, societeComptable, du, au, societeComptable, du, au))
                while (await rd.ReadAsync(ct)) pris.Add((long)rd.Nombre(0));
            resultat.AddRange(NumerosInternes(haut, bas, nombre - resultat.Count, pris));
            haut = bas.AddSeconds(-1);
        }
        return resultat;
    }

    // AAMMJJhhmmss
    public static long NumeroInterne(DateTime t) =>
        ((t.Year % 100) * 10000L + t.Month * 100 + t.Day) * 1000000L + t.Hour * 10000 + t.Minute * 100 + t.Second;

    // Au plus « nombre » n°, de seconde en seconde de haut vers bas (compris), en sautant ceux déjà pris
    public static IEnumerable<long> NumerosInternes(DateTime haut, DateTime bas, int nombre, IReadOnlySet<long> pris)
    {
        var n = 0;
        for (var t = haut; t >= bas && n < nombre; t = t.AddSeconds(-1))
        {
            var numero = NumeroInterne(t);
            if (pris.Contains(numero)) continue;
            n++;
            yield return numero;
        }
    }
}
