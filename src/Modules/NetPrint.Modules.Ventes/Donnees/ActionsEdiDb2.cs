using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Actions sur les lignes EDI (lot 5) : faits relus pour Rafraîchir, réécriture du statut, transformation ORDCHG → ORDER
// avec reprise des liens EDI105, statut SU, assistante. Toutes les écritures sont conditionnées au statut lu : une ligne
// changée entre-temps par un autre poste n'est pas écrasée.
// =====================================================================
internal sealed class ActionsEdiDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Faits de Rafraîchir (Rafraichir() :3289-3570), dans l'ordre du WinDev
    public async Task<FaitsRafraichissement> FaitsAsync(int societe, LigneEdi l, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        string identC, identL, identF, refImprimee, commande, poste;
        await using (var rd = await Lire(cnx, $"SELECT EDIDENTC, EDIDENTL, EDIDENTF, EDRFIMP, EDCOMMANDE, EDPOSTE FROM {b}.EDI100 WHERE RSOC = ? AND ID = ?", ct, societe, l.Id))
        {
            if (!await rd.ReadAsync(ct)) throw new NetPrint.Socle.RegleMetierException("ligne EDI introuvable.");
            (identC, identL, identF, refImprimee, commande, poste) = (rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5));
        }

        bool? jourTravaille = null;
        if (l.DateLivraison is { } d)
            await using (var rd = await Lire(cnx, $"SELECT CATYPJ FROM {b}.D200F WHERE RSOC = ? AND RAN = ? AND RMOIS = ? AND RJOUR = ?", ct, societe, d.Year, d.Month, d.Day))
                if (await rd.ReadAsync(ct)) jourTravaille = rd.Texte(0) == "T";

        (int, int)? client = null;
        await using (var rd = await Lire(cnx, $"SELECT RGEN, RCLI FROM {b}.AA0003 WHERE RSOC = ? AND CPARTE = ? AND CTAG <> '*' FETCH FIRST 1 ROW ONLY", ct, societe, identC))
            if (identC != "" && await rd.ReadAsync(ct)) client = (rd.Entier(0), rd.Entier(1));

        int? adresse = null;
        bool[]? jours = null;
        if (client is var (gen, cli))
        {
            await using (var rd = await Lire(cnx, $"SELECT ALNLIG FROM {b}.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND ALPARTE = ? AND ALTAG <> '*' FETCH FIRST 1 ROW ONLY", ct, societe, gen, cli, identL))
                if (identL != "" && await rd.ReadAsync(ct)) adresse = rd.Entier(0);
            if (adresse is { } a)
                foreach (var n in a == 0 ? new[] { 0 } : new[] { a, 0 })
                {
                    await using var rd = await Lire(cnx, $"""
                        SELECT JLLUND, JLMARD, JLMERC, JLJEUD, JLVEND, JLSAME FROM {b}.PRT053F
                        WHERE RSOC = ? AND RNAL = ? AND RGEN = ? AND RCLI = ?
                          AND (JLLUND = 'O' OR JLMARD = 'O' OR JLMERC = 'O' OR JLJEUD = 'O' OR JLVEND = 'O' OR JLSAME = 'O')
                        FETCH FIRST 1 ROW ONLY
                        """, ct, societe, n, gen, cli);
                    if (!await rd.ReadAsync(ct)) continue;
                    jours = [.. Enumerable.Range(0, 6).Select(i => rd.Texte(i) == "O")];
                    break;
                }
        }

        bool fournisseur;
        await using (var rd = await Lire(cnx, $"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND CREFFO = ? AND CTAG <> '*' FETCH FIRST 1 ROW ONLY", ct, societe, identF))
            fournisseur = identF != "" && await rd.ReadAsync(ct);

        // Article par la référence imprimée (B4 corrigé : celui du client d'abord, puis actif, remplacé, clôturé)
        (string, string, string)? article = null;
        if (refImprimee != "")
            await using (var rd = await Lire(cnx, $"""
                SELECT AARTIC, AINDIC, AREMPL FROM {b}.SPF010
                WHERE RSOC = ? AND ARFIMP = ? AND ASTK = 'O' AND AREMPL IN ('N', 'O', 'C')
                ORDER BY CASE WHEN AGEN = ? AND ACLI = ? THEN 0 ELSE 1 END, CASE AREMPL WHEN 'N' THEN 0 WHEN 'O' THEN 1 ELSE 2 END, AARTIC, AINDIC
                FETCH FIRST 1 ROW ONLY
                """, ct, societe, refImprimee, client?.Item1 ?? 0, client?.Item2 ?? 0))
                if (await rd.ReadAsync(ct)) article = (rd.Texte(0), rd.Texte(1), rd.Texte(2));

        // Appel au n° « commande-poste » sur l'article ; « non rattaché » : rattaché à aucune ligne EDI non supprimée (sinon
        // une ligne non couverte qui a déjà ses appels passerait en « Ligne de commande déjà créée »)
        var (existe, nonRattache) = (false, false);
        if (article is var (art, ind, _))
            await using (var rd = await Lire(cnx, $"""
                SELECT COUNT(*),
                       SUM(CASE WHEN (SELECT COUNT(*) FROM {b}.EDI105 L JOIN {b}.EDI100 E ON E.RSOC = L.RSOC AND E.ID = L.ID
                                      WHERE L.RSOC = N.RSOC AND L.LEDOSS = N.RDOSS AND L.LEDCLE = N.DNDCLE AND L.LELIGC = N.DNNLIG
                                        AND E.EDSTAT <> 'SU') = 0 THEN 1 ELSE 0 END)
                FROM {b}.NEG100 N
                WHERE N.RSOC = ? AND N.DNAPPE = ? AND N.DNART = ? AND N.DNIND = ?
                """, ct, societe, TraitementAppelsEdiDb2.Tronquer(CodesEdi.NumeroAppel(commande, poste), 15), art, ind))
                if (await rd.ReadAsync(ct)) (existe, nonRattache) = (rd.Entier(0) > 0, rd.Entier(1) > 0);

        // Doublon : ligne « nouvelle commande » **reçue avant** celle-ci pour la même commande / poste du même client, comme
        // le décodeur PHP (controleNonPresenceEDI100) ; le WinDev avait une requête invalide (B3). Ne comptent pas : les
        // lignes supprimées, et la version dont cette ligne a repris les liens (ORDCHG transformé : même commande, pas un
        // doublon)
        bool doublon;
        await using (var rd = await Lire(cnx, $"""
            SELECT 1 FROM {b}.EDI100 D WHERE D.RSOC = ? AND TRIM(D.EDCOMMANDE) = ? AND TRIM(D.EDPOSTE) = ? AND D.EDTYPM = '1'
              AND D.ID < ? AND D.EDSTAT <> 'SU' AND D.EDIDENTC = ?
              AND NOT EXISTS (SELECT 1 FROM {b}.EDI105 A JOIN {b}.EDI105 B ON B.RSOC = A.RSOC AND B.LEDOSS = A.LEDOSS
                                AND B.LEDCLE = A.LEDCLE AND B.LELIGC = A.LELIGC
                              WHERE A.RSOC = D.RSOC AND A.ID = D.ID AND B.ID = ?)
            FETCH FIRST 1 ROW ONLY
            """, ct, societe, commande, poste, l.Id, identC, l.Id))
            doublon = await rd.ReadAsync(ct);

        return new(jourTravaille, client, adresse, jours, fournisseur, article, nonRattache, existe, doublon);
    }

    // Statut et anomalie de Rafraîchir (:3593-3606), avec client, adresse et article trouvés ; false si la ligne a changé de
    // statut entre-temps
    public async Task<bool> RafraichirAsync(int societe, LigneEdi l, string statut, string anomalie, FaitsRafraichissement f, CancellationToken ct)
    {
        var colonnes = new List<string> { "EDANOMALIE = ?", "EDSTAT = ?", "EDDATCS = CURRENT TIMESTAMP" };
        var valeurs = new List<object?> { TraitementAppelsEdiDb2.Tronquer(anomalie, 200), statut };
        if (f.Client is var (gen, cli))
        {
            colonnes.Add("EDGEN = ?, EDCLI = ?");
            valeurs.AddRange([gen, cli]);
        }
        if (f.Adresse is { } a and not 0)
        {
            colonnes.Add("EDNUMA = ?");
            valeurs.Add(a);
        }
        if (f.Article is var (art, ind, _))
        {
            colonnes.Add("EDART = ?, EDIND = ?");
            valeurs.AddRange([art, ind]);
        }
        valeurs.AddRange([societe, l.Id, l.Statut]);
        await using var cnx = await OuvrirAsync(ct);
        return await Executer(cnx, null, $"UPDATE {Bib}.EDI100 SET {string.Join(", ", colonnes)} WHERE RSOC = ? AND ID = ? AND EDSTAT = ?", ct, [.. valeurs]) == 1;
    }

    // ORDCHG → ORDER (OPT_Transformer) : type 1, en attente, puis liens EDI105 de la dernière version validée (VA/VM/CO/CM)
    // de la même commande / poste / article du client recopiés sur cette ligne (le WinDev les copiait dans l'autre sens, avec
    // une requête invalide : B2) ; nombre de liens repris, null si la ligne a changé entre-temps
    public async Task<int?> TransformerAsync(int societe, LigneEdi l, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            if (await Executer(cnx, tx, $"""
                    UPDATE {b}.EDI100 SET EDTYPM = '1', EDSTAT = 'AT', EDANOMALIE = '', EDDATCS = CURRENT TIMESTAMP
                    WHERE RSOC = ? AND ID = ? AND EDTYPM = '2' AND EDSTAT IN ('AT', 'AN')
                    """, ct, societe, l.Id) == 0)
            {
                await tx.RollbackAsync(ct);
                return null;
            }
            var liens = await Executer(cnx, tx, $"""
                INSERT INTO {b}.EDI105 (RSOC, ID, LEDOSS, LEDCLE, LELIGC, LELIGAD)
                SELECT S.RSOC, CAST(? AS NUMERIC(9, 0)), S.LEDOSS, S.LEDCLE, S.LELIGC, S.LELIGAD FROM {b}.EDI105 S
                WHERE S.RSOC = ? AND S.ID = (SELECT MAX(V.ID) FROM {b}.EDI100 V
                                             WHERE V.RSOC = ? AND TRIM(V.EDCOMMANDE) = ? AND TRIM(V.EDPOSTE) = ? AND V.EDART = ?
                                               AND V.EDIND = ? AND V.EDIDENTC = (SELECT EDIDENTC FROM {b}.EDI100 WHERE RSOC = ? AND ID = ?)
                                               AND V.EDSTAT IN ('VA', 'VM', 'CO', 'CM') AND V.ID <> ?)
                  AND NOT EXISTS (SELECT 1 FROM {b}.EDI105 T WHERE T.RSOC = S.RSOC AND T.ID = ? AND T.LEDOSS = S.LEDOSS
                                  AND T.LEDCLE = S.LEDCLE AND T.LELIGC = S.LELIGC)
                """, ct, l.Id, societe, societe, l.Commande.Trim(), l.Poste.Trim(), l.Article, l.Indice, societe, l.Id, l.Id, l.Id);
            await tx.CommitAsync(ct);
            return liens;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // Lignes NetPrint de cette ligne EDI aussi rattachées à une autre ligne EDI non supprimée (versions d'une même commande)
    public async Task<HashSet<(int Commande, string Cle, int Ligne)>> LiensPartagesAsync(int societe, long id, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"""
            SELECT L.LEDOSS, L.LEDCLE, L.LELIGC FROM {b}.EDI105 L
            WHERE L.RSOC = ? AND L.ID = ?
              AND EXISTS (SELECT 1 FROM {b}.EDI105 A JOIN {b}.EDI100 E ON E.RSOC = A.RSOC AND E.ID = A.ID
                          WHERE A.RSOC = L.RSOC AND A.LEDOSS = L.LEDOSS AND A.LEDCLE = L.LEDCLE AND A.LELIGC = L.LELIGC
                            AND A.ID <> L.ID AND E.EDSTAT <> 'SU')
            """, ct, societe, id);
        var partages = new HashSet<(int, string, int)>();
        while (await rd.ReadAsync(ct)) partages.Add((rd.Entier(0), rd.Texte(1), rd.Entier(2)));
        return partages;
    }

    // Statut SU (BTN_Suivant cas SUPPR : la ligne n'est pas effacée) ; false si elle a changé de statut entre-temps
    public async Task<bool> SupprimerAsync(int societe, long id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await Executer(cnx, null, $"""
            UPDATE {Bib}.EDI100 SET EDSTAT = 'SU', EDDATCS = CURRENT TIMESTAMP
            WHERE RSOC = ? AND ID = ? AND EDSTAT IN ('AN', 'AT', 'NC', 'NR')
            """, ct, societe, id) == 1;
    }

    // Code d'assistante : profil AI00F « assistante de fabrication » (ACFAB = 'O'), comme FEN_ChangementAssistante.Controle
    public async Task<bool> AssistanteExisteAsync(string code, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Lire(cnx, $"SELECT 1 FROM {Bib}.AI00F WHERE ACINI = ? AND ACFAB = 'O' FETCH FIRST 1 ROW ONLY", ct, code);
        return await rd.ReadAsync(ct);
    }

    public async Task ChangerAssistanteAsync(int societe, long id, string code, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await Executer(cnx, null, $"UPDATE {Bib}.EDI100 SET EDINIT = ? WHERE RSOC = ? AND ID = ?", ct, code, societe, id);
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static async Task<System.Data.Common.DbDataReader> Lire(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        var cmd = Commande(cnx, null, sql, valeurs);
        return await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.Default, ct);
    }

    private static async Task<int> Executer(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
