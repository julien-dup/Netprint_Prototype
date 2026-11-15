using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Annexes d'un article, en lecture : SPF020E / SPF020D, SPF022, SPF021, SPFNOM, SPF016 (enseignes PRT320F, codes ligne FAC020),
// FAC072, NEG100 + AB001, SPF018 (liste seulement). Requêtes de GestionArticles en SQL paramétré.
// =====================================================================
internal sealed class AnnexesArticleDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // impose : représentant imposé à l'utilisateur ; seuls les clients de ce représentant sont lus (tarifs « tous clients » compris)
    public async Task<AnnexesArticle?> LireAsync(int societe, string article, string indice, int? impose, CancellationToken ct)
    {
        var b = Bib;
        var max = LimitesRecherche.Maximum;
        object?[] cle = impose is null ? [societe, article, indice] : [societe, article, indice, impose.Value];
        // Condition sur le client d'une ligne (colonnes général / auxiliaire de la table X) pour un représentant imposé
        string Perimetre(string g, string c, bool tousClients = false) => impose is null ? "" :
            $" AND ({(tousClients ? $"X.{c} = 0 OR " : "")}EXISTS (SELECT 1 FROM {b}.AA0003 P WHERE P.RSOC = X.RSOC AND P.RGEN = X.{g} AND P.RCLI = X.{c} AND P.CREPRE = ?))";
        await using var cnx = await OuvrirAsync(ct);
        await using (var cmd = Commande(cnx, $"SELECT 1 FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?", cle[..3]))
            if (await cmd.ExecuteScalarAsync(ct) is null) return null;

        var tronque = false;
        Task<List<T>> LireArticle<T>(string sql, Func<DbDataReader, T> ligne) => Lire(sql, ligne, cle[..3]);
        async Task<List<T>> Lire<T>(string sql, Func<DbDataReader, T> ligne, object?[]? valeurs = null)
        {
            await using var cmd = Commande(cnx, $"{sql} FETCH FIRST {max + 1} ROWS ONLY", valeurs ?? cle);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            if (liste.Count <= max) return liste;
            tronque = true;
            return liste[..max];
        }
        static CodeTiers Client(DbDataReader rd, int i) =>
            rd.Entier(i + 1) == 0 ? CodeTiers.Vide : new($"{rd.Entier(i)} {rd.Entier(i + 1)}", rd.Texte(i + 2));
        string NomClient(string g, string c) =>
            $"COALESCE((SELECT MAX(K.CNOM) FROM {b}.AA0003 K WHERE K.RSOC = X.RSOC AND K.RGEN = X.{g} AND K.RCLI = X.{c}), '')";

        // Tarifs quantités : en-têtes par client et date, tranches rattachées en mémoire, les plus récentes d'abord des deux côtés
        // (une coupure au garde-fou touche les plus anciennes)
        var tranches = (await Lire($"""
            SELECT X.CGEN, X.CCLI, X.CDATEA, X.CQTMN, X.CQTMX, X.CPRXVT, X.CPRXRV, X.CUNITE, X.CDEVIS, X.CVERS, X.CHYPO FROM {b}.SPF020D X
            WHERE X.RSOC = ? AND X.CART = ? AND X.CIND = ?{Perimetre("CGEN", "CCLI", tousClients: true)}
            ORDER BY X.CDATEA DESC, X.CGEN, X.CCLI, X.CQTMN
            """, rd => (Cle: (rd.Entier(0), rd.Entier(1), rd.Entier(2)),
                Tranche: new TrancheTarif(rd.Entier(3), rd.Entier(4), rd.Nombre(5), rd.Nombre(6), rd.Texte(7),
                    rd.Entier(8) == 0 ? "" : $"{rd.Entier(8):00000} v{rd.Entier(9)} h{rd.Entier(10)}"))))
            .ToLookup(t => t.Cle, t => t.Tranche);
        var tarifs = (await Lire($"""
            SELECT X.CGEN, X.CCLI, {NomClient("CGEN", "CCLI")}, X.CDATEA, X.CCOMM FROM {b}.SPF020E X
            WHERE X.RSOC = ? AND X.CART = ? AND X.CIND = ?{Perimetre("CGEN", "CCLI", tousClients: true)} ORDER BY X.CDATEA DESC, X.CGEN, X.CCLI
            """, rd => (Cle: (rd.Entier(0), rd.Entier(1), rd.Entier(3)), Client: Client(rd, 0), Date: BaseDb2.DateAAAAMMJJ(rd.Entier(3)),
                Commentaire: rd.Texte(4))))
            .Select(e => new TarifQuantites(e.Client, e.Date, e.Commentaire, [.. tranches[e.Cle]]))
            .ToList();

        var references = await Lire($"""
            SELECT X.ARGEN, X.ARCLI, {NomClient("ARGEN", "ARCLI")}, X.ARREF FROM {b}.SPF022 X
            WHERE X.RSOC = ? AND X.AARTIC = ? AND X.AINDIC = ?{Perimetre("ARGEN", "ARCLI")} ORDER BY X.ARGEN, X.ARCLI
            """, rd => new ReferenceClientArticle(Client(rd, 0), rd.Texte(3)));

        string[] descriptions = [.. Enumerable.Range(1, 9).Select(i => $"ADESC{i}"), .. Enumerable.Range(10, 10).Select(i => $"ADES{i}")];
        var textes = await LireArticle($"""
            SELECT ALANGUE, ALDES, {string.Join(", ", descriptions)} FROM {b}.SPF021
            WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? ORDER BY ALANGUE
            """, rd => new TexteLangue(rd.Texte(0), rd.Texte(1), SansFin([.. Enumerable.Range(2, 19).Select(rd.Texte)])));

        // Nomenclature : composants de l'article, et articles dont il est composant (sa clôture est alors refusée, R10)
        var composants = await LireArticle($"""
            SELECT N.ANCOMPA, N.ANCOMPI, COALESCE((SELECT MAX(A.ADES) FROM {b}.SPF010 A WHERE A.RSOC = N.RSOC AND A.AARTIC = N.ANCOMPA
                                                   AND A.AINDIC = N.ANCOMPI), ''), N.ANQTE, N.ANOBS
            FROM {b}.SPFNOM N WHERE N.RSOC = ? AND N.AARTIC = ? AND N.AINDIC = ? ORDER BY N.ANCOMPA, N.ANCOMPI
            """, rd => new ComposantArticle(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4)));
        var utiliseDans = await LireArticle($"""
            SELECT N.AARTIC, N.AINDIC, COALESCE((SELECT MAX(A.ADES) FROM {b}.SPF010 A WHERE A.RSOC = N.RSOC AND A.AARTIC = N.AARTIC
                                                 AND A.AINDIC = N.AINDIC), ''), N.ANQTE, N.ANOBS
            FROM {b}.SPFNOM N WHERE N.RSOC = ? AND N.ANCOMPA = ? AND N.ANCOMPI = ? ORDER BY N.AARTIC, N.AINDIC
            """, rd => new ComposantArticle(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4)));

        var comptabilisation = await LireArticle($"""
            SELECT X.ACENS, COALESCE((SELECT MAX(E.ENRS) FROM {b}.PRT320F E WHERE E.RSOC = X.RSOC AND E.RENSEI = X.ACENS), ''),
                   X.ACCLIG, COALESCE((SELECT MAX(L.LLIB) FROM {b}.FAC020 L WHERE L.RSOC = X.RSOC AND L.RLIGNE = X.ACCLIG), ''), X.ACCVTE
            FROM {b}.SPF016 X WHERE X.RSOC = ? AND X.AARTIC = ? AND X.AINDIC = ? ORDER BY X.ACENS, X.ACCLIG
            """, rd => new ComptabilisationArticle(Libelle(rd.Texte(0), rd.Texte(1)), Libelle(rd.Texte(2), rd.Texte(3)), rd.Entier(4)));

        // Lignes de commande, regroupées par commande et par prix, les plus récentes d'abord (FEN_Commandes)
        var commandes = await Lire($"""
            SELECT X.CCDATA, X.CCDATM, X.CCDATJ, N.RDOSS, N.DNDCLE, X.CCREFC, COALESCE(C.CMODIR, ''), SUM(N.DNQTEC), N.DNPUS, N.DNOPT2,
                   N.DNOPT5, N.DNUV
            FROM {b}.NEG100 N JOIN {b}.AB001 X ON X.RSOC = N.RSOC AND X.RDOSS = N.RDOSS AND X.CCDCLE = N.DNDCLE
            LEFT OUTER JOIN {b}.AA0003 C ON C.RSOC = X.RSOC AND C.RGEN = X.RGEN AND C.RCLI = X.RCLI
            WHERE N.RSOC = ? AND N.DNART = ? AND N.DNIND = ?{Perimetre("RGEN", "RCLI")}
            GROUP BY X.CCDATA, X.CCDATM, X.CCDATJ, N.RDOSS, N.DNDCLE, X.CCREFC, C.CMODIR, N.DNPUS, N.DNOPT2, N.DNOPT5, N.DNUV
            ORDER BY X.CCDATA DESC, X.CCDATM DESC, X.CCDATJ DESC, N.RDOSS DESC
            """, rd => new CommandeArticle(BaseDb2.Date(rd.Entier(0), rd.Entier(1), rd.Entier(2)), rd.Entier(3), rd.Texte(4), rd.Texte(5),
                rd.Texte(6), (long)rd.Nombre(7), AnnexesArticleService.Prix(rd.Nombre(8), rd.Texte(11), rd.Texte(9) == "O", rd.Texte(10) == "O")));

        var documents = await LireArticle($"""
            SELECT ID, ABDNOM, ABDATE FROM {b}.SPF018 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? ORDER BY ABDATE DESC, ID DESC
            """, rd => new DocumentArticle(rd.Entier(0), rd.Texte(1), rd.IsDBNull(2) ? null : Convert.ToDateTime(rd.GetValue(2))));

        return new(tarifs, references, textes, composants, utiliseDans, comptabilisation, commandes, documents, tronque);
    }

    // FEN_CAArticle : factures moins avoirs par mois
    // impose : représentant imposé, seules ses ventes (HNREPR) sont comptées
    public async Task<IReadOnlyList<CaMensuel>> LireChiffreAffairesAsync(int societe, string article, string indice, int de, int a, int? impose,
        CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT HNDTFA, HNDTFM, SUM(CASE WHEN HNFA = 'A' THEN -HNTTHT ELSE HNTTHT END) FROM {Bib}.FAC072
            WHERE RSOC = ? AND HNART = ? AND HNIND = ? AND HNFA IN ('F', 'A') AND HNDTFA BETWEEN ? AND ?{(impose is null ? "" : " AND HNREPR = ?")}
            GROUP BY HNDTFA, HNDTFM ORDER BY HNDTFA, HNDTFM
            """, impose is null ? [societe, article, indice, de, a] : [societe, article, indice, de, a, impose.Value]);
        var mois = new List<CaMensuel>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            if (rd.Entier(1) is >= 1 and <= 12) mois.Add(new(rd.Entier(0), rd.Entier(1), rd.Nombre(2), 0));
        return mois;
    }

    // Contenu d'un document (SPF018) pour l'ouvrir, avec le client de son article (null : article sans client)
    public async Task<(string Nom, byte[] Contenu, CleTiers? Client)?> LireDocumentAsync(int societe, int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT D.ABDNOM, D.ABFILE, COALESCE(A.AGEN, 0), COALESCE(A.ACLI, 0) FROM {Bib}.SPF018 D
            LEFT OUTER JOIN {Bib}.SPF010 A ON A.RSOC = D.RSOC AND A.AARTIC = D.AARTIC AND A.AINDIC = D.AINDIC
            WHERE D.RSOC = ? AND D.ID = ?
            """, [societe, id]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return (rd.Texte(0), rd.IsDBNull(1) ? [] : (byte[])rd.GetValue(1), rd.Entier(3) == 0 ? null : CleTiers.Client(rd.Entier(2), rd.Entier(3)));
    }

    private static string Libelle(string code, string libelle) => code == "" ? "" : libelle == "" ? code : $"{code} · {libelle}";

    private static IReadOnlyList<string> SansFin(List<string> lignes)
    {
        var n = lignes.Count;
        while (n > 0 && lignes[n - 1] == "") n--;
        return lignes[..n];
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
