using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Données des éditions d'un dossier (lot P6e), en lecture seule.
// Articles à fabriquer (DOS514P) : AB001 + client AA0003, DOS005.PDDEVT (une page par article), nature DOS020 de la catégorie
// (AA0009.TTPRED = 1), lignes AB0020 + SPF010, commande AB001 (CCREFC), matière C000F, structure AA00081 « NS », dépôt B100F,
// cycle BAG AB009, fiche de composition AFC020, livraisons NEG100 (+ A500F, NEG100T), données de fabrication AB0072 / SPF071,
// sens d'enroulement AA00081 « LS ».
// Répartition (DOSREPP) : la répartition est lue par RepartitionDossierDb2 ; ici le complément (client, MAD, étude, matières).
internal sealed record ArticlesEditionLus(EnteteEditionOf Entete, bool UneParPage, bool LimiteP1, NatureEdition? Nature, IReadOnlyList<LigneArticleLue> Lignes,
    IReadOnlyDictionary<(string, string), ZonesFabricationLues> DonneesOf, IReadOnlyDictionary<(string, string), ZonesFabricationLues> DonneesArticles,
    IReadOnlyDictionary<string, string> SensEnroulement);

internal sealed record LigneArticleLue(string Article, string Indice, long Quantite, string Commande, string ReferenceCommande, DateOnly? MiseADisposition,
    string Depot, string Designation, string ReferenceImprimee, string Norme, int Produit, bool Bag, string TypeEmballage, int EmballagePar, int ParPalette,
    int MatiereUc, string LibelleMatiereUc, string LibelleStructure, string Box, string Ean, string ReferenceCouleur,
    IReadOnlyList<string> DescriptionTechnique, IReadOnlyList<string> ObservationsBagDossier, IReadOnlyList<string> ObservationsBagArticle,
    string BoxFicheComposition, IReadOnlyList<string> TextesCommande, IReadOnlyList<LivraisonEditee> Livraisons, long QuantiteAffectee = 0,
    IReadOnlyList<FerEdite>? Fers = null);

// DOS020 : libellés NDTX01..24, affichage NDAA01..24 = O, sens d'enroulement NSENSE = O
internal sealed record NatureEdition(IReadOnlyList<string> Libelles, IReadOnlyList<bool> Affichees, bool SensEnroulement)
{
    public const int Zones = 24;
}

// AB0072 (F7LB, F7RA, F7SENSE, F7RPSE) ou SPF071 (A7LB, A7RP, A7SENSE, A7RPSE) ; « à reprendre » = indicateur différent de N
internal sealed record ZonesFabricationLues(IReadOnlyList<string> Valeurs, IReadOnlyList<bool> AReprendre, string Sens, bool SensAReprendre);

// Conditionnement imprimé si DOS005.PIGNOR <> O ; dorure du devis
internal sealed record ComplementRepartition(EnteteEditionOf Entete, string DesignationEtude, IReadOnlyDictionary<int, string> Matieres,
    bool AvecConditionnement = false, IReadOnlyList<DorureEditee>? Dorures = null);

