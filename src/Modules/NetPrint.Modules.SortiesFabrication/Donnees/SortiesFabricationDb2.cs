using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.SortiesFabrication.Donnees;

// =====================================================================
// Sorties de fabrication : lectures (DOS600, WinDev SortiesFabrication). Écritures : SortiesFabricationDb2.Ecritures.cs.
// SQL repris des requêtes du WinDev, paramétré.
// =====================================================================

// En-tête de l'OF (AB001) et son client (AA0003)
internal sealed record EnteteOf(
    int Type, bool Solde, bool SousTraite, bool Synchronise, int Devis, int Version, int Hypothese, string Designation,
    string Client, int QuantiteCommandee, int Tolerance, int QuantiteFabriquee, int QuantiteLivree);

// Article à fabriquer (AB0020) avec ce qu'il faut pour la saisie, les contrôles et les écritures
internal sealed record LigneLue(
    int Ligne, string Article, string Indice, string Designation, string ReferenceImpression, int QuantiteAFabriquer,
    int DejaFabrique, int Commande, string CleCommande, int QuantiteAffectee, bool Soldee, bool GereEnStock, string TypeArticle,
    string TypeFacturation, int DepotLigne, string Famille, string SousFamille, int DerniereFabrication, int EmballageArticle,
    decimal PoidsArticle, int MoisDlu, int DluLigne, ValorisationLigne Valorisation,
    int MatiereCaisse = 0,              // SPF010.AMATUC : caisse d'emballage (sortie automatique, DOS008.PSAUTO)
    string NomMatiere = "", string FamilleMatiere = "", string SousFamilleMatiere = "");   // C000F.GNOM, GFAMIL, GSSFAM

// Période de stock ouverte et gestion par emplacement d'un type de stock (AG00F)
internal sealed record TypeStockSorties(int Annee, int Mois, bool ParEmplacement)
{
    public DateOnly? Debut => Annee > 0 && Mois is >= 1 and <= 12 ? new DateOnly(Annee, Mois, 1) : null;
    public DateOnly? Fin => Debut?.AddMonths(1).AddDays(-1);
}

