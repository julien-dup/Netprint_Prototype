using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// Accès aux données de la disponibilité article : interface pour tester le service sans base
internal interface ISourceDisponibilite
{
    // Nom, représentant et type de commande (AA0003.CDTCDE : 1 = commande ferme) du client ; null s'il n'existe pas
    Task<(string Nom, int Representant, bool CommandeFerme)?> LireClientAsync(int societe, int general, int client, CancellationToken ct);

    // Client déduit de l'article, de la référence imprimée, de l'OF ou de la commande (BTN_Chargement) ; plusieurs clients
    // possibles pour une référence imprimée
    Task<IReadOnlyList<(int General, int Client)>> DeduireClientsAsync(int societe, CriteresDisponibilite criteres, CancellationToken ct);

    Task<DonneesDisponibilite> LireAsync(int societe, CriteresDisponibilite criteres, CancellationToken ct);

    Task<ListesDisponibilite> LireListesAsync(int societe, int general, int client, CancellationToken ct);
}

internal sealed record DonneesDisponibilite(
    IReadOnlyList<ArticleDispoBrut> Articles, IReadOnlyList<OfDispoBrut> Ofs, IReadOnlyList<LotDispoBrut> Lots,
    IReadOnlyList<LigneDispoBrute> Lignes)
{
    public IReadOnlyList<MarqueBrute> Marques { get; init; } = [];
    public IReadOnlyList<BagBrut> Bags { get; init; } = [];
    public IReadOnlyList<CommentaireBrut> Commentaires { get; init; } = [];
    public IReadOnlyList<MouvementBrut> Mouvements { get; init; } = [];
    // Commande ferme : mouvements des lots des OF cumulés par commande et par code (quantité signée)
    public IReadOnlyList<MouvementCommandeBrut> MouvementsParCommande { get; init; } = [];
    public bool MouvementsParCommandeTronques { get; init; }
    // Mouvements coupés au garde-fou de 10 000 lignes
    public bool MouvementsTronques { get; init; }
}

// Marque DIR100 la plus récente d'un dossier pour SUP, IMP ou FAC
internal sealed record MarqueBrute(int Numero, string Cle, string Marque, string Statut, int Date1, int Date2, string Commentaire);

// Dernier cycle du BAG d'un OF × article (AB009)
internal sealed record BagBrut(int Numero, string Cle, string Article, string Indice, EtatBag Etat);

// Commentaire « navigateur » d'une ligne de commande (EVCDCL = 0 : toute la commande)
internal sealed record CommentaireBrut(string Article, string Indice, int Commande, string Cle, int Ligne, long Numero, string Texte);

internal sealed record MouvementBrut(
    string Article, string Indice, string Lot, int Date, string Code, string Libelle, string Sens, long Quantite, int Bl,
    string NumeroAppel, int Facture, int Commande, string CleCommande);

internal sealed record ArticleDispoBrut(
    string Article, string Indice, string Designation, int Produit, string ReferenceImprimee, string Classement,
    string LibelleClassement, string Approvisionneur, long StockAlerte, long SeuilReappro);

// Une ligne AB0020 : un article d'un OF pour une commande (LADOSC / LACLDC)
internal sealed record OfDispoBrut(
    string Article, string Indice, int Numero, string Cle, int Commande, string CleCommande,
    long QuantiteLancee, long QuantiteFabriquee, bool Solde, int MiseADisposition, string EtatOf, bool LotBloque);

// Mouvements d'un lot pour une commande (MVDOS / MVDCLE), cumulés par code
internal sealed record MouvementCommandeBrut(string Article, string Indice, string Lot, int Commande, string Cle, string Code, long Quantite);

// Stock d'un lot par type de dépôt (B100F.DSTYPE : M magasin, Q qualité, A avance, S surplus ; P : dépôt principal STO005)
internal sealed record LotDispoBrut(string Article, string Indice, string Lot, string TypeDepot, long Quantite);

internal sealed record LigneDispoBrute(
    string Article, string Indice, int Commande, string Cle, int NumeroLigne, string Statut, bool Soldee,
    // DNDATB = date saisie, DNDLIV = date confirmée ou, à défaut, date saisie (MAJ520) ; lignes anciennes : DNDLIV seule
    long Quantite, long Livree, long MaxiLivrable, string NumeroAppel, int DateAppel, int DateSaisie, int DateConfirmee,
    decimal Prix, string Unite, bool Gratuite, bool PrixADefinir, int Opr, string ReferenceCommandeClient, int LigneOrigine = 0,
    bool CommandeModifiable = true);

