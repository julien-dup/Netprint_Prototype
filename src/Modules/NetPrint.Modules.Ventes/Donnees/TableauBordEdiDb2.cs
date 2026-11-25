using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Lecture du tableau de bord EDI (BTN_Chargement de FEN_TableauBordEDI, fiche §1) en requêtes paramétrées :
// EDI100 + article SPF010 + client AA0003 + adresse A500F (n° EDNUMA) + cumul des lignes NEG100 rattachées par EDI105, par
// commande / poste du client toutes versions confondues (comme la sous-requête « liv » du WinDev).
// =====================================================================
internal sealed class TableauBordEdiDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Client d'une ligne EDI pour regrouper ses versions : le client NetPrint quand il est trouvé, sinon l'identifiant EDI reçu.
    // ÉCART : le WinDev regroupait par identifiant EDI (EDIDENTC) ; un même client arrive sous deux identifiants (Dior :
    // 552065187 et 3013489010009), ce qui séparait les versions d'une même commande / poste.
    private static string CleClient(string alias) => $"CASE WHEN {alias}.EDCLI <> 0 THEN '' ELSE {alias}.EDIDENTC END";

    // Cumul des lignes rattachées : lignes distinctes (une même ligne NEG100 peut être liée à deux versions du message) ;
    // restriction : conditions sur E (EDI100) qui bornent le calcul aux lignes utiles (paramètres après la société)
    private static string Livraisons(string b, string restriction = "") => $"""
        LIV AS (
            SELECT X.EDGEN, X.EDCLI, X.CLE, X.EDCOMMANDE, X.EDPOSTE, COUNT(*) AS TOTAL,
                   SUM(CASE WHEN X.DNSOLD = 'O' THEN 1 ELSE 0 END) AS SOLDEES, SUM(X.DNQTEC) AS QTEC, SUM(X.DNQTEL) AS QTEL
            FROM (SELECT DISTINCT E.EDGEN, E.EDCLI, {CleClient("E")} AS CLE, E.EDCOMMANDE, E.EDPOSTE,
                         N.RDOSS, N.DNDCLE, N.DNNLIG, N.DNQTEC, N.DNQTEL, N.DNSOLD
                  FROM {b}.EDI100 E
                  JOIN {b}.EDI105 L ON L.RSOC = E.RSOC AND L.ID = E.ID
                  JOIN {b}.NEG100 N ON N.RSOC = L.RSOC AND N.RDOSS = L.LEDOSS AND N.DNDCLE = L.LEDCLE AND N.DNNLIG = L.LELIGC
                  WHERE E.RSOC = ?{restriction}) X
            GROUP BY X.EDGEN, X.EDCLI, X.CLE, X.EDCOMMANDE, X.EDPOSTE)
        """;

    // supplement : colonnes ajoutées après les 61 de la ligne (éditions)
    private static string Selection(string b, string supplement = "") => $"""
        SELECT A.ID, A.EDGEN, A.EDCLI, A.EDIDENTC, C.CMODIR, C.CNOM, A.EDINIT, A.EDTYPM, A.EDDATR, A.EDCOMMANDE, A.EDPOSTE,
               A.EDCONTRAT, A.EDDTCDE, A.EDAPPROV, A.EDRFIMP, A.EDART, A.EDIND, S.ADES, A.EDQTEC, A.EDDTLIV, A.EDIDENTL,
               CASE WHEN A.EDNUMA <> 0 THEN D.ALVILL ELSE A.EDVILLE END, A.EDPU, A.EDUP, A.EDERRPX, A.EDREPONSE, A.EDDATCS,
               A.EDSTAT, A.EDANOMALIE, A.EDDATO, A.EDOBSA, S.AMODEL, S.AEMBP, S.AFAM, A.EDQTER, A.EDDTLIVR, A.EDECART, A.EDAFAB,
               A.EDDATC, LIV.TOTAL, LIV.SOLDEES, LIV.QTEC, LIV.QTEL,
               A.EDNUMA, A.EDFJ, A.EDRS, A.EDRUE1, A.EDRUE2, A.EDPOST, A.EDVILLE, D.ALFJ, D.ALRS, D.ALRUE1, D.ALRUE2, D.ALPOST,
               D.ALVILL, A.EDIDENTF, A.EDIDMSG, A.EDGLNC, A.EDGLNF, C.CREPRE{supplement}
        FROM {b}.EDI100 A
        LEFT OUTER JOIN {b}.SPF010 S ON S.RSOC = A.RSOC AND S.AARTIC = A.EDART AND S.AINDIC = A.EDIND AND A.EDART <> ''
        LEFT OUTER JOIN {b}.AA0003 C ON C.RSOC = A.RSOC AND C.RGEN = A.EDGEN AND C.RCLI = A.EDCLI AND C.CTAG <> '*'
        LEFT OUTER JOIN {b}.A500F D ON D.RSOC = A.RSOC AND D.RGEN = A.EDGEN AND D.RCLI = A.EDCLI AND D.ALNLIG = A.EDNUMA AND A.EDNUMA <> 0
        LEFT OUTER JOIN LIV ON LIV.EDGEN = A.EDGEN AND LIV.EDCLI = A.EDCLI AND LIV.CLE = {CleClient("A")}
                           AND LIV.EDCOMMANDE = A.EDCOMMANDE AND LIV.EDPOSTE = A.EDPOSTE
        """;

    // Ligne entièrement livrée : toutes ses lignes rattachées livrées (Σ livré ≥ Σ commandé)
    private const string Livree = "COALESCE(LIV.TOTAL, 0) > 0 AND LIV.QTEL >= LIV.QTEC";

    // Les plus récentes d'abord pour le garde-fou (un tableau de bord sert d'abord aux messages récents), puis remises dans
    // l'ordre d'émission ; les lignes livrées sont écartées dans le SQL, avant le garde-fou
    public async Task<(IReadOnlyList<LigneEdi> Lignes, bool Tronque)> RechercherAsync(int societe, CriteresEdi c, int? impose,
        CancellationToken ct)
    {
        var (where, valeurs) = Filtres(societe, c, impose);
        var (restriction, valeursLiv) = RestrictionLivraisons(c);
        var b = Bib;
        var sql = $"""
            WITH {Livraisons(b, restriction)}
            {Selection(b)}
            WHERE {where}
            ORDER BY A.EDDATO DESC, A.ID DESC
            FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY
            """;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, sql, [societe, .. valeursLiv, .. valeurs]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var lignes = new List<LigneEdi>();
        while (await rd.ReadAsync(ct)) lignes.Add(Ligne(rd));
        var tronque = lignes.Count > LimitesRecherche.Maximum;
        if (tronque) lignes.RemoveAt(lignes.Count - 1);
        lignes.Reverse();
        return (lignes, tronque);
    }

    // Éditions « À fabriquer » / « Commandes fermes » (lot 8, FEN_AFabriquer :98-261, FEN_CommandesFermes :98-204) : mêmes
    // lectures et filtres que la recherche (client, assistante sans les lignes non attribuées, période de réception,
    // représentant imposé), plus colorimétrie, statut de l'article, 1er événement de l'article et raison sociale de livraison ;
    // triées par n° produit puis date de livraison
    public async Task<(IReadOnlyList<LigneEditionEdi> Lignes, bool Tronque)> EditionAsync(int societe, CriteresEditionEdi e, int? impose,
        CancellationToken ct)
    {
        var afab = e.Type == TypeEditionEdi.AFabriquer;
        var c = new CriteresEdi
        {
            CompteGeneral = e.CompteGeneral, CompteClient = e.CompteClient, Assistante = e.Assistante, ReceptionDu = e.ReceptionDu,
            ReceptionAu = e.ReceptionAu, Appels = afab, CommandesFermes = !afab, Livrees = true,
            EnAttente = false, Validee = false, Confirmee = false, Anomalie = false, NouvelleReference = false, NonCouvert = false, Supprimee = false,
        };
        var (where, valeurs) = Filtres(societe, c, impose);
        // À fabriquer : aucune ligne rattachée soldée ; à fabriquer et non couvert, validé ou confirmé, ou nouvelle référence
        // (les deux modes du WinDev réunis) ; commandes fermes : en attente ou en anomalie
        where += afab
            ? " AND COALESCE(LIV.SOLDEES, 0) = 0 AND ((A.EDAFAB = 'O' AND A.EDSTAT IN ('NC', 'VA', 'VM', 'CO', 'CM')) OR A.EDSTAT = 'NR')"
            : " AND A.EDSTAT IN ('AT', 'AN') AND A.EDTYPM <> '3'";   // sans les messages de suppression (David, 25/11)
        var (restriction, valeursLiv) = RestrictionLivraisons(c);
        var b = Bib;
        var supplement = ", " + $"""
                   S.ARFCOL, S.AREMPL,
                   (SELECT V.EVTXT1 FROM {b}.EVE100 V
                    WHERE V.RSOC = A.RSOC AND V.EVART = A.EDART AND V.EVIND = A.EDIND AND V.EVMOD = 0 AND V.EVCDC = 0 AND V.EVDOSS = 0
                      AND V.EVCDS = 0 AND V.EVCDPA = 0 AND V.EVCDMA = 0
                    ORDER BY V.EVLIG FETCH FIRST 1 ROW ONLY),
                   CASE WHEN A.EDNUMA <> 0 THEN D.ALRS ELSE A.EDRS END
            """;
        var sql = $"""
            WITH {Livraisons(b, restriction)}
            {Selection(b, supplement)}
            WHERE {where}
            ORDER BY COALESCE(S.AMODEL, 0), A.EDDTLIV, A.ID
            FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY
            """;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, sql, [societe, .. valeursLiv, .. valeurs]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var lignes = new List<LigneEditionEdi>();
        while (await rd.ReadAsync(ct))
            lignes.Add(new(Ligne(rd), rd.Texte(61), RegleEditionsEdi.StatutArticle(rd.Texte(62)), rd.Texte(63), rd.Texte(64)));
        var tronque = lignes.Count > LimitesRecherche.Maximum;
        if (tronque) lignes.RemoveAt(lignes.Count - 1);
        return (lignes, tronque);
    }

    // Bornes du cumul LIV reprises des critères qui portent sur la commande EDI elle-même (client, commande, poste)
    internal static (string Sql, List<object?> Valeurs) RestrictionLivraisons(CriteresEdi c)
    {
        var sql = "";
        var v = new List<object?>();
        if (c.CompteClient is > 0) { sql += " AND E.EDGEN = ? AND E.EDCLI = ?"; v.AddRange([c.CompteGeneral, c.CompteClient]); }
        if (c.Commande != "") { sql += " AND E.EDCOMMANDE = ?"; v.Add(c.Commande); }
        if (c.Poste != "") { sql += " AND E.EDPOSTE = ?"; v.Add(c.Poste); }
        return (sql, v);
    }

    // Conditions de la recherche (sans le paramètre société de la sous-requête LIV, ajouté devant)
    internal static (string Where, List<object?> Valeurs) Filtres(int societe, CriteresEdi c, int? impose)
    {
        var w = new List<string> { "A.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }

        if (c.CompteClient is > 0) Filtre("A.EDGEN = ? AND A.EDCLI = ?", c.CompteGeneral, c.CompteClient);
        if (c.Assistante != "")
        {
            // Lignes non attribuées ajoutées à celles de l'assistante (union du WinDev, sous les mêmes conditions)
            var nonAttribuees = c.EnAttente && c.Article == "" && c.ReferenceImprimee == "" && c.Commande == "";
            Filtre(nonAttribuees ? "(A.EDINIT = ? OR A.EDINIT = '')" : "A.EDINIT = ?", c.Assistante);
        }
        if (c.Commande != "") Filtre("A.EDCOMMANDE = ?", c.Commande);
        if (c.Poste != "") Filtre("A.EDPOSTE = ?", c.Poste);
        if (c.ReceptionDu is { } rd) Filtre("A.EDDATR >= ?", rd.ToDateTime(TimeOnly.MinValue));
        if (c.ReceptionAu is { } ra) Filtre("A.EDDATR < ?", ra.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (c.ConfirmationDu is { } cd) Filtre("A.EDDATC >= ?", cd.ToDateTime(TimeOnly.MinValue));
        if (c.ConfirmationAu is { } ca) Filtre("A.EDDATC < ?", ca.AddDays(1).ToDateTime(TimeOnly.MinValue));
        // ÉCART : une ligne jamais confirmée a EDDATC = 0001-01-01 ; « confirmée au … » seul la faisait remonter dans le WinDev
        if (c.ConfirmationDu is not null || c.ConfirmationAu is not null) Filtre("A.EDDATC >= ?", new DateTime(1900, 1, 1));
        if (c.Article != "") Filtre("A.EDART = ?", c.Article);
        if (c.ReferenceImprimee != "") Filtre("A.EDRFIMP = ?", c.ReferenceImprimee);
        if (c.Appels != c.CommandesFermes) w.Add(c.Appels ? "A.EDCONTRAT <> ''" : "A.EDCONTRAT = ''");
        if (c.TypesMessage() is { Count: > 0 } types) Filtre($"A.EDTYPM IN ({Marques(types.Count)})", [.. types]);
        if (c.Statuts() is { Count: > 0 } statuts) Filtre($"A.EDSTAT IN ({Marques(statuts.Count)})", [.. statuts]);
        if (impose is { } r) Filtre("C.CREPRE = ?", r);
        if (!c.Livrees) w.Add($"NOT ({Livree})");
        return (string.Join(" AND ", w), v);
    }

    private static string Marques(int n) => string.Join(", ", Enumerable.Repeat("?", n));

    public async Task<FicheLigneEdi?> LireAsync(int societe, long id, int? impose, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        LigneEdi ligne;
        int numeroAdresse;
        List<string> adresse;
        string identFournisseur, identMessage, glnClient, glnFournisseur;
        await using (var cmd = Commande(cnx, $"""
            WITH {Livraisons(b, $" AND E.EDCOMMANDE = (SELECT EDCOMMANDE FROM {b}.EDI100 WHERE RSOC = ? AND ID = ?)")}
            {Selection(b)}
            WHERE A.RSOC = ? AND A.ID = ?
            """, societe, societe, id, societe, id))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            // Représentant imposé : seulement les lignes de ses clients (client trouvé, CTAG <> '*')
            if (impose is { } r && (rd.IsDBNull(60) || rd.Entier(60) != r)) return null;
            ligne = Ligne(rd);
            numeroAdresse = rd.Entier(43);
            // Adresse : celle du n° d'adresse NetPrint s'il est connu (A500F), sinon celle reçue dans le message
            // Colonnes 44 à 49 : EDFJ, EDRS, EDRUE1, EDRUE2, EDPOST, EDVILLE ; 50 à 55 : les mêmes dans A500F
            var a500 = numeroAdresse != 0 && !rd.IsDBNull(51) ? 50 : 44;
            adresse = new[] { $"{rd.Texte(a500)} {rd.Texte(a500 + 1)}", rd.Texte(a500 + 2), rd.Texte(a500 + 3),
                    $"{rd.Texte(a500 + 4)} {rd.Texte(a500 + 5)}" }
                .Select(t => t.Trim()).Where(t => t != "").ToList();
            (identFournisseur, identMessage, glnClient, glnFournisseur) = (rd.Texte(56), rd.Texte(57), rd.Texte(58), rd.Texte(59));
        }

        // Autres messages de la même commande / poste du client (ORDERS, ORDCHG…)
        var autres = new List<LigneEdi>();
        await using (var cmd = Commande(cnx, $"""
            WITH {Livraisons(b, " AND E.EDCOMMANDE = ? AND E.EDPOSTE = ?")}
            {Selection(b)}
            WHERE A.RSOC = ? AND A.EDGEN = ? AND A.EDCLI = ? AND {CleClient("A")} = ?
              AND A.EDCOMMANDE = ? AND A.EDPOSTE = ? AND A.ID <> ?
            ORDER BY A.EDDATO, A.ID
            FETCH FIRST 100 ROWS ONLY
            """, societe, ligne.Commande, ligne.Poste, societe, ligne.CompteGeneral, ligne.CompteClient,
            ligne.CompteClient != 0 ? "" : ligne.IdentifiantClient, ligne.Commande, ligne.Poste, id))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) autres.Add(Ligne(rd));

        // Lignes rattachées à l'une des versions, et lignes au n° d'appel « commande-poste » non rattachées
        var ids = autres.Select(a => a.Id).Append(id).ToList();
        var rattachees = new List<LigneRattacheeEdi>();
        await using (var cmd = Commande(cnx, $"""
            SELECT L.ID, N.RDOSS, N.DNDCLE, N.DNNLIG, L.LELIGAD, N.DNAPPE, N.DNART, N.DNIND, N.DNQTEC, N.DNQTEL, N.DNDLIV, N.DNSOLD,
                   N.DNPUS, N.DNUV, N.DNLIGA
            FROM {b}.EDI105 L
            JOIN {b}.NEG100 N ON N.RSOC = L.RSOC AND N.RDOSS = L.LEDOSS AND N.DNDCLE = L.LEDCLE AND N.DNNLIG = L.LELIGC
            WHERE L.RSOC = ? AND L.ID IN ({Marques(ids.Count)})
            ORDER BY N.DNDLIV, N.RDOSS, N.DNNLIG, L.ID DESC
            """, [societe, .. ids.Cast<object?>()]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
            {
                var r = Rattachee(rd, rd.Entier(0), 1);
                // Une ligne liée à deux versions du message n'est montrée qu'une fois (la version la plus récente)
                if (!rattachees.Any(x => x.Commande == r.Commande && x.Cle == r.Cle && x.Ligne == r.Ligne)) rattachees.Add(r);
            }

        var nonRattachees = new List<LigneRattacheeEdi>();
        // Lignes du client (commande AB001) portant le n° d'appel, rattachées à aucune ligne EDI ; client inconnu : aucune
        if (ligne.Commande != "" && ligne.CompteClient != 0)
            await using (var cmd = Commande(cnx, $"""
                SELECT 0, N.RDOSS, N.DNDCLE, N.DNNLIG, N.DNLORI, N.DNAPPE, N.DNART, N.DNIND, N.DNQTEC, N.DNQTEL, N.DNDLIV, N.DNSOLD,
                       N.DNPUS, N.DNUV, N.DNLIGA
                FROM {b}.NEG100 N
                JOIN {b}.AB001 K ON K.RSOC = N.RSOC AND K.RDOSS = N.RDOSS AND K.CCDCLE = N.DNDCLE
                WHERE N.RSOC = ? AND N.DNAPPE = ? AND N.DNSTAT = '1' AND K.RGEN = ? AND K.RCLI = ?
                  AND NOT EXISTS (SELECT 1 FROM {b}.EDI105 L JOIN {b}.EDI100 E ON E.RSOC = L.RSOC AND E.ID = L.ID
                                  WHERE L.RSOC = N.RSOC AND L.LEDOSS = N.RDOSS AND L.LEDCLE = N.DNDCLE AND L.LELIGC = N.DNNLIG
                                    AND E.EDSTAT <> 'SU')
                ORDER BY N.DNDLIV, N.RDOSS, N.DNNLIG
                FETCH FIRST 200 ROWS ONLY
                """, societe, ligne.NumeroAppel, ligne.CompteGeneral, ligne.CompteClient))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                {
                    var r = Rattachee(rd, 0, 1);
                    if (!rattachees.Any(x => x.Commande == r.Commande && x.Cle == r.Cle && x.Ligne == r.Ligne)) nonRattachees.Add(r);
                }

        // BL des lignes rattachées (EXP010 du dossier, lignes EXP015 de la ligne de commande, date d'expédition EXP009)
        var livraisons = new List<LivraisonLigneEdi>();
        foreach (var dossier in rattachees.GroupBy(r => (r.Commande, r.Cle)))
        {
            var numeros = dossier.Select(r => r.Ligne).Distinct().ToList();
            await using var cmd = Commande(cnx, $"""
                SELECT X.HNOBL, H.HDEXAA, H.HDEXMM, H.HDEXJJ, L.DNUMLC, SUM(L.DQTE)
                FROM {b}.EXP010 X
                JOIN {b}.EXP015 L ON L.RSOC = X.RSOC AND L.DNBL = X.HNOBL AND L.DNUM = X.HNUM
                LEFT OUTER JOIN {b}.EXP009 H ON H.RSOC = X.RSOC AND H.HNOBL = X.HNOBL
                WHERE X.RSOC = ? AND X.HNODOS = ? AND X.HCLEF = ? AND L.DNUMLC IN ({Marques(numeros.Count)})
                GROUP BY X.HNOBL, H.HDEXAA, H.HDEXMM, H.HDEXJJ, L.DNUMLC
                ORDER BY X.HNOBL
                """, [societe, dossier.Key.Commande, dossier.Key.Cle, .. numeros.Cast<object?>()]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
                livraisons.Add(new(rd.Entier(0), BaseDb2.Date(rd.Entier(1), rd.Entier(2), rd.Entier(3)), dossier.Key.Commande,
                    dossier.Key.Cle, rd.Entier(4), (long)rd.Nombre(5)));
        }

        return new FicheLigneEdi(ligne, numeroAdresse, adresse, identFournisseur, identMessage, glnClient, glnFournisseur, autres,
            rattachees, [.. livraisons.OrderBy(l => l.Date).ThenBy(l => l.Bl)], nonRattachees);
    }

    private static LigneRattacheeEdi Rattachee(DbDataReader rd, long idEdi, int d) => new(
        idEdi, rd.Entier(d), rd.Texte(d + 1), rd.Entier(d + 2), rd.Entier(d + 3), rd.Texte(d + 4), rd.Texte(d + 5), rd.Texte(d + 6),
        (long)rd.Nombre(d + 7), (long)rd.Nombre(d + 8), BaseDb2.DateAAAAMMJJ(rd.Entier(d + 9)), rd.Texte(d + 10) == "O",
        rd.Nombre(d + 11), rd.Texte(d + 12), rd.Entier(d + 13));

    private static LigneEdi Ligne(DbDataReader rd) => new(
        Id: (long)rd.Nombre(0), CompteGeneral: rd.Entier(1), CompteClient: rd.Entier(2), IdentifiantClient: rd.Texte(3),
        MotDirecteur: rd.Texte(4), NomClient: rd.Texte(5), Assistante: rd.Texte(6), TypeMessage: rd.Texte(7),
        Reception: Horodatage(rd, 8), Commande: rd.Texte(9), Poste: rd.Texte(10), Contrat: rd.Texte(11),
        DateCommande: BaseDb2.DateAAAAMMJJ(rd.Entier(12)), Approvisionneur: rd.Texte(13), ReferenceImprimee: rd.Texte(14),
        Article: rd.Texte(15), Indice: rd.Texte(16), Designation: rd.Texte(17), Quantite: (long)rd.Nombre(18),
        DateLivraison: BaseDb2.DateAAAAMMJJ(rd.Entier(19)), LieuLivraison: rd.Texte(20), VilleLivraison: rd.Texte(21),
        Prix: rd.Nombre(22), UnitePrix: rd.Texte(23), ErreurPrix: rd.Texte(24) == "O", Reponse: rd.Texte(25),
        DateStatut: Horodatage(rd, 26), Statut: rd.Texte(27), Anomalie: rd.Texte(28), EmissionMessage: Horodatage(rd, 29),
        ObservationAppro: rd.Texte(30), Produit: rd.Entier(31), EmballagePar: (long)rd.Nombre(32), Famille: rd.Texte(33),
        QuantiteRepondue: (long)rd.Nombre(34), DateRepondue: BaseDb2.DateAAAAMMJJ(rd.Entier(35)), AvecEcart: rd.Texte(36) == "O",
        AFabriquer: rd.Texte(37) == "O", Confirmation: Horodatage(rd, 38), LignesLiees: rd.Entier(39), LignesSoldees: rd.Entier(40),
        QuantiteLiee: (long)rd.Nombre(41), QuantiteLivree: (long)rd.Nombre(42));

    // Horodatage DB2 (TIMESTAMP) ; la valeur par défaut 0001-01-01 vaut « vide »
    private static DateTime? Horodatage(DbDataReader rd, int i) =>
        rd.IsDBNull(i) ? null : Convert.ToDateTime(rd.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) is { Year: > 1 } d ? d : null;

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
