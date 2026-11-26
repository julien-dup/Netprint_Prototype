using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Rattachement sans Analyse (FEN_TraitementsCdeFerme, Valider :655-743) : lignes proposées et réécriture des liens EDI105 +
// statut EDI100 dans une transaction (le WinDev effaçait tous les liens puis les réinsérait, sans transaction).
// =====================================================================
internal sealed class RattachementEdiDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Lignes déjà rattachées à cette ligne EDI, puis lignes de l'article du client (commande AB001) portant le n° d'appel
    // « commande-poste » et rattachées à aucune ligne EDI active (les liens d'une ligne supprimée ne bloquent pas ; comme la grille du WinDev,
    // limitée à l'article)
    public async Task<IReadOnlyList<CandidatRattachementEdi>> CandidatsAsync(int societe, LigneEdi l, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var candidats = new List<CandidatRattachementEdi>();
        // Prix net, unité et TNUM de l'unité de chaque ligne (« Prix incorrect », lot 7)
        var prix = $"""
            N.DNPUS, N.DNUV, COALESCE((SELECT MAX(U.TNUM) FROM {b}.AA00083 U
                                     WHERE U.RSOC = N.RSOC AND U.RTABLE = 'UV' AND U.RARG = N.DNUV AND U.TTAG <> '*'), 0)
            """;
        await using (var cmd = Commande(cnx, null, $"""
            SELECT N.RDOSS, N.DNDCLE, N.DNNLIG, CASE WHEN L.LELIGAD <> 0 THEN L.LELIGAD ELSE N.DNLORI END, N.DNART, N.DNIND,
                   N.DNQTEC, N.DNQTEL, N.DNDLIV, N.DNSOLD, L.LELIGAD, {prix}
            FROM {b}.EDI105 L
            JOIN {b}.NEG100 N ON N.RSOC = L.RSOC AND N.RDOSS = L.LEDOSS AND N.DNDCLE = L.LEDCLE AND N.DNNLIG = L.LELIGC
            WHERE L.RSOC = ? AND L.ID = ?
            ORDER BY N.DNDLIV, N.RDOSS, N.DNNLIG
            """, societe, l.Id))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) Ajouter(candidats, rd, 11, true, rd.Entier(10) != 0);

        if (l.CompteClient != 0 && l.Article != "")
            await using (var cmd = Commande(cnx, null, $"""
                SELECT N.RDOSS, N.DNDCLE, N.DNNLIG, N.DNLORI, N.DNART, N.DNIND, N.DNQTEC, N.DNQTEL, N.DNDLIV, N.DNSOLD, {prix}
                FROM {b}.NEG100 N
                JOIN {b}.AB001 K ON K.RSOC = N.RSOC AND K.RDOSS = N.RDOSS AND K.CCDCLE = N.DNDCLE
                WHERE N.RSOC = ? AND N.DNAPPE = ? AND N.DNSTAT = '1' AND N.DNART = ? AND N.DNIND = ? AND K.RGEN = ? AND K.RCLI = ?
                  AND NOT EXISTS (SELECT 1 FROM {b}.EDI105 L JOIN {b}.EDI100 E ON E.RSOC = L.RSOC AND E.ID = L.ID
                                  WHERE L.RSOC = N.RSOC AND L.LEDOSS = N.RDOSS AND L.LEDCLE = N.DNDCLE AND L.LELIGC = N.DNNLIG
                                    AND E.EDSTAT <> 'SU')
                ORDER BY N.DNDLIV, N.RDOSS, N.DNNLIG
                FETCH FIRST 200 ROWS ONLY
                """, societe, l.NumeroAppel, l.Article, l.Indice, l.CompteGeneral, l.CompteClient))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct)) Ajouter(candidats, rd, 10, false);
        return candidats;
    }

    // Projection du stock de l'article (procédure globale InitStockEcheance) : stock AK00F du type de stock STO005.PSTSP1 sur les
    // dépôts donnés (EDI005 hors surplus) ; entrées : restes à fabriquer des OF (AB0020 non soldés) et des commandes
    // fournisseurs (A1002 non soldées) sur les dépôts où l'article a du stock AK00F, tous dépôts s'il n'en a aucun (comme le
    // WinDev) ; sorties : restes à livrer des lignes de commande ouvertes (NEG100 statut 1, tous clients). Quantités en
    // décimal ; une date invalide est remplacée comme dans le WinDev (DNDATB, date de l'en-tête de commande fournisseur).
    public async Task<(decimal Stock, IReadOnlyList<MouvementStockEdi> Mouvements)> ProjectionStockAsync(int societe, string article, string indice,
        IReadOnlyList<int> depots, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        string typeStock;
        await using (var cmd = Commande(cnx, null, $"SELECT PSTSP1 FROM {b}.STO005 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", societe))
            typeStock = Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
        static string Marques(int n) => string.Join(", ", Enumerable.Repeat("?", n));
        decimal stock = 0;
        var depotsArticle = new List<int>();   // TmpDepots du WinDev
        if (depots.Count > 0)
            await using (var cmd = Commande(cnx, null, $"""
                SELECT PRDEP, SUM(PRQENT) FROM {b}.AK00F
                WHERE RSOC = ? AND PRTSTO = ? AND PRREF = ? AND PRIND = ? AND PRDEP IN ({Marques(depots.Count)})
                GROUP BY PRDEP
                """, [societe, typeStock, article, indice, .. depots.Cast<object?>()]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                {
                    depotsArticle.Add(rd.Entier(0));
                    stock += rd.Nombre(1);
                }

        static DateOnly? Date(int principale, int secours) => BaseDb2.DateAAAAMMJJ(principale) ?? BaseDb2.DateAAAAMMJJ(secours);
        var mouvements = new List<MouvementStockEdi>();
        async Task LireAsync(string sql, int signe, params object?[] valeurs)
        {
            await using var cmd = Commande(cnx, null, sql, valeurs);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct)) mouvements.Add(new(Date(rd.Entier(1), rd.Entier(2)), signe * rd.Nombre(0)));
        }
        await LireAsync($"""
            SELECT N.DNQTEC - N.DNQTEL, N.DNDLIV, N.DNDATB
            FROM {b}.NEG100 N
            JOIN {b}.AB001 K ON K.RSOC = N.RSOC AND K.RDOSS = N.RDOSS AND K.CCDCLE = N.DNDCLE
            WHERE N.RSOC = ? AND N.DNART = ? AND N.DNIND = ? AND N.DNSOLD <> 'O' AND N.DNQTEC > N.DNQTEL AND N.DNSTAT = '1'
            """, -1, societe, article, indice);
        await LireAsync($"""
            SELECT A.LAQTEC - A.LAQTEF, A.LADTFF, 0
            FROM {b}.AB0020 A
            JOIN {b}.AB001 K ON K.RSOC = A.RSOC AND K.RDOSS = A.RDOSS AND K.CCDCLE = A.LADCLE
            WHERE A.RSOC = ? AND A.LAART = ? AND A.LAIND = ? AND A.LASOLD <> 'O' AND A.LAQTEC > A.LAQTEF
            """, 1, societe, article, indice);
        await LireAsync($"""
            SELECT D.CDQCD2 - D.CDQLI2, D.CDAALI * 10000 + D.CDMMLI * 100 + D.CDJJLI, E.CEAALI * 10000 + E.CEMMLI * 100 + E.CEJJLI
            FROM {b}.A1002 D
            JOIN {b}.A1001 E ON E.RSOC = D.RSOC AND E.CECDE = D.CDCDE
            JOIN {b}.B500F F ON F.RSOC = E.RSOC AND F.RFOURN = E.CEFOU
            WHERE D.RSOC = ? AND D.CDREF = ? AND D.CDIND = ? AND D.CDTSTO = ? AND D.CDSOLD <> 'S' AND D.CDQCD2 > D.CDQLI2
            {(depotsArticle.Count > 0 ? $"AND D.CDDEP IN ({Marques(depotsArticle.Count)})" : "")}
            """, 1, [societe, article, indice, typeStock, .. depotsArticle.Cast<object?>()]);
        return (stock, mouvements);
    }

    // p : position de la colonne du prix net (suivie de l'unité et de son TNUM)
    private static void Ajouter(List<CandidatRattachementEdi> candidats, System.Data.Common.DbDataReader rd, int p, bool rattachee, bool creeParEdi = false)
    {
        var c = new CandidatRattachementEdi(rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Entier(3), rd.Texte(4), rd.Texte(5),
            (long)rd.Nombre(6), (long)rd.Nombre(7), BaseDb2.DateAAAAMMJJ(rd.Entier(8)), rd.Texte(9) == "O", rattachee, creeParEdi,
            rd.Nombre(p), rd.Texte(p + 1), (long)rd.Nombre(p + 2));
        if (!candidats.Any(x => x.Identifiant == c.Identifiant)) candidats.Add(c);   // un lien par ligne (B7)
    }

    // erreurPrix : EDERRPX (« Prix incorrect ») ; liens réécrits (retirés : les lignes détachées, jamais un appel créé par le tableau de bord ; ajoutés : les choisis pas encore rattachés, à condition qu'aucune
    // autre ligne EDI ne les ait pris entre-temps) et statut, réponse, quantité / date répondues, écart, à fabriquer ; false si
    // la ligne EDI a changé de statut entre-temps
    public async Task<bool> EnregistrerAsync(int societe, LigneEdi l, IReadOnlyList<CandidatRattachementEdi> detachees,
        IReadOnlyList<CandidatRattachementEdi> choisies, string statut, long quantite, DateOnly? date, string reponse, bool avecEcart,
        bool? aFabriquer, bool erreurPrix, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            var afab = aFabriquer is { } f ? $", EDAFAB = '{(f ? "O" : "N")}'" : "";
            if (await Executer(cnx, tx, $"""
                    UPDATE {b}.EDI100 SET EDSTAT = ?, EDQTER = ?, EDDTLIVR = ?, EDREPONSE = ?, EDECART = ?, EDERRPX = ?,
                           EDDATCS = CURRENT TIMESTAMP{afab}
                    WHERE RSOC = ? AND ID = ? AND EDSTAT = ?
                    """, ct, statut, quantite, date is { } d ? BaseDb2.AAAAMMJJ(d) : 0, reponse, avecEcart ? "O" : "N", erreurPrix ? "O" : "N",
                    societe, l.Id, l.Statut) == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
            foreach (var a in detachees)
                await Executer(cnx, tx, $"DELETE FROM {b}.EDI105 WHERE RSOC = ? AND ID = ? AND LEDOSS = ? AND LEDCLE = ? AND LELIGC = ?", ct,
                    societe, l.Id, a.Commande, a.Cle, a.Ligne);
            foreach (var c in choisies.Where(c => !c.Rattachee))
                if (await Executer(cnx, tx, $"""
                        INSERT INTO {b}.EDI105 (RSOC, ID, LEDOSS, LEDCLE, LELIGC, LELIGAD)
                        SELECT CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(9, 0)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)),
                               CAST(? AS NUMERIC(3, 0)), 0
                        FROM SYSIBM.SYSDUMMY1
                        WHERE NOT EXISTS (SELECT 1 FROM {b}.EDI105 L JOIN {b}.EDI100 E ON E.RSOC = L.RSOC AND E.ID = L.ID
                                          WHERE L.RSOC = ? AND L.LEDOSS = ? AND L.LEDCLE = ? AND L.LELIGC = ? AND E.EDSTAT <> 'SU')
                        """, ct, societe, l.Id, c.Commande, c.Cle, c.Ligne, societe, c.Commande, c.Cle, c.Ligne) == 0)
                    throw new RegleMetierException($"La ligne {c.Commande}/{c.Cle} ligne {c.Ligne} a été rattachée entre-temps à une autre ligne EDI : relisez.");
            await tx.CommitAsync(ct);
            return true;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task<int> Executer(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