internal sealed class EditionsDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private static string Liste(string prefixe, int nombre, Func<int, string>? nom = null) =>
        string.Join(", ", Enumerable.Range(1, nombre).Select(i => nom?.Invoke(i) ?? $"{prefixe}{i:00}"));

    public async Task<ArticlesEditionLus?> ArticlesAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var lecture = new Lecture(cnx, b, ct);

        var entete = await EnteteAsync(lecture, societe, numero, cle, representant);
        if (entete is null) return null;
        var (e, categorie, _) = entete.Value;

        bool uneParPage = false, limiteP1 = false;
        await using (var rd = await lecture.Lire($"SELECT PDDEVT, POPT07 FROM {b}.DOS005 WHERE RSOC = ?", societe))
            // PDDEVT : drapeaux par position, lus sans retirer les blancs de tête
            if (await rd.ReadAsync(ct))
                (uneParPage, limiteP1) = ((rd.IsDBNull(0) ? "" : Convert.ToString(rd.GetValue(0))!).PadRight(5)[4] == 'O', rd.Texte(1) == "O");

        // Nature de dossier de la catégorie, seulement si TTPRED = 1 (BalisesSup)
        NatureEdition? nature = null;
        await using (var rd = await lecture.Lire($"""
            SELECT n.NSENSE, {Liste("n.NDTX", NatureEdition.Zones)}, {Liste("n.NDAA", NatureEdition.Zones)}
            FROM {b}.AA0009 c JOIN {b}.DOS020 n ON n.RSOC = c.RSOC AND DIGITS(n.RNATD) = c.TNATD
            WHERE c.RSOC = ? AND c.RCAT = ? AND c.TTPRED = '1'
            """, societe, categorie))
            if (await rd.ReadAsync(ct))
                nature = new NatureEdition([.. Enumerable.Range(1, NatureEdition.Zones).Select(rd.Texte)],
                    [.. Enumerable.Range(1 + NatureEdition.Zones, NatureEdition.Zones).Select(i => rd.Texte(i) == "O")], rd.Texte(0) == "O");

        var lignes = new List<LigneArticleLue>();
        var commandes = new List<(int Numero, string Cle)>();
        var fiches = new List<(int Ligne, int Fiche)>();
        var details = Liste("s.ADET", 19);
        await using (var rd = await lecture.Lire($"""
            SELECT TRIM(l.LAART), TRIM(l.LAIND), l.LAQTEC, l.LADOSC, l.LACLDC, l.LADTFF, l.LADEPD, l.LALIG,
                   COALESCE(TRIM(s.ADES), ''), COALESCE(TRIM(s.ARFIMP), ''), COALESCE(TRIM(s.ACNORM), ''), COALESCE(s.AMODEL, 0),
                   COALESCE(s.ATYEMB, ''), COALESCE(s.AEMBP, 0), COALESCE(s.ANPAL, 0), COALESCE(s.AMATUC, 0), COALESCE(TRIM(m.GNOM), ''),
                   COALESCE(TRIM(ns.TLIB1), ''), COALESCE(TRIM(s.ANBOX), ''), COALESCE(TRIM(s.AEAN), ''), COALESCE(TRIM(s.ARFCOL), ''),
                   COALESCE(s.AOBSBAG1, ''), COALESCE(s.AOBSBAG2, ''), COALESCE(TRIM(c.CCREFC), ''),
                   COALESCE(NULLIF(TRIM(d.DDIR), ''), TRIM(d.DLIB), ''),
                   COALESCE(g.F9LIG, -1), COALESCE(g.F9OBSBG1, ''), COALESCE(g.F9OBSBG2, ''),
                   COALESCE((SELECT TRIM(f.FCBOX) FROM {b}.AFC020 f WHERE f.RSOC = l.RSOC AND f.RNFICO = s.ANFICO AND f.FCDOSS = l.RDOSS
                             AND f.FCDCLE = l.LADCLE AND f.LALIG = l.LALIG ORDER BY f.FDCREA DESC FETCH FIRST 1 ROW ONLY), ''),
                   {details}, l.LAQTEA, COALESCE(s.ANFICO, 0)
            FROM {b}.AB0020 l
            LEFT OUTER JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND
            LEFT OUTER JOIN {b}.C000F m ON m.RSOC = s.RSOC AND m.RMATIE = s.AMATUC AND s.AMATUC <> 0
            LEFT OUTER JOIN {b}.AA00081 ns ON ns.RSOC = s.RSOC AND ns.RTABLE = 'NS' AND ns.RARG = s.ANATST AND s.ANATST <> ' '
            LEFT OUTER JOIN {b}.AB001 c ON c.RSOC = l.RSOC AND c.RDOSS = l.LADOSC AND c.CCDCLE = l.LACLDC AND l.LADOSC <> 0
            LEFT OUTER JOIN {b}.B100F d ON d.RSOC = l.RSOC AND d.RDEP = l.LADEPD AND l.LADEPD <> 0
            LEFT OUTER JOIN {b}.AB009 g ON g.RSOC = l.RSOC AND g.RDOSS = l.RDOSS AND g.F9DCLE = l.LADCLE AND g.F9ART = l.LAART AND g.F9IND = l.LAIND
                AND g.F9LIG = (SELECT MIN(x.F9LIG) FROM {b}.AB009 x WHERE x.RSOC = l.RSOC AND x.RDOSS = l.RDOSS AND x.F9DCLE = l.LADCLE
                               AND x.F9ART = l.LAART AND x.F9IND = l.LAIND)
            WHERE l.RSOC = ? AND l.RDOSS = ? AND l.LADCLE = ?
            ORDER BY l.LALIG
            """, societe, numero, cle))
            while (await rd.ReadAsync(ct))
            {
                List<string> Non(params string[] t) => [.. t.Select(x => x.Trim()).Where(x => x != "")];
                var commande = rd.Entier(3);
                var cleCommande = rd.Texte(4);
                var cycleBag = rd.Entier(25) >= 0;
                lignes.Add(new LigneArticleLue(rd.Texte(0), rd.Texte(1), (long)rd.Nombre(2),
                    commande == 0 ? "" : $"{commande:00000}/{cleCommande}".TrimEnd('/'), rd.Texte(23), BaseDb2.DateAAAAMMJJ(rd.Entier(5)), rd.Texte(24),
                    rd.Texte(8), rd.Texte(9), rd.Texte(10), rd.Entier(11), cycleBag, rd.Texte(12), rd.Entier(13), rd.Entier(14), rd.Entier(15),
                    rd.Texte(16), rd.Texte(17), rd.Texte(18), rd.Texte(19), rd.Texte(20),
                    Non([.. Enumerable.Range(29, 19).Select(rd.Texte)]),
                    // Observations du cycle BAG du dossier, imprimées si la 1re est renseignée (sinon celles de l'article)
                    cycleBag && rd.Texte(26) != "" ? Non(rd.Texte(26), rd.Texte(27)) : [], Non(rd.Texte(21), rd.Texte(22)), rd.Texte(28),
                    [], [], (long)rd.Nombre(48)));
                commandes.Add((commande, cleCommande));
                fiches.Add((rd.Entier(7), rd.Entier(49)));
            }
        // Textes et livraisons de la commande servie, lus après (un seul lecteur ouvert à la fois), une fois par commande × article
        var dejaLus = new Dictionary<(int, string, string, string), (IReadOnlyList<string>, IReadOnlyList<LivraisonEditee>)>();
        for (var i = 0; i < lignes.Count; i++)
        {
            var (commande, cleCommande) = commandes[i];
            if (commande == 0) continue;
            var l = lignes[i];
            var cleLecture = (commande, cleCommande, l.Article, l.Indice);
            if (!dejaLus.TryGetValue(cleLecture, out var lu))
                dejaLus[cleLecture] = lu = (await TextesCommandeAsync(lecture, societe, commande, cleCommande, l.Article, l.Indice),
                    await LivraisonsAsync(lecture, societe, commande, cleCommande, l.Article, l.Indice));
            lignes[i] = l with { TextesCommande = lu.Item1, Livraisons = lu.Item2 };
        }

        // Fers à dorer / gaufrer de la fiche de composition de chaque ligne (AFC020, outillage DOSAFC), désignés par FOU010
        var fers = new Dictionary<(int, int), List<(bool Dorer, string Code)>>();
        await using (var rd = await lecture.Lire($"""
            SELECT LALIG, RNFICO, {Liste("", 5, i => $"FCFAD{i}")}, {Liste("", 5, i => $"FCGAU{i}")}
            FROM {b}.AFC020 WHERE RSOC = ? AND FCDOSS = ? AND FCDCLE = ? ORDER BY FDCREA DESC
            """, societe, numero, cle))
            while (await rd.ReadAsync(ct))
            {
                var cleFers = (rd.Entier(0), rd.Entier(1));
                if (fers.ContainsKey(cleFers)) continue;
                fers[cleFers] = [.. Enumerable.Range(2, 5).Select(i => (Dorer: true, Code: rd.Texte(i)))
                    .Concat(Enumerable.Range(7, 5).Select(i => (Dorer: false, Code: rd.Texte(i)))).Where(f => f.Code != "")];
            }
        var outils = new Dictionary<string, string>();
        foreach (var lot in fers.Values.SelectMany(f => f).Select(f => f.Code).Distinct().Chunk(200))
        {
            await using var rd = await lecture.Lire($"SELECT TRIM(DGOUT), TRIM(DGDES) FROM {b}.FOU010 WHERE RSOC = ? AND DGOUT IN ({string.Join(", ", lot.Select(_ => "?"))})",
                [societe, .. lot.Cast<object?>()]);
            while (await rd.ReadAsync(ct)) outils[rd.Texte(0)] = rd.Texte(1);
        }
        for (var i = 0; i < lignes.Count; i++)
            if (fers.TryGetValue(fiches[i], out var f) && f.Count > 0)
                lignes[i] = lignes[i] with { Fers = [.. f.Select(x => new FerEdite(x.Dorer, x.Code, outils.GetValueOrDefault(x.Code, "")))] };

        // Données de fabrication de l'OF par article (AB0072) et de l'article (SPF071)
        var donneesOf = new Dictionary<(string, string), ZonesFabricationLues>();
        var donneesArticles = new Dictionary<(string, string), ZonesFabricationLues>();
        var sens = new Dictionary<string, string>();
        if (nature is not null)
        {
            await using (var rd = await lecture.Lire($"""
                SELECT TRIM(F7ART), TRIM(F7IND), F7SENSE, F7RPSE, {Liste("F7LB", NatureEdition.Zones)}, {Liste("F7RA", NatureEdition.Zones)}
                FROM {b}.AB0072 WHERE RSOC = ? AND RDOSS = ? AND F7DCLE = ?
                """, societe, numero, cle))
                while (await rd.ReadAsync(ct)) donneesOf[(rd.Texte(0), rd.Texte(1))] = Donnees(rd);
            foreach (var (article, indice) in lignes.Select(l => (l.Article, l.Indice)).Distinct())
            {
                await using var rd = await lecture.Lire($"""
                    SELECT AARTIC, AINDIC, A7SENSE, A7RPSE, {Liste("A7LB", NatureEdition.Zones)}, {Liste("A7RP", NatureEdition.Zones)}
                    FROM {b}.SPF071 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?
                    """, societe, article, indice);
                if (await rd.ReadAsync(ct)) donneesArticles[(article, indice)] = Donnees(rd);
            }
            if (nature.SensEnroulement)
                await using (var rd = await lecture.Lire($"SELECT TRIM(RARG), TRIM(TLIBR), TRIM(TLIB1) FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'LS'", societe))
                    while (await rd.ReadAsync(ct)) sens[rd.Texte(0)] = $"{rd.Texte(1)} {rd.Texte(2)}".Trim();
        }
        return new ArticlesEditionLus(e, uneParPage, limiteP1, nature, lignes, donneesOf, donneesArticles, sens);
    }

    private static ZonesFabricationLues Donnees(DbDataReader rd) =>
        new([.. Enumerable.Range(4, NatureEdition.Zones).Select(rd.Texte)],
            [.. Enumerable.Range(4 + NatureEdition.Zones, NatureEdition.Zones).Select(i => rd.Texte(i) != "N")], rd.Texte(2), rd.Texte(3) != "N");

    // Textes de la ligne de commande (NEG100T) : 1re ligne NEG100 de l'article sur la commande
    private static async Task<IReadOnlyList<string>> TextesCommandeAsync(Lecture lecture, int societe, int commande, string cle, string article, string indice)
    {
        var colonnes = string.Join(", ", Enumerable.Range(1, 19).Select(i => i < 10 ? $"t.DNTXT{i}" : $"t.DNTX{i}"));
        await using var rd = await lecture.Lire($"""
            SELECT {colonnes} FROM {lecture.B}.NEG100 n JOIN {lecture.B}.NEG100T t ON t.RSOC = n.RSOC AND t.RDOSS = n.RDOSS AND t.DNDCLE = n.DNDCLE AND t.DNNLIG = n.DNNLIG
            WHERE n.RSOC = ? AND n.RDOSS = ? AND n.DNDCLE = ? AND n.DNART = ? AND n.DNIND = ?
            ORDER BY n.DNNLIG FETCH FIRST 1 ROW ONLY
            """, societe, commande, cle, article, indice);
        return await rd.ReadAsync(lecture.Ct) ? [.. Enumerable.Range(0, 19).Select(rd.Texte).Where(t => t != "")] : [];
    }

    // Livraisons de l'article sur la commande (NEG100) : date, ou « à la demande » (DNSTAT = 3, soldées ignorées) ; destinataire :
    // adresse de livraison n° DNLIGA du client de la commande (A500F ; DOS514P lit la commande AB001 avant), sinon celle de la ligne,
    // sinon le client de la commande
    private static async Task<IReadOnlyList<LivraisonEditee>> LivraisonsAsync(Lecture lecture, int societe, int commande, string cle, string article,
        string indice)
    {
        var b = lecture.B;
        var livraisons = new List<LivraisonEditee>();
        await using var rd = await lecture.Lire($"""
            SELECT n.DNDLIV, n.DNSTAT, n.DNSOLD, n.DNQTEC, n.DNQMAX, TRIM(n.DNAPPE), n.DNLIGA,
                   TRIM(n.DNRS), TRIM(n.DNPOST), TRIM(n.DNVILL), TRIM(ad.ALRS), TRIM(ad.ALPOST), TRIM(ad.ALVILL), ad.ALNLIG,
                   TRIM(k.CNOM), TRIM(k.CPOSTA), TRIM(k.CVILLE)
            FROM {b}.NEG100 n
            LEFT OUTER JOIN {b}.AB001 c ON c.RSOC = n.RSOC AND c.RDOSS = n.RDOSS AND c.CCDCLE = n.DNDCLE
            LEFT OUTER JOIN {b}.A500F ad ON ad.RSOC = n.RSOC AND ad.RGEN = c.RGEN AND ad.RCLI = c.RCLI AND ad.ALNLIG = n.DNLIGA AND n.DNLIGA <> 0
            LEFT OUTER JOIN {b}.AA0003 k ON k.RSOC = c.RSOC AND k.RGEN = c.RGEN AND k.RCLI = c.RCLI
            WHERE n.RSOC = ? AND n.RDOSS = ? AND n.DNDCLE = ? AND n.DNART = ? AND n.DNIND = ?
            ORDER BY n.DNNLIG
            """, societe, commande, cle, article, indice);
        while (await rd.ReadAsync(lecture.Ct))
        {
            var aLaDemande = rd.Texte(1) == "3";
            if (aLaDemande && rd.Texte(2) == "O") continue;
            var (rs, ville) = rd.Entier(6) != 0 && !rd.IsDBNull(13)          // adresse DNLIGA trouvée, sinon celle de la ligne
                ? (rd.Texte(10), $"{rd.Texte(11)} {rd.Texte(12)}".Trim())
                : (rd.Texte(7), $"{rd.Texte(8)} {rd.Texte(9)}".Trim());
            if (rs == "" && ville == "") (rs, ville) = (rd.Texte(14), $"{rd.Texte(15)} {rd.Texte(16)}".Trim());
            livraisons.Add(new LivraisonEditee(aLaDemande ? null : BaseDb2.DateAAAAMMJJ(rd.Entier(0)), aLaDemande, (long)rd.Nombre(3),
                (long)rd.Nombre(4), rd.Texte(5), rs, ville));
        }
        return livraisons;
    }

    // En-tête commun : AB001 (accès du représentant imposé), client AA0003 (forme juridique + nom), modification, MAD
    // Modèle imprimé si AA0007.SOP22 = N et CCMODL <> 0 (DOS514P) ; devis du dossier pour la dorure (DOSREPP)
    private static async Task<(EnteteEditionOf Entete, string Categorie, (int, int, int) Devis)?> EnteteAsync(Lecture lecture, int societe, int numero,
        string cle, int? representant)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using var rd = await lecture.Lire($"""
            SELECT a.RGEN, a.RCLI, TRIM(k.CFJ), TRIM(k.CNOM), TRIM(a.CCDES1), TRIM(a.CCDES2), a.CCMODC, TRIM(a.CCLMOD), a.CCAT,
                   a.CCDTLA, a.CCDTLM, a.CCDTLJ, a.CCMODL, TRIM(a.CCINDC), COALESCE(p.SOP22, ''), a.CCDEV, a.CCVERS, a.CCHYP
            FROM {lecture.B}.AB001 a LEFT OUTER JOIN {lecture.B}.AA0003 k ON k.RSOC = a.RSOC AND k.RGEN = a.RGEN AND k.RCLI = a.RCLI
            LEFT OUTER JOIN {lecture.B}.AA0007 p ON p.RSOC = a.RSOC
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, acces);
        if (!await rd.ReadAsync(lecture.Ct)) return null;
        var client = $"{rd.Texte(2)} {rd.Texte(3)}".Trim();
        var modele = rd.Texte(14) == "N" && rd.Entier(12) != 0 ? $"{rd.Entier(12)}{rd.Texte(13)}" : "";
        return (new EnteteEditionOf(numero, cle, rd.Entier(0), rd.Entier(1), client, rd.Texte(4), rd.Texte(5), rd.Texte(6) == "O" ? rd.Texte(7) : "",
            BaseDb2.Date(rd.Entier(9), rd.Entier(10), rd.Entier(11)), DateTime.Now, modele), rd.Texte(8), (rd.Entier(15), rd.Entier(16), rd.Entier(17)));
    }

    public async Task<ComplementRepartition?> ComplementRepartitionAsync(int societe, int numero, string cle, int? representant, int? etude,
        IEnumerable<int> matieres, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var lecture = new Lecture(cnx, b, ct);
        var entete = await EnteteAsync(lecture, societe, numero, cle, representant);
        if (entete is null) return null;
        var designation = etude is > 0 ? await lecture.Texte($"SELECT TRIM(ETDES1) FROM {b}.ETU010E WHERE RSOC = ? AND RETUDE = ?", societe, etude) ?? "" : "";
        var avecConditionnement = (await lecture.Texte($"SELECT PIGNOR FROM {b}.DOS005 WHERE RSOC = ?", societe) ?? "") != "O";

        // Dorure du devis (DOSREPP, KD6002) : lignes matière dont la rubrique est une dorure, quantité > 0
        var dorures = new List<(int Element, decimal Laize, string Reference, decimal Rouleaux, decimal M2, decimal Avance)>();
        var (devis, version, hypothese) = entete.Value.Devis;
        if (devis != 0)
            await using (var rd = await lecture.Lire($"""
                SELECT d.RELMT, d.DDRES2, TRIM(d.DDREF), d.DDRES4, d.DDRSQT, d.DDRES1
                FROM {b}.D60002 d JOIN {b}.E300F r ON r.RSOC = d.RSOC AND r.RTYPR = 'C' AND r.RRUB = d.DDRUBF
                WHERE d.RSOC = ? AND d.RCOUT = 'C' AND d.RDEV = ? AND d.RVERS = ? AND d.RHYPO = ? AND d.DDTYPL = 'M' AND d.DDRSQT > 0
                  AND 'D' IN (r.TRCRD1, r.TRCRD2, r.TRCRD3, r.TRCRD4, r.TRCRD5)
                ORDER BY d.RELMT, d.DDLIG
                """, societe, devis, version, hypothese))
                while (await rd.ReadAsync(ct)) dorures.Add((rd.Entier(0), rd.Nombre(1), rd.Texte(2), rd.Nombre(3), rd.Nombre(4), rd.Nombre(5)));
        static int Matiere(string reference) => int.TryParse(reference, out var m) ? m : 0;

        var noms = new Dictionary<int, (string Nom, decimal Hauteur)>();
        foreach (var lot in matieres.Concat(dorures.Select(d => Matiere(d.Reference))).Where(m => m is not (0 or RepartitionDossierService.MatiereIgnoree))
                     .Distinct().Chunk(200))
        {
            await using var rd = await lecture.Lire(
                $"SELECT RMATIE, TRIM(GNOM), GHAUT FROM {b}.C000F WHERE RSOC = ? AND RMATIE IN ({string.Join(", ", lot.Select(_ => "?"))})",
                [societe, .. lot.Cast<object?>()]);
            while (await rd.ReadAsync(ct)) noms[rd.Entier(0)] = (rd.Texte(1), rd.Nombre(2));
        }
        return new ComplementRepartition(entete.Value.Entete, designation, noms.ToDictionary(n => n.Key, n => n.Value.Nom), avecConditionnement,
            [.. dorures.Select(d =>
            {
                var m = Matiere(d.Reference);
                var (nom, hauteur) = noms.GetValueOrDefault(m, ("", 0m));
                return new DorureEditee(d.Element, d.Laize, m, nom, d.Rouleaux, d.M2, d.Avance,
                    EditionsDossierService.Bobines(d.M2, d.Laize, hauteur));
            })]);
    }

    private sealed class Lecture(OdbcConnection cnx, string b, CancellationToken ct)
    {
        public string B => b;
        public CancellationToken Ct => ct;
        public Task<DbDataReader> Lire(string sql, params object?[] valeurs) => Db2Production.Lire(cnx, null, sql, ct, valeurs);
        public async Task<string?> Texte(string sql, params object?[] valeurs)
        {
            await using var rd = await Lire(sql, valeurs);
            return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
        }
    }
}