// =====================================================================
// Reprise de P_NAV1C (navigateur logistique, commande ouverte) en requêtes paramétrées, sans tables QTEMP.
// La sélection des articles (TMPART) est une expression commune réutilisée par chaque requête.
// Écarts volontaires : l'indice de l'article est toujours comparé (P_NAV1C comparait parfois le code seul) ;
// stock par lot lu dans AL00F (dépôts magasin) au lieu du cumul des mouvements de la fenêtre (mêmes valeurs) ;
// un OPR par ligne au plus (la jointure OPR015 de P_NAV1C pouvait doubler une ligne).
// =====================================================================
internal sealed class DisponibiliteArticlesDb2(IConfiguration config) : ISourceDisponibilite
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<(string Nom, int Representant, bool CommandeFerme)?> LireClientAsync(int societe, int general, int client,
        CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT CNOM, CREPRE, CDTCDE FROM {Bib}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            societe, general, client);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.Texte(0), rd.Entier(1), rd.Texte(2) == "1") : null;
    }

    public async Task<IReadOnlyList<(int General, int Client)>> DeduireClientsAsync(int societe, CriteresDisponibilite c,
        CancellationToken ct)
    {
        var b = Bib;
        var (sql, valeurs) = c switch
        {
            // Un n° de dossier porte souvent l'OF (type 2) et la commande (types 3 et 4) : chacun sa clé
            { Of: > 0 } => ($"SELECT DISTINCT RGEN, RCLI FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCTYPC = '2'",
                new object?[] { societe, c.Of }),
            { Commande: > 0 } => ($"SELECT DISTINCT RGEN, RCLI FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCTYPC IN ('3', '4')",
                [societe, c.Commande]),
            _ when c.Article != "" => ($"SELECT DISTINCT AGEN, ACLI FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AREMPL <> 'C'",
                [societe, c.Article]),
            _ when c.ReferenceImprimee != "" => ($"SELECT DISTINCT AGEN, ACLI FROM {b}.SPF010 WHERE RSOC = ? AND ARFIMP = ? AND AREMPL <> 'C'",
                [societe, c.ReferenceImprimee]),
            _ => ("", []),
        };
        if (sql == "") return [];
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, sql + " FETCH FIRST 20 ROWS ONLY", valeurs);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var clients = new List<(int, int)>();
        while (await rd.ReadAsync(ct))
            if (rd.Entier(1) != 0) clients.Add((rd.Entier(0), rd.Entier(1)));
        return clients;
    }

    public async Task<ListesDisponibilite> LireListesAsync(int societe, int general, int client, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var codes = new Dictionary<string, List<CodeLibelle>> { ["A1"] = [], ["A2"] = [], ["A3"] = [] };
        await using (var cmd = Commande(cnx, $"SELECT RTABLE, RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE IN ('A1', 'A2', 'A3') AND TTAG <> '*' ORDER BY RTABLE, RARG", societe))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                codes[rd.Texte(0)].Add(new(rd.Texte(1), rd.Texte(2)));
        var appros = new List<string>();
        if (client != 0)
            // Approvisionneurs des articles actifs du client (un OF non soldé ou une ligne de commande ouverte)
            await using (var cmd = Commande(cnx, $"""
                SELECT DISTINCT A.AINIAP FROM {b}.SPF010 A
                WHERE A.RSOC = ? AND A.AGEN = ? AND A.ACLI = ? AND A.AINIAP <> '' AND A.AREMPL <> 'C'
                  AND (EXISTS (SELECT 1 FROM {b}.AB0020 E WHERE E.RSOC = A.RSOC AND E.LAART = A.AARTIC AND E.LAIND = A.AINDIC AND E.LASOLD <> 'O')
                       OR EXISTS (SELECT 1 FROM {b}.NEG100 N WHERE N.RSOC = A.RSOC AND N.DNART = A.AARTIC AND N.DNIND = A.AINDIC
                                    AND N.DNSOLD <> 'O' AND N.DNQTEC > N.DNQTEL))
                ORDER BY A.AINIAP
                """, societe, general, client))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct)) appros.Add(rd.Texte(0));
        return new(codes["A1"], codes["A2"], codes["A3"], appros);
    }

    public async Task<DonneesDisponibilite> LireAsync(int societe, CriteresDisponibilite c, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);

        // Types de stock suivis (STO005 PSTSP1 à 3), comme les paramètres PTYPSTO 1 à 3 de P_NAV1C
        var types = new List<string>();
        var depotPrincipal = 0;
        await using (var cmd = Commande(cnx, $"SELECT PSTSP1, PSTSP2, PSTSP3, PSDEPP FROM {b}.STO005 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", societe))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct))
            {
                for (var i = 0; i < 3; i++)
                    if (rd.Texte(i) is { Length: > 0 } t && !types.Contains(t)) types.Add(t);
                depotPrincipal = rd.Entier(3);
            }
        if (types.Count == 0) types.Add("");
        while (types.Count < 3) types.Add(types[0]);

        var (art, pArt) = Articles(b, societe, c);

        var articles = new List<ArticleDispoBrut>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT AARTIC, AINDIC, ADES, AMODEL, ARFIMP, ARFCLA, ALBCLA, AINIAP, AQTREA, AAPPRO FROM ART
            ORDER BY ARFCLA, AARTIC, AINDIC
            """, pArt))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                articles.Add(new(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
                    rd.Texte(7), (long)rd.Nombre(8), (long)rd.Nombre(9)));
        if (articles.Count == 0) return new([], [], [], []);

        var ofs = new List<OfDispoBrut>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT E.LAART, E.LAIND, E.RDOSS, E.LADCLE, E.LADOSC, E.LACLDC, E.LAQTEC, E.LAQTEF, E.LASOLD, E.LADTFF,
                   COALESCE(O.CCTAGS, ''),
                   (SELECT COUNT(*) FROM {b}.CQU150 Q WHERE Q.RSOC = E.RSOC AND Q.LBDOSS = E.RDOSS AND Q.LBDCLE = E.LADCLE
                      AND (Q.LBTOUS = 'O' OR (Q.LBART = E.LAART AND Q.LBIND = E.LAIND)))
            FROM {b}.AB0020 E
            JOIN ART A ON A.AARTIC = E.LAART AND A.AINDIC = E.LAIND
            LEFT OUTER JOIN {b}.AB001 O ON O.RSOC = E.RSOC AND O.RDOSS = E.RDOSS AND O.CCDCLE = E.LADCLE AND O.CCTYPC = '2'
            WHERE E.RSOC = ? AND {OfRetenu(b, c.Archive)}
            ORDER BY E.LAART, E.LAIND, E.RDOSS, E.LADCLE, E.LADOSC, E.LACLDC
            """, [.. pArt, societe]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                ofs.Add(new(rd.Texte(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Entier(4), rd.Texte(5), (long)rd.Nombre(6),
                    (long)rd.Nombre(7), rd.Texte(8) == "O", rd.Entier(9), rd.Texte(10), rd.Entier(11) > 0));

        var lots = new List<LotDispoBrut>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT L.PLREF, L.PLIND, L.PLLOT, D.DSTYPE, SUM(L.PLQENT)
            FROM {b}.AL00F L
            JOIN ART A ON A.AARTIC = L.PLREF AND A.AINDIC = L.PLIND
            JOIN {b}.B100F D ON D.RSOC = L.RSOC AND D.RDEP = L.PLDEP AND D.DSTYPE IN ('M', 'Q', 'A', 'S')
            WHERE L.RSOC = ? AND L.PLTSTO IN (?, ?, ?)
            GROUP BY L.PLREF, L.PLIND, L.PLLOT, D.DSTYPE
            HAVING SUM(L.PLQENT) <> 0
            """, [.. pArt, societe, types[0], types[1], types[2]]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                lots.Add(new(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), (long)rd.Nombre(4)));

        // Commande ferme : stock des lots au dépôt principal (STO005.PSDEPP, paramètre PDEP de P_NAV2C), type « P » ;
        // sans dépôt principal paramétré, le stock des dépôts magasin
        if (c.Presentation == PresentationDisponibilite.CommandeFerme && depotPrincipal == 0)
            lots.AddRange(lots.Where(l => l.TypeDepot == "M").Select(l => l with { TypeDepot = "P" }).ToList());
        else if (c.Presentation == PresentationDisponibilite.CommandeFerme)
            await using (var cmd = Commande(cnx, $"""
                WITH ART AS ({art})
                SELECT L.PLREF, L.PLIND, L.PLLOT, SUM(L.PLQENT)
                FROM {b}.AL00F L
                JOIN ART A ON A.AARTIC = L.PLREF AND A.AINDIC = L.PLIND
                WHERE L.RSOC = ? AND L.PLTSTO IN (?, ?, ?)
                  AND L.PLDEP = ?
                GROUP BY L.PLREF, L.PLIND, L.PLLOT
                HAVING SUM(L.PLQENT) <> 0
                """, [.. pArt, societe, types[0], types[1], types[2], depotPrincipal]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                    lots.Add(new(rd.Texte(0), rd.Texte(1), rd.Texte(2), "P", (long)rd.Nombre(3)));

        // Lignes ouvertes (reste à livrer) et toutes les lignes « à la demande » (TMPNAV3 et TMPNAV4 de P_NAV1C)
        var lignes = new List<LigneDispoBrute>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT N.DNART, N.DNIND, N.RDOSS, N.DNDCLE, N.DNNLIG, N.DNSTAT, N.DNSOLD, N.DNQTEC, N.DNQTEL, N.DNQMAX, N.DNAPPE,
                   N.DNDTAC, N.DNDATB, N.DNDLIV, N.DNPUS, N.DNUV, N.DNOPT2, N.DNOPT5,
                   (SELECT MIN(P.ODNUM) FROM {b}.OPR015 P WHERE P.RSOC = N.RSOC AND P.ODNCDE = N.RDOSS AND P.ODNCLE = N.DNDCLE
                      AND P.ODDLIG = N.DNNLIG AND P.ODLIVR <> 'O'),
                   COALESCE((SELECT MAX(C.CCREFC) FROM {b}.AB001 C WHERE C.RSOC = N.RSOC AND C.RDOSS = N.RDOSS AND C.CCDCLE = N.DNDCLE), ''), N.DNLORI,
                   (SELECT MAX(CASE WHEN M.CCOP11 = 'O' OR M.CCTAGS <> '' THEN 1 ELSE 0 END) FROM {b}.AB001 M
                      WHERE M.RSOC = N.RSOC AND M.RDOSS = N.RDOSS AND M.CCDCLE = N.DNDCLE)
            FROM {b}.NEG100 N
            JOIN ART A ON A.AARTIC = N.DNART AND A.AINDIC = N.DNIND
            WHERE N.RSOC = ? AND ((N.DNSOLD <> 'O' AND N.DNQTEC > N.DNQTEL) OR N.DNSTAT = '3')
            ORDER BY N.DNART, N.DNIND, N.DNDLIV, N.RDOSS, N.DNNLIG
            """, [.. pArt, societe]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                lignes.Add(new(rd.Texte(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Entier(4), rd.Texte(5), rd.Texte(6) == "O",
                    (long)rd.Nombre(7), (long)rd.Nombre(8), (long)rd.Nombre(9), rd.Texte(10), rd.Entier(11), rd.Entier(12),
                    rd.Entier(13), rd.Nombre(14), rd.Texte(15), rd.Texte(16) == "O", rd.Texte(17) == "O", rd.Entier(18), rd.Texte(19),
                    rd.Entier(20), rd.Entier(21) == 0));

        // Dernière marque SUP / IMP / FAC de chaque dossier d'OF (TMPMARQ)
        var marques = new List<MarqueBrute>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT D.RDOSS, D.CCDCLE, D.MDMARQ, D.MDSTAT, D.MDDAT1, D.MDDAT2, D.MDCOM
            FROM {b}.DIR100 D
            WHERE D.RSOC = ? AND D.MDMARQ IN ('SUP', 'IMP', 'FAC')
              AND EXISTS (SELECT 1 FROM {b}.AB0020 E JOIN ART A ON A.AARTIC = E.LAART AND A.AINDIC = E.LAIND
                          WHERE E.RSOC = D.RSOC AND E.RDOSS = D.RDOSS AND E.LADCLE = D.CCDCLE AND {OfRetenu(b, c.Archive)})
              AND D.MDDATE * 1000000 + D.MDHEUR = (SELECT MAX(X.MDDATE * 1000000 + X.MDHEUR) FROM {b}.DIR100 X
                          WHERE X.RSOC = D.RSOC AND X.RDOSS = D.RDOSS AND X.CCDCLE = D.CCDCLE AND X.MDMARQ = D.MDMARQ)
            """, [.. pArt, societe]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                marques.Add(new(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Entier(4), rd.Entier(5), rd.Texte(6)));

        // Dernier cycle du BAG de chaque OF × article (comme l'écran de lancement)
        var bags = new List<BagBrut>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT G.RDOSS, G.F9DCLE, G.F9ART, G.F9IND, G.F9LIG, G.F9DTRR, G.F9DTEP, G.F9DTER, G.F9DTR, G.F9ACT
            FROM {b}.AB009 G JOIN ART A ON A.AARTIC = G.F9ART AND A.AINDIC = G.F9IND
            WHERE G.RSOC = ? AND G.F9LIG = (SELECT MAX(H.F9LIG) FROM {b}.AB009 H WHERE H.RSOC = G.RSOC AND H.RDOSS = G.RDOSS
                                             AND H.F9DCLE = G.F9DCLE AND H.F9ART = G.F9ART AND H.F9IND = G.F9IND)
            """, [.. pArt, societe]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                bags.Add(new(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), new EtatBag(rd.Entier(4),
                    BaseDb2.DateAAAAMMJJ(rd.Entier(5)), BaseDb2.DateAAAAMMJJ(rd.Entier(6)), BaseDb2.DateAAAAMMJJ(rd.Entier(7)),
                    BaseDb2.DateAAAAMMJJ(rd.Entier(8)), rd.Texte(9))));

        // Commentaires « navigateur » (TMPCOMMENT)
        var commentaires = new List<CommentaireBrut>();
        await using (var cmd = Commande(cnx, $"""
            WITH ART AS ({art})
            SELECT V.EVART, V.EVIND, V.EVCDC, V.EVCDCC, V.EVCDCL, V.EVLIG, V.EVTXT1, V.EVTXT2, V.EVTXT3, V.EVTXT4
            FROM {b}.EVE100 V JOIN ART A ON A.AARTIC = V.EVART AND A.AINDIC = V.EVIND
            WHERE V.RSOC = ? AND V.EVNAVI = 'O' AND V.EVCDC <> 0
            FETCH FIRST {LimitesRecherche.Maximum} ROWS ONLY
            """, [.. pArt, societe]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                commentaires.Add(new(rd.Texte(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Entier(4), (long)rd.Nombre(5),
                    string.Join("\n", Enumerable.Range(6, 4).Select(rd.Texte).Where(x => x != ""))));

        // Mouvements des lots des OF retenus (TMPNAV2) : dépôts magasin, types de stock suivis, hors transferts internes (TX)
        var mouvements = new List<MouvementBrut>();
        if (c.AvecMouvements)
            await using (var cmd = Commande(cnx, $"""
                WITH ART AS ({art}),
                LOTS AS (SELECT DISTINCT E.LAART, E.LAIND, DIGITS(E.RDOSS) CONCAT E.LADCLE AS LOT FROM {b}.AB0020 E
                         JOIN ART A ON A.AARTIC = E.LAART AND A.AINDIC = E.LAIND WHERE E.RSOC = ? AND {OfRetenu(b, c.Archive)})
                SELECT M.MVREF, M.MVIND, M.MVLOT, M.MVAA * 10000 + M.MVMM * 100 + M.MVJJ, M.MVCMVT, COALESCE(H.CMLIB6, ''), M.MVSENS,
                       M.MVQTUS, M.MVBL, COALESCE(N.DNAPPE, ''), COALESCE(F.HNOFAC, 0), M.MVDOS, M.MVDCLE
                FROM {b}.A700F M
                JOIN LOTS L ON L.LAART = M.MVREF AND L.LAIND = M.MVIND AND L.LOT = M.MVLOT
                JOIN {b}.B100F D ON D.RSOC = M.RSOC AND D.RDEP = M.MVDEP AND D.DSTYPE = 'M'
                LEFT OUTER JOIN {b}.AH00F H ON H.RSOC = M.RSOC AND H.RCMVT = M.MVCMVT
                LEFT OUTER JOIN {b}.EXP015 B ON B.RSOC = M.RSOC AND B.DNBL = M.MVBL AND B.DNUM = M.MVELBL AND B.DNLIG = M.MVLIGB AND M.MVBL <> 0
                LEFT OUTER JOIN {b}.EXP010 F ON F.RSOC = B.RSOC AND F.HNOBL = B.DNBL AND F.HNUM = B.DNUM
                LEFT OUTER JOIN {b}.NEG100 N ON N.RSOC = M.RSOC AND N.RDOSS = M.MVDOS AND N.DNDCLE = M.MVDCLE AND N.DNNLIG = B.DNUMLC AND B.DNUMLC > 0
                WHERE M.RSOC = ? AND M.MVCMVT <> 'TX' AND M.MVTSTO IN (?, ?, ?)
                ORDER BY M.MVREF, M.MVIND, M.MVLOT, 4, M.MVSENS
                FETCH FIRST {LimitesRecherche.Maximum} ROWS ONLY
                """, [.. pArt, societe, societe, types[0], types[1], types[2]]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                    mouvements.Add(new(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
                        (long)rd.Nombre(7), rd.Entier(8), rd.Texte(9), rd.Entier(10), rd.Entier(11), rd.Texte(12)));

        // Commande ferme : mouvements des lots des OF retenus par commande et par code (TMPSTKMS et TMPNAV2 de P_NAV2C)
        var parCommande = new List<MouvementCommandeBrut>();
        if (c.Presentation == PresentationDisponibilite.CommandeFerme)
            await using (var cmd = Commande(cnx, $"""
                WITH ART AS ({art}),
                LOTS AS (SELECT DISTINCT E.LAART, E.LAIND, DIGITS(E.RDOSS) CONCAT E.LADCLE AS LOT FROM {b}.AB0020 E
                         JOIN ART A ON A.AARTIC = E.LAART AND A.AINDIC = E.LAIND WHERE E.RSOC = ? AND {OfRetenu(b, c.Archive)})
                SELECT M.MVREF, M.MVIND, M.MVLOT, M.MVDOS, M.MVDCLE, M.MVCMVT,
                       SUM(CASE WHEN M.MVSENS = 'S' THEN -M.MVQTUS ELSE M.MVQTUS END)
                FROM {b}.A700F M
                JOIN LOTS L ON L.LAART = M.MVREF AND L.LAIND = M.MVIND AND L.LOT = M.MVLOT
                JOIN {b}.B100F D ON D.RSOC = M.RSOC AND D.RDEP = M.MVDEP AND D.DSTYPE = 'M'
                WHERE M.RSOC = ? AND M.MVCMVT <> 'TX' AND M.MVTSTO IN (?, ?, ?)
                GROUP BY M.MVREF, M.MVIND, M.MVLOT, M.MVDOS, M.MVDCLE, M.MVCMVT
                FETCH FIRST {LimitesRecherche.Maximum} ROWS ONLY
                """, [.. pArt, societe, societe, types[0], types[1], types[2]]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                    parCommande.Add(new(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4), rd.Texte(5), (long)rd.Nombre(6)));

        return new(articles, ofs, lots, lignes)
        {
            MouvementsParCommande = parCommande,
            MouvementsParCommandeTronques = parCommande.Count >= LimitesRecherche.Maximum,
            Marques = marques, Bags = bags, Commentaires = commentaires, Mouvements = mouvements,
            MouvementsTronques = mouvements.Count >= LimitesRecherche.Maximum,
        };
    }

    // Sélection des articles (TMPART), dans l'ordre de P_NAV1C : OF, commande, n° d'appel / référence de commande, sinon
    // filtres article et client. Seuls les articles qui ont un OF retenu ou une ligne de commande ouverte sont gardés
    // (P_NAV1C n'écrivait une ligne TMPNAV1 que pour eux).
    internal static (string Sql, object?[] Valeurs) Articles(string b, int societe, CriteresDisponibilite c)
    {
        var w = new List<string> { "A.RSOC = ?", "A.AREMPL <> 'C'" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }

        // Toujours les articles du client (P_NAV1C ne filtrait pas le client pour un OF ou une commande : un même n° de dossier
        // peut porter les OF de deux clients, 66414/2 et 66414/Z en société 8)
        Filtre("A.AGEN = ?", c.CompteGeneral ?? 0);
        Filtre("A.ACLI = ?", c.CompteClient ?? 0);
        if (c.Article != "") Filtre("A.AARTIC = ?", c.Article);
        if (c.Produit is > 0) Filtre("A.AMODEL = ?", c.Produit);
        if (c.ReferenceImprimee != "") Filtre("A.ARFIMP = ?", c.ReferenceImprimee);
        if (c.Onglet != "") Filtre("A.ARFONG = ?", c.Onglet);
        if (c.CodeStat1 != "") Filtre("A.ASTA1 = ?", c.CodeStat1);
        if (c.CodeStat2 != "") Filtre("A.ASTA2 = ?", c.CodeStat2);
        if (c.CodeStat3 != "") Filtre("A.ASTA3 = ?", c.CodeStat3);
        if (c.Approvisionneur != "") Filtre("A.AINIAP = ?", c.Approvisionneur);
        if (c.Fabricant != "")
        {
            // Fabricant de l'article ou de son produit
            Filtre($"(A.AINIT = ? OR EXISTS (SELECT 1 FROM {b}.MOD010 P WHERE P.RSOC = A.RSOC AND P.RMODEL = A.AMODEL AND P.MINIT = ?))",
                c.Fabricant, c.Fabricant);
        }

        if (c.Of is > 0)
        {
            w.Add("A.ASTK = 'O'");
            Filtre($"EXISTS (SELECT 1 FROM {b}.AB0020 X WHERE X.RSOC = A.RSOC AND X.LAART = A.AARTIC AND X.LAIND = A.AINDIC AND X.RDOSS = ?)", c.Of);
        }
        else if (c.Commande is > 0)
        {
            w.Add("A.ASTK = 'O'");
            Filtre($"EXISTS (SELECT 1 FROM {b}.NEG100 X WHERE X.RSOC = A.RSOC AND X.DNART = A.AARTIC AND X.DNIND = A.AINDIC AND X.RDOSS = ?)", c.Commande);
        }
        else if (c.NumeroAppel != "" || c.ReferenceCommande != "")
        {
            var x = new List<string> { "X.RSOC = A.RSOC", "X.DNART = A.AARTIC", "X.DNIND = A.AINDIC" };
            if (c.NumeroAppel != "") { x.Add("X.DNAPPE = ?"); v.Add(c.NumeroAppel); }
            if (c.ReferenceCommande != "") { x.Add("Y.CCREFC = ?"); v.Add(c.ReferenceCommande); }
            w.Add($"EXISTS (SELECT 1 FROM {b}.NEG100 X JOIN {b}.AB001 Y ON Y.RSOC = X.RSOC AND Y.RDOSS = X.RDOSS AND Y.CCDCLE = X.DNDCLE WHERE {string.Join(" AND ", x)})");
        }

        w.Add($"""
            (EXISTS (SELECT 1 FROM {b}.AB0020 E WHERE E.RSOC = A.RSOC AND E.LAART = A.AARTIC AND E.LAIND = A.AINDIC AND {OfRetenu(b, c.Archive)})
             OR EXISTS (SELECT 1 FROM {b}.NEG100 N WHERE N.RSOC = A.RSOC AND N.DNART = A.AARTIC AND N.DNIND = A.AINDIC
                          AND N.DNSOLD <> 'O' AND N.DNQTEC > N.DNQTEL))
            """);

        return ($"""
            SELECT A.AARTIC, A.AINDIC, A.ADES, A.AMODEL, A.ARFIMP, A.ARFCLA, A.ALBCLA, A.AINIAP, A.AQTREA, A.AAPPRO
            FROM {b}.SPF010 A WHERE {string.Join(" AND ", w)}
            ORDER BY A.ARFCLA, A.AARTIC, A.AINDIC
            FETCH FIRST {LimitesRecherche.Maximum} ROWS ONLY
            """, [.. v]);
    }

    // OF retenu (alias E = AB0020) : hors archive, non soldé, ou avec du stock, ou servant une ligne de commande ouverte
    private static string OfRetenu(string b, bool archive) => archive ? "1 = 1" : $"""
        (E.LASOLD <> 'O'
         OR EXISTS (SELECT 1 FROM {b}.AL00F P WHERE P.RSOC = E.RSOC AND P.PLREF = E.LAART AND P.PLIND = E.LAIND
                      AND P.PLLOT = DIGITS(E.RDOSS) CONCAT E.LADCLE AND P.PLQENT > 0)
         OR EXISTS (SELECT 1 FROM {b}.NEG100 N WHERE N.RSOC = E.RSOC AND N.RDOSS = E.LADOSC AND N.DNDCLE = E.LACLDC
                      AND N.DNART = E.LAART AND N.DNIND = E.LAIND AND N.DNSOLD <> 'O'))
        """;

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
