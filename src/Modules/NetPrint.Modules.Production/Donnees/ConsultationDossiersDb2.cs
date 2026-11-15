using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Lecture des dossiers de fabrication : en-tête AB001 (+ client AA0003, client facturé, représentant B000F, catégorie AA0009,
// sous-catégorie AE0003, type de production AA00081 'TP'), articles à fabriquer AB0020 (+ SPF010), chapitres DOS005.
// =====================================================================
internal sealed class ConsultationDossiersDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<ResultatRecherche<DossierResume>> RechercherAsync(int societe, CriteresDossiers c, CancellationToken ct)
    {
        var requete = RequeteListeDossiers.Construire(Bib, societe, c);
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await LireAsync(cnx, requete.Sql, requete.Parametres, ct);
        var liste = new List<DossierResume>();
        while (await rd.ReadAsync(ct)) liste.Add(LireResume(rd));
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    internal static DossierResume LireResume(DbDataReader rd)
    {
        var premiere = rd.Texte(28);
        return new DossierResume(
            Numero: rd.Entier(0), Cle: rd.Texte(1), Type: rd.Texte(2) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple,
            CompteGeneral: rd.Entier(3), CompteClient: rd.Entier(4), NomClient: rd.Texte(5), ReferenceCommande: rd.Texte(6),
            Designation: $"{rd.Texte(7)} {rd.Texte(8)}".Trim(), Quantite: Convert.ToInt64(rd.Nombre(9)), QuantiteFabriquee: rd.Nombre(10),
            DateOuverture: BaseDb2.Date(rd.Entier(11), rd.Entier(12), rd.Entier(13)),
            DateLivraison: BaseDb2.Date(rd.Entier(14), rd.Entier(15), rd.Entier(16)),
            DateSolde: BaseDb2.Date(rd.Entier(17), rd.Entier(18), rd.Entier(19)), Solde: rd.Texte(20) != "",
            Fabricant: rd.Texte(21), Representant: rd.Entier(22), NomRepresentant: rd.Texte(23), Devis: rd.Entier(24), Modele: rd.Entier(25),
            ReferenceImprime: rd.Texte(26), NombreArticles: rd.Entier(27),
            PremiereCommande: CommandeDuLot(premiere), NombreCommandes: rd.Entier(29));
    }

    // « 96334» + clé (DIGITS(LADOSC) CONCAT LACLDC) → commande 96334 / clé
    internal static CommandeOrigine? CommandeDuLot(string valeur) =>
        valeur.Length >= 5 && int.TryParse(valeur[..5], out var n) && n > 0 ? new CommandeOrigine(n, valeur[5..].Trim()) : null;

    public async Task<FicheDossier?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        EnteteDossier entete;
        object?[] parametres = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using (var rd = await LireAsync(cnx, $"""
            SELECT a.RDOSS, a.CCDCLE, a.CCTYPC, a.RGEN, a.RCLI, e.CNOM, a.CGENF, a.CCLIF, f.CNOM,
                   a.CCDES1, a.CCDES2, a.CCREFC, a.CCNINT, a.CCAT, ca.TLIB1, a.CCSCAT, sc.TLIB1,
                   a.CCDATA, a.CCDATM, a.CCDATJ, a.CCDENA, a.CCDENM, a.CCDENJ, a.CCDTLA, a.CCDTLM, a.CCDTLJ, a.CCSLDA, a.CCSLDM, a.CCSLDJ,
                   a.CCTAGS, a.CCQTEC, a.CCQTOL, a.CCTOLP, a.CCQTEF, a.CCQTEL, a.CCQTEP, a.CCPXVE, a.CCUNIT,
                   a.CCDEV, a.CCVERS, a.CCHYP, a.CCMODL, a.CCDOSM, a.CCCLEM, a.CCDOSP, a.CCCLEP,
                   a.CCINAT, a.CCREP, r.INOM, a.CCRFIM, a.CCBAT, a.CCOPT9, a.CCNORM, a.CCENSE, a.CCMACP, a.CCLRFF, a.CCHAFF,
                   a.CCOPT6, tp.TLIB1, a.CCPROF, a.CCARC
            FROM {b}.AB001 a
            LEFT OUTER JOIN {b}.AA0003 e ON e.RSOC = a.RSOC AND e.RGEN = a.RGEN AND e.RCLI = a.RCLI
            LEFT OUTER JOIN {b}.AA0003 f ON f.RSOC = a.RSOC AND f.RGEN = a.CGENF AND f.RCLI = a.CCLIF AND a.CCLIF <> 0
            LEFT OUTER JOIN {b}.B000F r ON r.RSOC = a.RSOC AND r.RREPR = a.CCREP AND r.ITAG <> '*'
            LEFT OUTER JOIN {b}.AA0009 ca ON ca.RSOC = a.RSOC AND ca.RCAT = a.CCAT AND ca.TTAG <> '*'
            LEFT OUTER JOIN {b}.AE0003 sc ON sc.RSOC = a.RSOC AND sc.RCAT = a.CCAT AND sc.RSCAT = a.CCSCAT AND sc.TTAG <> '*'
            LEFT OUTER JOIN {b}.AA00081 tp ON tp.RSOC = a.RSOC AND tp.RTABLE = 'TP' AND tp.RARG = a.CCOPT6 AND a.CCOPT6 <> ' ' AND tp.TTAG <> '*'
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, parametres, ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            static CommandeOrigine? Dossier(int n, string c) => n > 0 ? new CommandeOrigine(n, c) : null;
            entete = new EnteteDossier(
                Numero: rd.Entier(0), Cle: rd.Texte(1), Type: rd.Texte(2) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple,
                CompteGeneral: rd.Entier(3), CompteClient: rd.Entier(4), NomClient: rd.Texte(5),
                CompteGeneralFacture: rd.Entier(6), CompteClientFacture: rd.Entier(7), NomClientFacture: rd.Texte(8),
                Designation1: rd.Texte(9), Designation2: rd.Texte(10), ReferenceCommande: rd.Texte(11), Interlocuteur: rd.Texte(12),
                Categorie: rd.Texte(13), LibelleCategorie: rd.Texte(14), SousCategorie: rd.Texte(15), LibelleSousCategorie: rd.Texte(16),
                DateOuverture: BaseDb2.Date(rd.Entier(17), rd.Entier(18), rd.Entier(19)),
                DateEntreeCommande: BaseDb2.Date(rd.Entier(20), rd.Entier(21), rd.Entier(22)),
                DateLivraison: BaseDb2.Date(rd.Entier(23), rd.Entier(24), rd.Entier(25)),
                DateSolde: BaseDb2.Date(rd.Entier(26), rd.Entier(27), rd.Entier(28)), Solde: rd.Texte(29) != "",
                Quantite: Convert.ToInt64(rd.Nombre(30)), QuantiteTolerance: Convert.ToInt64(rd.Nombre(31)), PourcentageTolerance: rd.Nombre(32),
                QuantiteFabriquee: Convert.ToInt64(rd.Nombre(33)), QuantiteLivree: Convert.ToInt64(rd.Nombre(34)),
                QuantiteFacturee: Convert.ToInt64(rd.Nombre(35)), Prix: rd.Nombre(36), Unite: rd.Texte(37),
                Devis: rd.Entier(38), VersionDevis: rd.Entier(39), HypotheseDevis: rd.Entier(40), Modele: rd.Entier(41),
                DossierMere: Dossier(rd.Entier(42), rd.Texte(43)), DossierPrecedent: Dossier(rd.Entier(44), rd.Texte(45)),
                Fabricant: rd.Texte(46), Representant: rd.Entier(47), NomRepresentant: rd.Texte(48), ReferenceImprime: rd.Texte(49),
                BonATirer: rd.Texte(50) == "O", BatMachine: rd.Texte(51) == "O", Norme: rd.Texte(52), Enseigne: rd.Texte(53),
                MachinePrincipale: rd.Texte(54), LargeurFini: rd.Nombre(55), HauteurFini: rd.Nombre(56),
                TypeProduction: rd.Texte(58) != "" ? rd.Texte(58) : rd.Texte(57), Profil: rd.Texte(59),
                // Type de coût du devis (HistoriqueDossiers, lien vers ConsultationDevis) : T si CCARC = 'T', sinon C
                TypeCoutDevis: rd.Texte(60) == "T" ? "T" : "C");
        }

        var articles = new List<ArticleAFabriquer>();
        await using (var rd = await LireAsync(cnx, $"""
            SELECT l.LALIG, l.LAART, l.LAIND, s.ADES, s.ARFIMP, l.LAQTEC, l.LAQTEF, l.LAQTEA, l.LADTFF, l.LASOLD, l.LATYPE, l.LADEPD,
                   l.LADOSC, l.LACLDC
            FROM {b}.AB0020 l
            LEFT OUTER JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND
            WHERE l.RSOC = ? AND l.RDOSS = ? AND l.LADCLE = ?
            ORDER BY l.LALIG
            """, [societe, numero, cle], ct))
        {
            while (await rd.ReadAsync(ct))
            {
                var stock = rd.Texte(10) == "S";
                articles.Add(new ArticleAFabriquer(
                    Ligne: rd.Entier(0), Article: rd.Texte(1), Indice: rd.Texte(2), Designation: rd.Texte(3), ReferenceImprime: rd.Texte(4),
                    QuantiteLancee: Convert.ToInt64(rd.Nombre(5)), QuantiteFabriquee: rd.Nombre(6), QuantiteAffectee: Convert.ToInt64(rd.Nombre(7)),
                    DateMiseADisposition: BaseDb2.DateAAAAMMJJ(rd.Entier(8)), Solde: rd.Texte(9) == "O", PourStock: stock, Depot: rd.Entier(11),
                    Commande: !stock && rd.Entier(12) > 0 ? new CommandeOrigine(rd.Entier(12), rd.Texte(13)) : null));
            }
        }

        var chapitres = await ChapitresAsync(cnx, societe, ct);
        // Les articles d'un OF restent consultables même si la société n'a pas le chapitre DOS591 dans DOS005
        if (entete.Type == TypeDossier.Of && !chapitres.Any(c => c.Code == "DOS591"))
            chapitres = [.. chapitres, new ChapitreDossier("DOS591", "Articles à fabriquer")];
        return new FicheDossier(entete, articles, chapitres);
    }

    // Chapitres de DOS005 dans l'ordre (15 cases PDONnn / PDOLnn) ; la case sans programme « Gamme opératoire » = GammeDP2.
    // Sans paramétrage DOS005 : l'en-tête seul
    private async Task<IReadOnlyList<ChapitreDossier>> ChapitresAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var colonnes = string.Join(", ", Enumerable.Range(1, 15).Select(i => $"PDON{i:00}, PDOL{i:00}"));
        var cases = new List<(string, string)>();
        await using (var rd = await LireAsync(cnx, $"SELECT {colonnes} FROM {Bib}.DOS005 WHERE RSOC = ?", [societe], ct))
        {
            if (await rd.ReadAsync(ct))
                for (var i = 0; i < 15; i++) cases.Add((rd.Texte(2 * i), rd.Texte(2 * i + 1)));
        }
        return Chapitres(cases);
    }

    internal static IReadOnlyList<ChapitreDossier> Chapitres(IEnumerable<(string Programme, string Libelle)> cases)
    {
        var liste = new List<ChapitreDossier>();
        foreach (var (programme, libelle) in cases)
        {
            var code = programme.Trim().ToUpperInvariant();
            if (code == "" && libelle.Trim() != "") code = "GAMME";
            if (code == "" || AffichageDossiers.HorsPerimetre.Contains(code) || liste.Any(c => c.Code == code)) continue;
            liste.Add(new ChapitreDossier(code, Libelle(libelle, code)));
        }
        if (!liste.Any(c => c.Code == "DOS500")) liste.Insert(0, new ChapitreDossier("DOS500", "En-tête"));
        return liste;
    }

    // Libellé de DOS005 avec une majuscule (« matières » → « Matières »), sinon le libellé par défaut du chapitre
    private static string Libelle(string libelle, string code)
    {
        var l = libelle.Trim();
        if (l == "") return code == "GAMME" ? "Gamme opératoire" : code;
        return char.ToUpper(l[0]) + l[1..];
    }

    // OF ouverts (AB001, du représentant imposé s'il y en a un) ou demandés et pas encore ouverts (AB001T) ; un lien AB0020
    // orphelin (dossier supprimé ou d'un autre type) ou vers un OF d'un autre représentant n'est pas montré
    public async Task<IReadOnlyList<OfServant>> OfsDeLaCommandeAsync(int societe, int commande, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        object?[] parametres = representant is null ? [societe, commande, cle] : [representant, societe, commande, cle];
        await using var rd = await LireAsync(cnx, $"""
            SELECT l.RDOSS, l.LADCLE, COUNT(*), SUM(l.LAQTEC), SUM(l.LAQTEF), MIN(l.LASOLD), MAX(CASE WHEN a.RDOSS IS NULL THEN 0 ELSE 1 END)
            FROM {b}.AB0020 l
            LEFT OUTER JOIN {b}.AB001 a ON a.RSOC = l.RSOC AND a.RDOSS = l.RDOSS AND a.CCDCLE = l.LADCLE AND a.CCTYPC IN ('1', '2'){(representant is null ? "" : " AND a.CCREP = ?")}
            LEFT OUTER JOIN {b}.AB001T t ON t.RSOC = l.RSOC AND t.RDOSS = l.RDOSS AND t.CCDCLE = l.LADCLE
            WHERE l.RSOC = ? AND l.LADOSC = ? AND l.LACLDC = ?
            GROUP BY l.RDOSS, l.LADCLE
            HAVING MAX(CASE WHEN a.RDOSS IS NULL THEN 0 ELSE 1 END) = 1 OR MAX(CASE WHEN t.RDOSS IS NULL THEN 0 ELSE 1 END) = 1
            ORDER BY l.RDOSS DESC, l.LADCLE
            """, parametres, ct);
        var liste = new List<OfServant>();
        while (await rd.ReadAsync(ct))
        {
            var (numero, cleOf, ouvert) = (rd.Entier(0), rd.Texte(1), rd.Entier(6) == 1);
            // Soldé : tous les articles de la commande dans cet OF sont soldés (MIN de LASOLD : ' ' / 'N' < 'O')
            liste.Add(new OfServant(new NumeroOf(numero, cleOf), rd.Entier(2), Convert.ToInt64(rd.Nombre(3)), rd.Nombre(4), rd.Texte(5) == "O",
                ouvert, ouvert ? UrlsProduction.Dossier(numero, cleOf) : UrlsProduction.OfAOuvrir(numero)));
        }
        return liste;
    }

    // Commande simple (type 1) accessible : client et solde
    public async Task<EnteteFacturationDossier?> EnteteFacturationAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        object?[] p = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using var rd = await LireAsync(cnx, $"""
            SELECT a.RGEN, a.RCLI, a.CCTAGS, a.CCOP11 FROM {b}.AB001 a
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ? AND a.CCTYPC = '1'{(representant is null ? "" : " AND a.CCREP = ?")}
            """, p, ct);
        return await rd.ReadAsync(ct) ? new EnteteFacturationDossier(rd.Entier(0), rd.Entier(1), rd.Texte(2) != "", rd.Texte(3) == "O") : null;
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static Task<DbDataReader> LireAsync(OdbcConnection cnx, string sql, IEnumerable<object?> parametres, CancellationToken ct) =>
        Db2Production.Lire(cnx, null, sql, ct, [.. parametres]);
}