internal sealed partial class SortiesFabricationDb2(IConfiguration config, ILogger<SortiesFabricationDb2>? journal = null)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private Task<Lecteur> Lire(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs) =>
        Lecteur.ExecuterAsync(cnx, null, sql.Replace("{b}", Bib), ct, valeurs);

    private Task<Lecteur> Lire(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        Lecteur.ExecuterAsync(cnx, tx, sql.Replace("{b}", Bib), ct, valeurs);

    // Lot d'un OF : n° sur 5 chiffres + clé (A700F.MVLOT, AL00F.PLLOT) ; clé du verrou PRTLCK « DOSSIER » : société sur 4 en plus
    public static string Lot(int numero, string cle) => $"{numero:00000}{cle}";
    public static string CleVerrou(int societe, int numero, string cle) => $"{societe:0000}{Lot(numero, cle)}";

    // ---------- Paramètres société (InitVarGlobales du WinDev) ----------
    public async Task<ParametresSorties> ParametresAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var sop20 = "";
        await using (var rd = await Lire(cnx, "SELECT SOP20 FROM {b}.AA0007 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", ct, societe))
            if (await rd.ReadAsync(ct)) sop20 = rd.Texte(0);

        string negoce = "", p1 = "", p2 = "", p3 = "", semiFini = "";
        var depot = 0;
        await using (var rd = await Lire(cnx,
                         "SELECT PSTSNE, PSTSP1, PSTSP2, PSTSP3, PSTSSF, PSDEPP FROM {b}.STO005 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY",
                         ct, societe))
            if (await rd.ReadAsync(ct))
                (negoce, p1, p2, p3, semiFini, depot) = (rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Entier(5));

        bool valoriser = false, popt01 = false, popt07 = false;
        var pddevt = "";
        var tolerance = 0m;
        await using (var rd = await Lire(cnx, "SELECT POPT04, PDDEVT, POPT01, PTOLCQ, POPT07 FROM {b}.DOS005 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY",
                         ct, societe))
            if (await rd.ReadAsync(ct))
                (valoriser, pddevt, popt01, tolerance, popt07) = (rd.Texte(0) == "O", rd.Texte(1), rd.Texte(2) == "O", rd.Nombre(3), rd.Texte(4) == "O");

        var emplacement = "";
        await using (var rd = await Lire(cnx,
                         "SELECT CEMPD FROM {b}.AH00F WHERE RSOC = ? AND RCMVT = 'MS' AND CMTAG <> '*' FETCH FIRST 1 ROW ONLY", ct, societe))
            if (await rd.ReadAsync(ct)) emplacement = rd.Texte(0);

        // Sortie automatique des caisses (DOS008), avec la période ouverte de son type de stock (AG00F)
        ParametresCaisses? caisses = null;
        await using (var rd = await Lire(cnx, """
                         SELECT a.PSAUTO, a.PSCOEF, a.PSTYPS, a.PSCMVT, COALESCE(b.TSAA, 0), COALESCE(b.TSMM, 0), a.PSPRA
                         FROM {b}.DOS008 a LEFT JOIN {b}.AG00F b ON a.RSOC = b.RSOC AND a.PSTYPS = b.TSTSTO AND b.TSTAG <> '*'
                         WHERE a.RSOC = ? FETCH FIRST 1 ROW ONLY
                         """, ct, societe))
            if (await rd.ReadAsync(ct) && rd.Texte(0) == "O" && rd.Texte(2).Trim() != "")
                caisses = new ParametresCaisses(rd.Texte(2).Trim(), rd.Texte(3).Trim(), rd.Nombre(1), rd.Texte(6) == "O", rd.Entier(4), rd.Entier(5));

        var evenement = false;
        await using (var rd = await Lire(cnx, "SELECT EVAOP1 FROM {b}.EVE005 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", ct, societe))
            if (await rd.ReadAsync(ct)) evenement = rd.Texte(0) == "O";

        static bool Car(string zone, int rang, char valeur) => zone.Length >= rang && zone[rang - 1] == valeur;
        return new ParametresSorties(sop20, valoriser, negoce, p1, p2, p3, semiFini, depot,
            SolderParDefaut: Car(pddevt, 7, 'D'), RecopierEmballage: Car(pddevt, 4, 'O'), emplacement, evenement,
            ControleProductionDeclaree: popt01, ToleranceProduction: tolerance, VentilerSurplus: popt07, Caisses: caisses);
    }

    // ---------- OF (Controle du WinDev, ENDRT1 de DOS600) ----------
    public async Task<EnteteOf?> EnteteAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int numero, string cle, CancellationToken ct)
    {
        const string sql = """
            SELECT h.CCTYPC, h.CCTAGS, h.CCOP10, h.CCOP11, h.CCDEV, h.CCVERS, h.CCHYP, h.CCDES1, h.CCQTEC, h.CCQTOL, h.CCQTEF,
                   h.CCQTEL, COALESCE(c.CMODIR, '')
            FROM {b}.AB001 h
            LEFT JOIN {b}.AA0003 c ON h.RSOC = c.RSOC AND h.RGEN = c.RGEN AND h.RCLI = c.RCLI
            WHERE h.RSOC = ? AND h.RDOSS = ? AND h.CCDCLE = ?
            """;
        await using var rd = tx is null
            ? await Lire(cnx, sql, ct, societe, numero, cle)
            : await Lire(cnx, tx, sql + " WITH RS USE AND KEEP EXCLUSIVE LOCKS", ct, societe, numero, cle);
        if (!await rd.ReadAsync(ct)) return null;
        return new EnteteOf(int.TryParse(rd.Texte(0), out var type) ? type : 0, rd.Texte(1) == "D", rd.Texte(2) == "O",
            rd.Texte(3) == "O", rd.Entier(4), rd.Entier(5), rd.Entier(6), rd.Texte(7), rd.Texte(12), rd.Entier(8), rd.Entier(9),
            rd.Entier(10), rd.Entier(11));
    }

    // Production déclarée d'un article de l'OF par le pointage de l'atelier (PAT105F), pour le contrôle POPT01
    public async Task<decimal> ProductionDeclareeAsync(OdbcConnection cnx, int societe, int numero, string cle, string article,
        string indice, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, """
            SELECT COALESCE(SUM(SFQTE), 0) FROM {b}.PAT105F WHERE RSOC = ? AND SFDOSS = ? AND SFCLE = ? AND SFART = ? AND SFIND = ?
            """, ct, societe, numero, cle, article, indice);
        return await rd.ReadAsync(ct) ? rd.Nombre(0) : 0m;
    }

    // Déjà sorti d'un article de l'OF au dépôt principal pour la même commande servie (DOS010), pour le surplus POPT07
    public async Task<int> DejaSortiAuDepotAsync(OdbcConnection cnx, int societe, int numero, string cle, string article, string indice,
        int depot, int commande, string cleCommande, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, """
            SELECT COALESCE(SUM(SFQTEF), 0) FROM {b}.DOS010
            WHERE RSOC = ? AND SFNDOS = ? AND SFCLEF = ? AND SFART = ? AND SFIND = ? AND SFDEP = ? AND SFDOSC = ? AND SFCLEC = ?
            """, ct, societe, numero, cle, article, indice, depot, commande, cleCommande);
        return await rd.ReadAsync(ct) ? rd.Entier(0) : 0;
    }

    // Recherche d'OF (RechercheDossiers du WinDev) : types 1 et 2, non sous-traités ; critères facultatifs combinés
    public async Task<List<OfTrouve>> RechercherOfsAsync(OdbcConnection cnx, int societe, RechercheOfs c, CancellationToken ct)
    {
        var sql = new System.Text.StringBuilder("""
            SELECT h.RDOSS, h.CCDCLE, h.CCTYPC, h.CCDES1, COALESCE(c.CMODIR, ''), h.CCQTEC, h.CCQTEF, h.CCTAGS
            FROM {b}.AB001 h
            LEFT JOIN {b}.AA0003 c ON h.RSOC = c.RSOC AND h.RGEN = c.RGEN AND h.RCLI = c.RCLI
            WHERE h.RSOC = ? AND h.CCOP10 <> 'O'
            """);
        var valeurs = new List<object?> { societe };
        if (c.Type is 1 or 2)
        {
            sql.Append(" AND h.CCTYPC = ?");
            valeurs.Add(c.Type.ToString());
        }
        else sql.Append(" AND h.CCTYPC IN ('1', '2')");
        if (!c.AvecSoldes) sql.Append(" AND h.CCTAGS <> 'D'");
        if (c.Numero is > 0)
        {
            sql.Append(" AND h.RDOSS = ?");
            valeurs.Add(c.Numero.Value);
        }
        if (c.CompteGeneral is > 0 && c.CompteClient is > 0)
        {
            sql.Append(" AND h.RGEN = ? AND h.RCLI = ?");
            valeurs.Add(c.CompteGeneral.Value);
            valeurs.Add(c.CompteClient.Value);
        }
        if ((c.Client ?? "").Trim() is { Length: > 0 } client)
        {
            sql.Append(" AND UPPER(c.CMODIR) LIKE ?");
            valeurs.Add($"%{client.ToUpperInvariant()}%");
        }
        if ((c.Article ?? "").Trim() is { Length: > 0 } article)
        {
            sql.Append(" AND EXISTS (SELECT 1 FROM {b}.AB0020 a WHERE a.RSOC = h.RSOC AND a.RDOSS = h.RDOSS AND a.LADCLE = h.CCDCLE");
            sql.Append(" AND a.LAART LIKE ?)");
            valeurs.Add($"{article.ToUpperInvariant()}%");
        }
        sql.Append($" ORDER BY h.RDOSS DESC, h.CCDCLE DESC FETCH FIRST {LimitesRechercheOfs.Lignes} ROWS ONLY");

        var ofs = new List<OfTrouve>();
        await using var rd = await Lire(cnx, sql.ToString(), ct, valeurs.ToArray());
        while (await rd.ReadAsync(ct))
            ofs.Add(new OfTrouve(rd.Entier(0), rd.Texte(1), int.TryParse(rd.Texte(2), out var type) ? type : 0, rd.Texte(3),
                rd.Texte(4), rd.Entier(5), rd.Entier(6), rd.Texte(7) == "D"));
        return ofs;
    }

    // Profil qui tient le verrou du dossier (PRTLCK « DOSSIER », DOS600 SPMAJE, WinDev, saisie des BL), sinon null
    public async Task<string?> DetenteurVerrouAsync(OdbcConnection cnx, int societe, int numero, string cle, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT PLPROF FROM {b}.PRTLCK WHERE PLFIC = 'DOSSIER' AND PLCLE = ? FETCH FIRST 1 ROW ONLY",
            ct, CleVerrou(societe, numero, cle));
        return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
    }

    // Un article de l'OF est géré par unités (SPF010.AGESTU) : saisie par l'application des unités (SSCC), pas ici (WinDev)
    public async Task<bool> ArticleParUnitesAsync(OdbcConnection cnx, int societe, int numero, string cle, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, """
            SELECT 1 FROM {b}.AB0020 a
            JOIN {b}.SPF010 b ON a.RSOC = b.RSOC AND a.LAART = b.AARTIC AND a.LAIND = b.AINDIC
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.LADCLE = ? AND b.AGESTU <> ' ' FETCH FIRST 1 ROW ONLY
            """, ct, societe, numero, cle);
        return await rd.ReadAsync(ct);
    }

    // Articles à fabriquer (InitCreation du WinDev) : hors lignes LATYPE = S ; soldés seulement sur demande. Valorisation : unité
    // de l'article, 1re ligne de la commande servie (NEG100) et son unité.
    public async Task<List<LigneLue>> LignesAsync(OdbcConnection cnx, int societe, int numero, string cle, bool avecSoldes,
        decimal prixRevientDevis, decimal quantiteDevis, CancellationToken ct)
    {
        var lignes = new List<LigneLue>();
        const string sql = """
            SELECT a.LALIG, a.LAART, a.LAIND, b.ADES, b.ARFIMP, a.LAQTEC, a.LAQTEF, a.LADOSC, a.LACLDC, a.LAQTEA, a.LASOLD,
                   b.ASTK, b.ATYPEA, b.ATYFAC, a.LADEPD, b.AFAM, b.ASFAM, b.ADTFAB, b.AEMBP, b.APDSU, b.ANBDLU, a.LADLU,
                   c.TNUM, f.TNUM, d.DNPUS, d.DNPXCE, d.DNQTEC, b.APRVT, b.APVENT,
                   b.AMATUC, COALESCE(j.GNOM, ''), COALESCE(j.GFAMIL, ''), COALESCE(j.GSSFAM, '')
            FROM {b}.AB0020 a
            JOIN {b}.SPF010 b ON a.RSOC = b.RSOC AND a.LAART = b.AARTIC AND a.LAIND = b.AINDIC
            LEFT JOIN {b}.AA00083 c ON b.RSOC = c.RSOC AND b.AUNITE = c.RARG AND c.RTABLE = 'UV' AND c.TTAG <> '*'
            LEFT JOIN {b}.NEG100 d ON a.RSOC = d.RSOC AND a.LADOSC = d.RDOSS AND a.LACLDC = d.DNDCLE AND a.LAART = d.DNART
                 AND a.LAIND = d.DNIND
                 AND d.DNNLIG = (SELECT MIN(e.DNNLIG) FROM {b}.NEG100 e WHERE e.RSOC = d.RSOC AND e.RDOSS = d.RDOSS
                                 AND e.DNDCLE = d.DNDCLE AND e.DNART = d.DNART AND e.DNIND = d.DNIND)
            LEFT JOIN {b}.AA00083 f ON d.RSOC = f.RSOC AND d.DNUV = f.RARG AND f.RTABLE = 'UV' AND f.TTAG <> '*'
            LEFT JOIN {b}.C000F j ON b.RSOC = j.RSOC AND b.AMATUC = j.RMATIE
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.LADCLE = ? AND a.LATYPE <> 'S'
            """;
        var filtre = avecSoldes ? "" : " AND a.LASOLD <> 'O'";
        await using var rd = await Lire(cnx, sql + filtre + " ORDER BY a.LAART, a.LAIND, a.LADOSC, a.LACLDC", ct, societe, numero, cle);
        while (await rd.ReadAsync(ct))
            lignes.Add(new LigneLue(
                Ligne: rd.Entier(0), Article: rd.Texte(1), Indice: rd.Texte(2), Designation: rd.Texte(3), ReferenceImpression: rd.Texte(4),
                QuantiteAFabriquer: rd.Entier(5), DejaFabrique: rd.Entier(6), Commande: rd.Entier(7), CleCommande: rd.Texte(8),
                QuantiteAffectee: rd.Entier(9), Soldee: rd.Texte(10) == "O", GereEnStock: rd.Texte(11) == "O", TypeArticle: rd.Texte(12),
                TypeFacturation: rd.Texte(13), DepotLigne: rd.Entier(14), Famille: rd.Texte(15), SousFamille: rd.Texte(16),
                DerniereFabrication: rd.Entier(17), EmballageArticle: rd.Entier(18), PoidsArticle: rd.Nombre(19), MoisDlu: rd.Entier(20),
                DluLigne: rd.Entier(21),
                Valorisation: new ValorisationLigne(
                    CoefficientArticle: ReglesSorties.CoefficientArticle(rd.Nombre(22)), Commande: rd.Entier(7),
                    CoefficientCommande: rd.Nombre(23), PrixVenteCommande: rd.Nombre(24), PrixCommande: rd.Nombre(25),
                    QuantiteCommande: rd.Nombre(26), PrixRevientArticle: rd.Nombre(27), PrixVenteArticle: rd.Nombre(28),
                    PrixRevientDevis: prixRevientDevis, QuantiteDevis: quantiteDevis),
                MatiereCaisse: rd.Entier(29), NomMatiere: rd.Texte(30), FamilleMatiere: rd.Texte(31), SousFamilleMatiere: rd.Texte(32)));
        return lignes;
    }

    // Prix de revient et quantité de l'hypothèse du devis de l'OF (D5000F), pour la valorisation SOP20 = 2
    public async Task<(decimal Prix, decimal Quantite)> DevisAsync(OdbcConnection cnx, int societe, EnteteOf of, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT DEPR, DEQTED FROM {b}.D5000F WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?",
            ct, societe, of.Devis, of.Version, of.Hypothese);
        return await rd.ReadAsync(ct) ? (rd.Nombre(0), rd.Nombre(1)) : (0m, 0m);
    }

    // Poids unitaire et emballage par du lot de l'OF au dépôt principal (InitPoidsEmbPar du WinDev), avec l'indice (anomalie A5)
    public async Task<(decimal Poids, int Emballage)> LotAsync(OdbcConnection cnx, int societe, string typeStock, int depot,
        string article, string indice, string lot, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, """
            SELECT PLPSD1, PLEMB1 FROM {b}.AL00F
            WHERE RSOC = ? AND PLTSTO = ? AND PLDEP = ? AND PLREF = ? AND PLIND = ? AND PLLOT = ? FETCH FIRST 1 ROW ONLY
            """, ct, societe, typeStock, depot, article, indice, lot);
        return await rd.ReadAsync(ct) ? (rd.Nombre(0), rd.Entier(1)) : (0m, 0);
    }

    // Dépôts actifs (B100F) : choix de la saisie et contrôles (existence, quarantaine)
    public async Task<List<(int Code, string Libelle, string Type)>> DepotsAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var depots = new List<(int, string, string)>();
        await using var rd = await Lire(cnx, "SELECT RDEP, DDIR, DSTYPE FROM {b}.B100F WHERE RSOC = ? AND DTAG <> '*' ORDER BY RDEP", ct, societe);
        while (await rd.ReadAsync(ct)) depots.Add((rd.Entier(0), rd.Texte(1), rd.Texte(2)));
        return depots;
    }

    // Types de stock (AG00F) : période ouverte (TSAA, TSMM) et gestion par emplacement (TSEMP)
    public async Task<Dictionary<string, TypeStockSorties>> TypesStockAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var types = new Dictionary<string, TypeStockSorties>(StringComparer.Ordinal);
        await using var rd = await Lire(cnx, "SELECT TSTSTO, TSAA, TSMM, TSEMP FROM {b}.AG00F WHERE RSOC = ?", ct, societe);
        while (await rd.ReadAsync(ct)) types.TryAdd(rd.Texte(0), new TypeStockSorties(rd.Entier(1), rd.Entier(2), rd.Texte(3) == "O"));
        return types;
    }

    // Inventaire en cours de saisie sur l'article (STOIND, WinDev)
    public async Task<bool> InventaireEnCoursAsync(OdbcConnection cnx, int societe, string typeStock, string article, string indice,
        CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT 1 FROM {b}.STOIND WHERE RSOC = ? AND SITSTO = ? AND SDREF = ? AND SDIND = ? FETCH FIRST 1 ROW ONLY",
            ct, societe, typeStock, article, indice);
        return await rd.ReadAsync(ct);
    }

    // Lot bloqué par la qualité (CQU150) : pour tout l'OF, ou pour un article de l'OF
    public async Task<bool> LotBloqueAsync(OdbcConnection cnx, int societe, int numero, string cle, string? article, string? indice,
        CancellationToken ct)
    {
        await using var rd = article is null
            ? await Lire(cnx, "SELECT 1 FROM {b}.CQU150 WHERE RSOC = ? AND LBDOSS = ? AND LBDCLE = ? FETCH FIRST 1 ROW ONLY", ct, societe, numero, cle)
            : await Lire(cnx, "SELECT 1 FROM {b}.CQU150 WHERE RSOC = ? AND LBDOSS = ? AND LBDCLE = ? AND LBART = ? AND LBIND = ? FETCH FIRST 1 ROW ONLY",
                ct, societe, numero, cle, article, indice ?? "");
        return await rd.ReadAsync(ct);
    }

    // Emplacement existant (STO050)
    public async Task<bool> EmplacementExisteAsync(OdbcConnection cnx, int societe, string emplacement, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT 1 FROM {b}.STO050 WHERE RSOC = ? AND ESEMP = ? FETCH FIRST 1 ROW ONLY", ct, societe, emplacement);
        return await rd.ReadAsync(ct);
    }
}
