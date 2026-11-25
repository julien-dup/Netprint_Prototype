using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// Bloc de FEN_TraitementNonCouvert : un OF (AB0020, hors affectations LATYPE = 'S') de l'article, la commande qu'il sert et sa
// ligne « à la demande » de l'article ; stock du lot sur les dépôts EDI005 (surplus compris) et part des dépôts surplus ; Tnum :
// TNUM de l'unité de prix (AA00083 « UV », 0 si absente)
internal sealed record BlocEdiBrut(int Of, string CleOf, int Commande, string CleCommande, int LigneDemande, string Client,
    decimal Prix, string Unite, long Stock, long Surplus, long Tnum = 0);

// Ligne ouverte (statut 1) d'une commande servie par un OF, ou reste à fabriquer de l'OF (Commande = 0)
internal sealed record MouvementEdiBrut(int Of, string CleOf, int Commande, string CleCommande, int Ligne, int LigneOrigine,
    long Quantite, DateOnly? Date, string NumeroAppel);

// Affectation LATYPE = 'S' (AB0020) d'un article AOPT8 : quantité LAQTEA du lot de l'OF source réservée à une commande
// destinataire (LADOSC / LACLDC) ; LotSurplus / LotNormal : stock restant du lot (PLQENT − PLQSOR) sur les dépôts surplus / les autres ;
// DestinationValide : la commande destinataire a une ligne « à la demande » de l'article (quel que soit son client)
internal sealed record AffectationEdiBrut(int Of, string CleOf, long Quantite, int Commande, string CleCommande, long LotSurplus, long LotNormal,
    bool DestinationValide = true);

// Ligne NEG100 rattachée à la ligne EDI (EDI105) : appel et ligne « à la demande » d'origine ; CreeParEdi : appel créé par le
// tableau de bord (EDI105.LELIGAD <> 0), et non simple rattachement d'une ligne saisie ailleurs (lot 6, LELIGAD = 0) ; Prix, Unite,
// Tnum : prix net de la ligne, son unité et le TNUM de l'unité (« Prix incorrect », lot 7)
internal sealed record LienEdiBrut(int Commande, string Cle, int Ligne, int LigneDemande, long Quantite, long Livree, DateOnly? Date,
    bool Soldee, int Opr, bool CreeParEdi = true, decimal Prix = 0, string Unite = "", long Tnum = 0);

