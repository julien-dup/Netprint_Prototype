using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Confirmation d'une ligne EDI (FEN_Confirmation, BTN_Valider :791-996) : dans une transaction (EDI100 et AA00082
// journalisées) :
// 1. confirmation seulement : EDI100 → CO (sans écart) ou CM (avec écart), EDDATC = EDDATCS = maintenant, à condition que la
//    ligne soit toujours validée (VA/VM) : deux postes ne confirment pas la même ligne ;
// 2. n° d'échange : compteur AA00082 « ED » + 1 (créé à 1 s'il n'existe pas, comme le WinDev), dans la transaction (le WinDev
//    lisait puis incrémentait sans verrou, B8) ;
// 3. données du message (ligne, adresse, lignes NetPrint rattachées par date) et dépôt du fichier provisoire (délégué) ;
// le tout validé ensemble.
// =====================================================================
internal sealed class ConfirmationEdiDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public delegate Task Deposer(DonneesOrdrsp donnees, int numeroEchange, string chemin400);

    public async Task ConfirmerAsync(int societe, long id, bool reemission, Deposer deposer, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            if (!reemission && await Executer(cnx, tx, $"""
                    UPDATE {b}.EDI100 SET EDSTAT = CASE WHEN EDECART = 'O' THEN 'CM' ELSE 'CO' END,
                           EDDATC = CURRENT TIMESTAMP, EDDATCS = CURRENT TIMESTAMP
                    WHERE RSOC = ? AND ID = ? AND EDSTAT IN ('VA', 'VM')
                    """, ct, societe, id) == 0)
                throw new RegleMetierException("la ligne n'est plus validée (modifiée entre-temps) : rien n'est envoyé.");

            if (await Executer(cnx, tx, $"UPDATE {b}.AA00082 SET TNUM = TNUM + 1 WHERE RSOC = ? AND RTABLE = 'ED' AND RARG = ' '", ct, societe) == 0)
                await Executer(cnx, tx, $"INSERT INTO {b}.AA00082 (RSOC, RTABLE, RARG, TNUM, TTAG) VALUES (?, 'ED', ' ', 1, ' ')", ct, societe);
            int numero;
            await using (var cmd = Commande(cnx, tx, $"SELECT TNUM FROM {b}.AA00082 WHERE RSOC = ? AND RTABLE = 'ED' AND RARG = ' '", societe))
                numero = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));

            var (donnees, chemin400) = await LireAsync(cnx, tx, societe, id, ct);
            await deposer(donnees, numero, chemin400);
            try { await tx.CommitAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Erreur au retour du commit : il a pu être fait côté serveur ; l'appelant garde le fichier provisoire
                throw new ValidationIncertaineException(ex);
            }
        }
        catch (Exception ex) when (ex is not ValidationIncertaineException)
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch (OdbcException) { }
            throw;
        }
    }

    // Chemin IFS du dépôt des ORDRSP (EDI005.PECHEM400)
    public async Task<string> CheminIfsAsync(int societe, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT PECHEM400 FROM {Bib}.EDI005 WHERE RSOC = ?";
        cmd.Parameters.Valeur(societe);
        return Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
    }

    // Ligne EDI100, adresse de livraison (A500F si le n° d'adresse est connu, sinon celle reçue), chemin IFS (EDI005.PECHEM400)
    // et quantités des lignes NetPrint rattachées par date de livraison (livrée si soldée, sinon commandée)
    private async Task<(DonneesOrdrsp, string)> LireAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, long id, CancellationToken ct)
    {
        var b = Bib;
        DonneesOrdrsp d;
        string chemin400;
        await using (var cmd = Commande(cnx, tx, $"""
            SELECT A.EDCOMMANDE, A.EDPOSTE, A.EDRFIMP, A.EDCONTRAT, A.EDREPONSE, A.EDECART, A.EDIDENTC, A.EDIDENTF, A.EDIDENTL,
                   A.EDIDMSG, A.EDGLNC, A.EDGLNF,
                   CASE WHEN D.ALNLIG IS NULL THEN A.EDRS ELSE D.ALRS END, CASE WHEN D.ALNLIG IS NULL THEN A.EDRUE1 ELSE D.ALRUE1 END,
                   CASE WHEN D.ALNLIG IS NULL THEN A.EDPOST ELSE D.ALPOST END, CASE WHEN D.ALNLIG IS NULL THEN A.EDVILLE ELSE D.ALVILL END,
                   P.PECHEM400
            FROM {b}.EDI100 A
            LEFT OUTER JOIN {b}.A500F D ON D.RSOC = A.RSOC AND D.RGEN = A.EDGEN AND D.RCLI = A.EDCLI AND D.ALNLIG = A.EDNUMA AND A.EDNUMA <> 0
            LEFT OUTER JOIN {b}.EDI005 P ON P.RSOC = A.RSOC
            WHERE A.RSOC = ? AND A.ID = ?
            """, societe, id))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException("ligne EDI introuvable.");
            d = new(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5) == "O", rd.Texte(6), rd.Texte(7),
                rd.Texte(8), rd.Texte(9), rd.Texte(10), rd.Texte(11), rd.Texte(12), rd.Texte(13), rd.Texte(14), rd.Texte(15), []);
            chemin400 = rd.Texte(16);
        }

        var livraisons = new List<(DateOnly?, long)>();
        await using (var cmd = Commande(cnx, tx, $"""
            SELECT N.DNDLIV, SUM(CASE WHEN N.DNQTEL > 0 AND N.DNSOLD = 'O' THEN N.DNQTEL ELSE N.DNQTEC END)
            FROM (SELECT DISTINCT RSOC, LEDOSS, LEDCLE, LELIGC FROM {b}.EDI105 WHERE RSOC = ? AND ID = ?) L
            JOIN {b}.NEG100 N ON N.RSOC = L.RSOC AND N.RDOSS = L.LEDOSS AND N.DNDCLE = L.LEDCLE AND N.DNNLIG = L.LELIGC
            GROUP BY N.DNDLIV
            ORDER BY N.DNDLIV
            """, societe, id))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                livraisons.Add((BaseDb2.DateAAAAMMJJ(rd.Entier(0)), (long)decimal.Truncate(rd.Nombre(1))));
        return (d with { Livraisons = livraisons }, chemin400);
    }

    private static async Task<int> Executer(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction tx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}

// Le commit a échoué au retour : la transaction a pu être validée côté serveur (statut et compteur écrits)
internal sealed class ValidationIncertaineException(Exception interne) : Exception("Validation incertaine : " + interne.Message, interne);