// =====================================================================
// Traitement manuel d'un appel EDI (FEN_TraitementNonCouvert, fiche §2.2 et §3.2 à §3.4) : lecture des blocs et écriture
// des liens EDI105 / du statut EDI100. Les appels eux-mêmes sont écrits par le moteur des appels (canal EDI) ; le lien EDI105
// de chaque appel est écrit dans la transaction de l'appel (EcritureLiee).
// =====================================================================
internal sealed class TraitementAppelsEdiDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Dépôts EDI005 (PEDEP1 à 10) et ceux de type surplus (B100F.DSTYPE = 'S')
    public async Task<(IReadOnlyList<int> Depots, IReadOnlyList<int> Surplus)> DepotsAsync(int societe, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var colonnes = string.Join(", ", Enumerable.Range(1, 10).Select(i => $"PEDEP{i}"));
        var depots = new List<int>();
        await using (var cmd = Commande(cnx, $"SELECT {colonnes} FROM {b}.EDI005 WHERE RSOC = ?", societe))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct))
                for (var i = 0; i < 10; i++)
                    if (rd.Entier(i) is var d and > 0 && !depots.Contains(d)) depots.Add(d);
        var surplus = new List<int>();
        if (depots.Count > 0)
            await using (var cmd = Commande(cnx, $"SELECT RDEP FROM {b}.B100F WHERE RSOC = ? AND DTAG <> '*' AND DSTYPE = 'S' AND RDEP IN ({Marques(depots.Count)})",
                [societe, .. depots.Cast<object?>()]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct)) surplus.Add(rd.Entier(0));
        return (depots, surplus);
    }

    // Blocs de l'article pour les commandes du client de la ligne EDI. ÉCART : le WinDev prenait les commandes de tous les
    // clients et l'article sans son indice ; ici, commandes du client et indice comparé.
    public async Task<(IReadOnlyList<BlocEdiBrut> Blocs, IReadOnlyList<MouvementEdiBrut> Mouvements)> LireBlocsAsync(int societe,
        int general, int client, string article, string indice, IReadOnlyList<int> depots, IReadOnlyList<int> surplus, CancellationToken ct)
    {
        var b = Bib;
        static string Stock(string b, int n) => n == 0 ? "0" : $"""
            COALESCE((SELECT SUM(P.PLQENT) FROM {b}.AL00F P WHERE P.RSOC = A.RSOC AND P.PLREF = A.LAART AND P.PLIND = A.LAIND
                      AND P.PLLOT = DIGITS(A.RDOSS) CONCAT A.LADCLE AND P.PLDEP IN ({Marques(n)})), 0)
            """;
        var blocs = new List<BlocEdiBrut>();
        await using var cnx = await OuvrirAsync(ct);
        await using (var cmd = Commande(cnx, $"""
            SELECT DISTINCT A.RDOSS, A.LADCLE, A.LADOSC, A.LACLDC, DEM.DNNLIG, K.CMODIR, DEM.DNPUS, DEM.DNUV,
                   {Stock(b, depots.Count)}, {Stock(b, surplus.Count)},
                   COALESCE((SELECT MAX(U.TNUM) FROM {b}.AA00083 U
                             WHERE U.RSOC = DEM.RSOC AND U.RTABLE = 'UV' AND U.RARG = DEM.DNUV AND U.TTAG <> '*'), 0)
            FROM {b}.AB0020 A
            JOIN {b}.NEG100 DEM ON DEM.RSOC = A.RSOC AND DEM.RDOSS = A.LADOSC AND DEM.DNDCLE = A.LACLDC AND DEM.DNART = A.LAART
                               AND DEM.DNIND = A.LAIND AND DEM.DNSTAT = '3'
            JOIN {b}.AB001 C ON C.RSOC = A.RSOC AND C.RDOSS = A.LADOSC AND C.CCDCLE = A.LACLDC
            LEFT OUTER JOIN {b}.AA0003 K ON K.RSOC = C.RSOC AND K.RGEN = C.RGEN AND K.RCLI = C.RCLI
            WHERE A.RSOC = ? AND A.LAART = ? AND A.LAIND = ? AND A.LATYPE <> 'S' AND C.RGEN = ? AND C.RCLI = ?
              AND (A.LASOLD <> 'O' OR {Stock(b, depots.Count)} > 0)
            ORDER BY A.RDOSS, A.LADCLE, A.LADOSC, A.LACLDC, DEM.DNNLIG
            """, [.. depots.Cast<object?>(), .. surplus.Cast<object?>(), societe, article, indice, general, client, .. depots.Cast<object?>()]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                blocs.Add(new(rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Entier(4), rd.Texte(5), rd.Nombre(6), rd.Texte(7),
                    (long)rd.Nombre(8), (long)rd.Nombre(9), (long)rd.Nombre(10)));

        var mouvements = new List<MouvementEdiBrut>();
        if (blocs.Count == 0) return (blocs, mouvements);
        // Lignes ouvertes des commandes servies par les OF de l'article (« N » du WinDev), puis restes à fabriquer (« F »)
        await using (var cmd = Commande(cnx, $"""
            SELECT DISTINCT D.RDOSS, D.LADCLE, N.RDOSS, N.DNDCLE, N.DNNLIG, N.DNLORI, N.DNQTEC - N.DNQTEL,
                   CASE WHEN N.DNDLIV <> 0 THEN N.DNDLIV ELSE N.DNDATB END, N.DNAPPE
            FROM {b}.NEG100 N
            JOIN {b}.AB0020 D ON D.RSOC = N.RSOC AND D.LADOSC = N.RDOSS AND D.LACLDC = N.DNDCLE AND D.LAART = N.DNART AND D.LAIND = N.DNIND
            WHERE N.RSOC = ? AND N.DNART = ? AND N.DNIND = ? AND N.DNSTAT = '1' AND N.DNSOLD <> 'O' AND N.DNQTEC > N.DNQTEL
              AND D.LATYPE <> 'S'
            """, societe, article, indice))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                mouvements.Add(new(rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Entier(4), rd.Entier(5), (long)rd.Nombre(6),
                    BaseDb2.DateAAAAMMJJ(rd.Entier(7)), rd.Texte(8)));
        await using (var cmd = Commande(cnx, $"""
            SELECT A.RDOSS, A.LADCLE, SUM(A.LAQTEC - A.LAQTEF), MAX(A.LADTFF)
            FROM {b}.AB0020 A
            WHERE A.RSOC = ? AND A.LAART = ? AND A.LAIND = ? AND A.LASOLD <> 'O' AND A.LAQTEC > A.LAQTEF AND A.LATYPE <> 'S'
            GROUP BY A.RDOSS, A.LADCLE
            """, societe, article, indice))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                mouvements.Add(new(rd.Entier(0), rd.Texte(1), 0, "", 0, 0, (long)rd.Nombre(2), BaseDb2.DateAAAAMMJJ(rd.Entier(3)), ""));
        return (blocs, mouvements);
    }

    // Lignes NEG100 rattachées à la ligne EDI (EDI105), avec l'OPR non livré éventuel (OPR015.ODLIVR <> 'O') ; ligne « à la
    // demande » : celle du lien (LELIGAD), sinon l'origine de la ligne (DNLORI)
    public async Task<IReadOnlyList<LienEdiBrut>> LiensAsync(int societe, long id, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT N.RDOSS, N.DNDCLE, N.DNNLIG, CASE WHEN L.LELIGAD <> 0 THEN L.LELIGAD ELSE N.DNLORI END, N.DNQTEC, N.DNQTEL, N.DNDLIV, N.DNSOLD,
                   COALESCE((SELECT MIN(O.ODNUM) FROM {b}.OPR015 O WHERE O.RSOC = N.RSOC AND O.ODNCDE = N.RDOSS AND O.ODNCLE = N.DNDCLE
                             AND O.ODDLIG = N.DNNLIG AND O.ODLIVR <> 'O'), 0), L.LELIGAD,
                   N.DNPUS, N.DNUV, COALESCE((SELECT MAX(U.TNUM) FROM {b}.AA00083 U
                                             WHERE U.RSOC = N.RSOC AND U.RTABLE = 'UV' AND U.RARG = N.DNUV AND U.TTAG <> '*'), 0)
            FROM {b}.EDI105 L
            JOIN {b}.NEG100 N ON N.RSOC = L.RSOC AND N.RDOSS = L.LEDOSS AND N.DNDCLE = L.LEDCLE AND N.DNNLIG = L.LELIGC
            WHERE L.RSOC = ? AND L.ID = ?
            ORDER BY N.DNDLIV, N.RDOSS, N.DNNLIG
            """, societe, id);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var liens = new List<LienEdiBrut>();
        while (await rd.ReadAsync(ct))
            if (!liens.Any(x => (x.Commande, x.Cle, x.Ligne) == (rd.Entier(0), rd.Texte(1), rd.Entier(2))))
                liens.Add(new(rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Entier(3), (long)rd.Nombre(4), (long)rd.Nombre(5),
                    BaseDb2.DateAAAAMMJJ(rd.Entier(6)), rd.Texte(7) == "O", rd.Entier(8), rd.Entier(9) != 0, rd.Nombre(10), rd.Texte(11),
                    (long)rd.Nombre(12)));
        return liens;
    }

    // Lien EDI105 d'un appel créé ou modifié : remplacé (une ligne par appel et par ligne EDI)
    public EcritureLiee Lier(int societe, long id, CleCommande commande, int ligneDemande) => async (cnx, tx, ligne, ct) =>
    {
        var b = Bib;
        await Executer(cnx, tx, $"DELETE FROM {b}.EDI105 WHERE RSOC = ? AND ID = ? AND LEDOSS = ? AND LEDCLE = ? AND LELIGC = ?", ct,
            societe, id, commande.Numero, commande.Cle, ligne);
        await Executer(cnx, tx, $"INSERT INTO {b}.EDI105 (ID, LEDOSS, LEDCLE, LELIGC, LELIGAD, RSOC) VALUES (?, ?, ?, ?, ?, ?)", ct,
            id, commande.Numero, commande.Cle, ligne, ligneDemande, societe);
    };

    // Appel supprimé : tous ses liens EDI105 partent avec lui (la ligne n'existe plus)
    public EcritureLiee Delier(int societe, CleCommande commande) => async (cnx, tx, ligne, ct) =>
        await Executer(cnx, tx, $"DELETE FROM {Bib}.EDI105 WHERE RSOC = ? AND LEDOSS = ? AND LEDCLE = ? AND LELIGC = ?", ct,
            societe, commande.Numero, commande.Cle, ligne);

    // Statut et réponse de la ligne EDI après traitement (FEN_TraitementNonCouvert :1699-1775, Analyse :1943-1954) ;
    // aFabriquer : EDAFAB (null : 'N' pour une ligne validée, inchangé sinon) ; erreurPrix : EDERRPX (null : inchangé)
    public async Task MettreAJourAsync(int societe, long id, string statut, long quantiteRepondue, DateOnly? dateRepondue,
        string reponse, bool avecEcart, CancellationToken ct, string anomalie = "", bool? aFabriquer = null, bool? erreurPrix = null)
    {
        await using var cnx = await OuvrirAsync(ct);
        var afab = aFabriquer is { } f ? $", EDAFAB = '{(f ? "O" : "N")}'" : statut is "VA" or "VM" ? ", EDAFAB = 'N'" : "";
        if (erreurPrix is { } e) afab += $", EDERRPX = '{(e ? "O" : "N")}'";
        await using var cmd = Commande(cnx, $"""
            UPDATE {Bib}.EDI100 SET EDSTAT = ?, EDQTER = ?, EDDTLIVR = ?, EDDATCS = CURRENT TIMESTAMP, EDANOMALIE = ?,
                   EDREPONSE = ?, EDECART = ?{afab}
            WHERE RSOC = ? AND ID = ?
            """, statut, quantiteRepondue, dateRepondue is { } d ? BaseDb2.AAAAMMJJ(d) : 0, Tronquer(anomalie, 200), Tronquer(reponse, 200),
            avecEcart ? "O" : "N", societe, id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // « Prix incorrect » recalculé après un changement de prix (lot 7) : indicateur et mention de la réponse seulement, ni le
    // statut ni la date de statut (une ligne confirmée le reste) ; false si le statut ou l'indicateur lus ont changé entre-temps
    // (autre poste ; la réponse n'est pas comparée : celle du WinDev peut commencer ou finir par un saut de ligne)
    public async Task<bool> MarquerPrixAsync(int societe, long id, bool erreur, string reponse, string ancienStatut, bool ancienneErreur,
        CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            UPDATE {Bib}.EDI100 SET EDERRPX = ?, EDREPONSE = ?
            WHERE RSOC = ? AND ID = ? AND EDSTAT = ? AND EDERRPX = ?
            """, erreur ? "O" : "N", Tronquer(reponse, 200), societe, id, ancienStatut, ancienneErreur ? "O" : "N");
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    // TNUM d'une unité de prix (AA00083 « UV ») ; 0 si l'unité n'y est pas
    public async Task<long> TnumAsync(int societe, string unite, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT MAX(TNUM) FROM {Bib}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND RARG = ? AND TTAG <> '*'",
            societe, unite);
        return await cmd.ExecuteScalarAsync(ct) is { } v and not DBNull ? Convert.ToInt64(v) : 0;
    }

    // Analyse sans aucun disponible : NC, anomalie, à fabriquer ; quantité et date répondues inchangées ; rien n'est réécrit
    // (ni la date de statut) si la ligne est déjà dans cet état
    public async Task MarquerNonCouvertAsync(int societe, long id, string anomalie, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            UPDATE {Bib}.EDI100 SET EDSTAT = 'NC', EDANOMALIE = ?, EDAFAB = 'O', EDDATCS = CURRENT TIMESTAMP
            WHERE RSOC = ? AND ID = ? AND NOT (EDSTAT = 'NC' AND EDANOMALIE = ? AND EDAFAB = 'O')
            """, Tronquer(anomalie, 200), societe, id, Tronquer(anomalie, 200));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Prochain jour travaillé (D200F.CATYPJ = 'T') après une date ; null si le calendrier ne va pas jusque-là
    public async Task<DateOnly?> ProchainJourTravailleAsync(int societe, DateOnly apres, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT RAN, RMOIS, RJOUR FROM {Bib}.D200F
            WHERE RSOC = ? AND CATYPJ = 'T' AND RAN * 10000 + RMOIS * 100 + RJOUR > ? AND RAN >= ?
            ORDER BY RAN, RMOIS, RJOUR FETCH FIRST 1 ROW ONLY
            """, societe, BaseDb2.AAAAMMJJ(apres), apres.Year);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? BaseDb2.Date(rd.Entier(0), rd.Entier(1), rd.Entier(2)) : null;
    }

    // Affectations LATYPE = 'S' de l'article (FEN_TraitementNonCouvert :2567-2586), avec le stock restant de leur lot. ÉCART :
    // les affectations soldées (LASOLD = 'O') sont écartées (le WinDev les retirait encore du stock, à faire confirmer par David)
    public async Task<IReadOnlyList<AffectationEdiBrut>> AffectationsAsync(int societe, string article, string indice, IReadOnlyList<int> surplus,
        CancellationToken ct)
    {
        var b = Bib;
        var dansSurplus = surplus.Count == 0 ? "1 = 0" : $"P.PLDEP IN ({Marques(surplus.Count)})";
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.RDOSS, A.LADCLE, A.LAQTEA, A.LADOSC, A.LACLDC,
                   COALESCE((SELECT SUM(P.PLQENT - P.PLQSOR) FROM {b}.AL00F P WHERE P.RSOC = A.RSOC AND P.PLREF = A.LAART AND P.PLIND = A.LAIND
                             AND P.PLLOT = DIGITS(A.RDOSS) CONCAT A.LADCLE AND {dansSurplus}), 0),
                   COALESCE((SELECT SUM(P.PLQENT - P.PLQSOR) FROM {b}.AL00F P WHERE P.RSOC = A.RSOC AND P.PLREF = A.LAART AND P.PLIND = A.LAIND
                             AND P.PLLOT = DIGITS(A.RDOSS) CONCAT A.LADCLE AND NOT ({dansSurplus})), 0),
                   (SELECT COUNT(*) FROM {b}.NEG100 N WHERE N.RSOC = A.RSOC AND N.RDOSS = A.LADOSC AND N.DNDCLE = A.LACLDC
                     AND N.DNART = A.LAART AND N.DNIND = A.LAIND AND N.DNSTAT = '3')
            FROM {b}.AB0020 A
            WHERE A.RSOC = ? AND A.LAART = ? AND A.LAIND = ? AND A.LATYPE = 'S' AND A.LASOLD <> 'O'
            ORDER BY A.RDOSS, A.LADCLE, A.LALIG
            """, [.. surplus.Cast<object?>(), .. surplus.Cast<object?>(), societe, article, indice]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var affectations = new List<AffectationEdiBrut>();
        while (await rd.ReadAsync(ct))
            affectations.Add(new(rd.Entier(0), rd.Texte(1), (long)rd.Nombre(2), rd.Entier(3), rd.Texte(4), (long)rd.Nombre(5), (long)rd.Nombre(6),
                rd.Entier(7) > 0));
        return affectations;
    }

    // Articles à traiter à la main (SPF010.AOPT8 = 'O') : l'Analyse ne les touche pas
    public async Task<bool> TraitementManuelAsync(int societe, string article, string indice, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT AOPT8 FROM {Bib}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?", societe, article, indice);
        return Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() == "O";
    }

    internal static string Tronquer(string texte, int longueur) => texte.Length <= longueur ? texte : texte[..longueur];

    private static string Marques(int n) => string.Join(", ", Enumerable.Repeat("?", n));

    private static async Task Executer(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, sql, valeurs);
        cmd.Transaction = tx;
        await cmd.ExecuteNonQueryAsync(ct);
    }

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
