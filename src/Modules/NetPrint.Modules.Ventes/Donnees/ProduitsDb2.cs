using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Produits MOD010, libellés : clients AA0003, catégories AA0009, sous-catégories AE0003, sens d'enroulement AA00081 'LS',
// sortes AA00081 'SP' et sous-sortes AE0004 du 1ᵉʳ élément (MOD020), fabricants AI00F. Annexes MOD090E / MOD090D, MOD080,
// MOD060, SPF010, MODDOC. Requêtes de FEN_GestionProduits et FEN_SaisieProduit en SQL paramétré (le WinDev concaténait, A1).
// =====================================================================
internal sealed partial class ProduitsDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Mots de la désignation : « mot* » = commence par, sinon contient ; un mot réduit à des étoiles ne compte pas
    internal static IEnumerable<(string Mot, bool Debut)> MotsDesignation(string designation)
    {
        foreach (var brut in designation.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var mot = brut.TrimStart('*');
            var etoile = mot.IndexOf('*');
            var debut = etoile >= 0 && !brut.StartsWith('*');
            if (etoile >= 0) mot = mot[..etoile];
            if (mot != "") yield return (mot, debut);
        }
    }

    // % et _ saisis sont des caractères, pas des jokers (règle commune de la recherche des commandes)
    private static string Echapper(string texte) => RequeteListeCommandes.Echapper(texte);

    // « 210x297 », « 210x297x40 »
    internal static string Format(decimal largeur, decimal hauteur, decimal cote)
    {
        static string N(decimal x) => x.ToString("0.##");
        if (largeur == 0 && hauteur == 0) return "";
        return cote == 0 ? $"{N(largeur)}x{N(hauteur)}" : $"{N(largeur)}x{N(hauteur)}x{N(cote)}";
    }

    public async Task<ResultatRecherche<ProduitResume>> RechercherAsync(int societe, CriteresProduits c, int? impose, CancellationToken ct)
    {
        var b = Bib;
        var w = new List<string> { "A.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }
        string Article(string condition) => $"EXISTS (SELECT 1 FROM {b}.SPF010 S WHERE S.RSOC = A.RSOC AND S.AMODEL = A.RMODEL AND {condition})";
        string Element(string condition) => $"EXISTS (SELECT 1 FROM {b}.MOD020 E WHERE E.RSOC = A.RSOC AND E.RMODEL = A.RMODEL AND {condition})";

        if (c.Numero is > 0) Filtre("A.RMODEL = ?", c.Numero);
        if (c.CompteClient is > 0) Filtre("A.MGEN = ? AND A.MCLI = ?", c.CompteGeneral, c.CompteClient);
        else if (c.CompteGeneral is > 0) Filtre("A.MGEN = ?", c.CompteGeneral);
        foreach (var (mot, debut) in MotsDesignation(c.Designation))
        {
            // Une désignation commence par le mot, ou le contient
            var motif = (debut ? "" : "%") + Echapper(mot) + "%";
            Filtre("(UPPER(A.MDES1) LIKE ? ESCAPE '\\' OR UPPER(A.MDES2) LIKE ? ESCAPE '\\')", motif, motif);
        }
        if (c.ReferenceImprimee != "")
        {
            // « *texte » : contient ; une étoile de fin (« texte* ») vaut « commence par »
            var contient = c.ReferenceImprimee.StartsWith('*');
            Filtre(Article("UPPER(S.ARFIMP) LIKE ? ESCAPE '\\'"), (contient ? "%" : "") + Echapper(c.ReferenceImprimee.Trim('*')) + "%");
        }
        if (c.Article != "") Filtre(Article("S.AARTIC = ?"), c.Article);
        if (c.ReferenceColorimetrie != "") Filtre(Article("UPPER(S.ARFCOL) = ?"), c.ReferenceColorimetrie.ToUpperInvariant());
        if (c.Categorie != "") Filtre("A.MCAT = ?", c.Categorie);
        if (c.SousCategorie != "") Filtre("A.MSCAT = ?", c.SousCategorie);
        if (c.LargeurFini is > 0) Filtre("A.MLRFF = ?", c.LargeurFini);
        if (c.HauteurFini is > 0) Filtre("A.MHAFF = ?", c.HauteurFini);
        if (c.LargeurOuvert is > 0) Filtre("A.MLRFA = ?", c.LargeurOuvert);
        if (c.HauteurOuvert is > 0) Filtre("A.MHAFA = ?", c.HauteurOuvert);
        if (c.Fabricant != "") Filtre("A.MINIT = ?", c.Fabricant);
        // Papier et outils : 1ᵉʳ élément pour la sorte (comme le WinDev), tout élément pour l'outil
        if (c.Sorte != "") Filtre(Element("E.M2LIG = 1 AND E.M2SORT = ?"), c.Sorte);
        if (c.SousSorte != "") Filtre(Element("E.M2LIG = 1 AND E.M2SSOR = ?"), c.SousSorte);
        if (c.Outil is > 0) Filtre(Element("(E.M2NOUT = ? OR E.M2NOU1 = ? OR E.M2NOU2 = ?)"), c.Outil, c.Outil, c.Outil);
        if (!c.AvecClotures) w.Add("A.MTAG <> '*'");
        // Produits des clients du représentant imposé, et produits sans client (visibles de tous, comme leur fiche)
        if (impose is { } r)
            Filtre($"(A.MCLI = 0 OR EXISTS (SELECT 1 FROM {b}.AA0003 P WHERE P.RSOC = A.RSOC AND P.RGEN = A.MGEN AND P.RCLI = A.MCLI AND P.CREPRE = ?))", r);

        var liste = new List<ProduitResume>();
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.RMODEL, A.RINDIC, A.MGEN, A.MCLI, COALESCE(K.CNOM, ''), A.MLRFF, A.MHAFF, A.M3CFF, A.MLRFA, A.MHAFA, A.MDES1,
                   A.MCAT, COALESCE((SELECT MAX(C.TLIB1) FROM {b}.AA0009 C WHERE C.RSOC = A.RSOC AND C.RCAT = A.MCAT), ''),
                   A.MSCAT, COALESCE((SELECT MAX(D.TLIB1) FROM {b}.AE0003 D WHERE D.RSOC = A.RSOC AND D.RCAT = A.MCAT AND D.RSCAT = A.MSCAT), ''),
                   A.MINIT,
                   COALESCE((SELECT MAX(G.TLIB1) FROM {b}.MOD020 E JOIN {b}.AA00081 G ON G.RSOC = E.RSOC AND G.RTABLE = 'SP' AND G.RARG = E.M2SORT
                             WHERE E.RSOC = A.RSOC AND E.RMODEL = A.RMODEL AND E.M2LIG = 1), ''),
                   (SELECT COUNT(*) FROM {b}.MODDOC M WHERE M.RSOC = A.RSOC AND M.RMODEL = A.RMODEL), A.MTAG
            FROM {b}.MOD010 A LEFT OUTER JOIN {b}.AA0003 K ON K.RSOC = A.RSOC AND K.RGEN = A.MGEN AND K.RCLI = A.MCLI
            WHERE {string.Join(" AND ", w)}
            ORDER BY A.RMODEL FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY
            """, [.. v]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add(new(rd.Entier(0), rd.Texte(1), Client(rd, 2), Format(rd.Nombre(5), rd.Nombre(6), rd.Nombre(7)), Format(rd.Nombre(8), rd.Nombre(9), 0),
                rd.Texte(10), Code(rd.Texte(11), rd.Texte(12)), Code(rd.Texte(13), rd.Texte(14)), rd.Texte(15), rd.Texte(16), rd.Entier(17),
                rd.Texte(18) == "*"));
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    private static CodeTiers Client(DbDataReader rd, int i) =>
        rd.Entier(i + 1) == 0 ? CodeTiers.Vide : new($"{rd.Entier(i)} {rd.Entier(i + 1)}", rd.Texte(i + 2));
    private static CodeTiers Code(string code, string libelle) => code == "" ? CodeTiers.Vide : new(code, libelle);

    public async Task<FicheProduit?> LireAsync(int societe, int numero, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.RMODEL, A.RINDIC, A.MGEN, A.MCLI, COALESCE(K.CNOM, ''),
                   A.MCAT, COALESCE((SELECT MAX(C.TLIB1) FROM {b}.AA0009 C WHERE C.RSOC = A.RSOC AND C.RCAT = A.MCAT), ''),
                   A.MSCAT, COALESCE((SELECT MAX(D.TLIB1) FROM {b}.AE0003 D WHERE D.RSOC = A.RSOC AND D.RCAT = A.MCAT AND D.RSCAT = A.MSCAT), ''),
                   A.MDES1, A.MDES2, A.MDATA, A.MDATM, A.MDATJ, A.MLRFF, A.MHAFF, A.M3CFF, A.MLRFA, A.MHAFA, A.MCODHT, A.MNCAH, A.MNEXL,
                   A.MCAGL, A.MCAGD, A.MCADL, A.MCADD,
                   A.MSENS, COALESCE((SELECT MAX(S.TLIB1) FROM {b}.AA00081 S WHERE S.RSOC = A.RSOC AND S.RTABLE = 'LS' AND S.RARG = A.MSENS), ''),
                   A.MDEV, A.MVERS, A.MHYP, A.MNSPEC, A.MDESPE, A.MDVSPE, A.MCSPEC, A.MMODLE,
                   A.MINIT, COALESCE((SELECT MAX(I.ACNOM) FROM {b}.AI00F I WHERE I.ACINI = A.MINIT AND A.MINIT <> ''), ''), A.MPROF,
                   (SELECT COUNT(*) FROM {b}.EVE100 E WHERE E.RSOC = A.RSOC AND E.EVMOD = A.RMODEL AND E.EVART = '' AND E.EVCDC = 0
                    AND E.EVDOSS = 0 AND E.EVCDS = 0 AND E.EVCDPA = 0 AND E.EVCDMA = 0), A.MTAG
            FROM {b}.MOD010 A LEFT OUTER JOIN {b}.AA0003 K ON K.RSOC = A.RSOC AND K.RGEN = A.MGEN AND K.RCLI = A.MCLI
            WHERE A.RSOC = ? AND A.RMODEL = ?
            """, [societe, numero]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        // Bandes Caroll : largeur et détachable (O/N) à gauche et à droite
        string Bande(string cote, int largeur, string detachable) => largeur == 0 ? "" : $"{cote} {largeur}{(detachable == "O" ? " détachable" : "")}";
        var bandes = string.Join(", ", new[] { Bande("gauche", rd.Entier(22), rd.Texte(23)), Bande("droite", rd.Entier(24), rd.Texte(25)) }.Where(x => x != ""));
        return new(rd.Entier(0), rd.Texte(1), Client(rd, 2), Code(rd.Texte(5), rd.Texte(6)), Code(rd.Texte(7), rd.Texte(8)), rd.Texte(9), rd.Texte(10),
            BaseDb2.Date(rd.Entier(11), rd.Entier(12), rd.Entier(13)), Format(rd.Nombre(14), rd.Nombre(15), rd.Nombre(16)),
            Format(rd.Nombre(17), rd.Nombre(18), 0), rd.Texte(19) switch { "P" => "pouces", "M" => "mm", var x => x }, rd.Entier(20), rd.Entier(21),
            bandes, Code(rd.Texte(26), rd.Texte(27)), rd.Entier(28), rd.Entier(29), rd.Entier(30), rd.Texte(31),
            BaseDb2.DateAAAAMMJJ(rd.Entier(32)), BaseDb2.DateAAAAMMJJ(rd.Entier(33)), rd.Texte(34), rd.Texte(35),
            Code(rd.Texte(36), rd.Texte(37)), rd.Texte(38), rd.Entier(39), rd.Texte(40) == "*");
    }

    // impose : représentant imposé ; seuls les tarifs de ses clients (et les tarifs généraux) sont lus
    public async Task<AnnexesProduit> LireAnnexesAsync(int societe, int numero, int? impose, CancellationToken ct)
    {
        var b = Bib;
        var max = LimitesRecherche.Maximum;
        await using var cnx = await OuvrirAsync(ct);
        var tronque = false;
        async Task<List<T>> Lire<T>(string sql, Func<DbDataReader, T> ligne, params object?[] valeurs)
        {
            await using var cmd = Commande(cnx, $"{sql} FETCH FIRST {max + 1} ROWS ONLY", valeurs);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            if (liste.Count <= max) return liste;
            tronque = true;
            return liste[..max];
        }
        var perimetre = impose is null ? "" :
            $" AND (X.CCLI = 0 OR EXISTS (SELECT 1 FROM {b}.AA0003 P WHERE P.RSOC = X.RSOC AND P.RGEN = X.CGEN AND P.RCLI = X.CCLI AND P.CREPRE = ?))";
        object?[] cle = impose is null ? [societe, numero] : [societe, numero, impose.Value];

        var tranches = (await Lire($"""
            SELECT X.CGEN, X.CCLI, X.CDATEA, X.CQTMN, X.CQTMX, X.CPRXVT, X.CPRXRV, X.CUNITE, X.CDEVIS, X.CVERS, X.CHYPO FROM {b}.MOD090D X
            WHERE X.RSOC = ? AND X.CMOD = ?{perimetre} ORDER BY X.CDATEA DESC, X.CGEN, X.CCLI, X.CQTMN
            """, rd => (Cle: (rd.Entier(0), rd.Entier(1), rd.Entier(2)), Tranche: new TrancheTarif(rd.Entier(3), rd.Entier(4), rd.Nombre(5), rd.Nombre(6),
                rd.Texte(7), rd.Entier(8) == 0 ? "" : $"{rd.Entier(8):00000} v{rd.Entier(9)} h{rd.Entier(10)}")), cle))
            .ToLookup(t => t.Cle, t => t.Tranche);
        var tarifs = (await Lire($"""
            SELECT X.CGEN, X.CCLI, COALESCE((SELECT MAX(K.CNOM) FROM {b}.AA0003 K WHERE K.RSOC = X.RSOC AND K.RGEN = X.CGEN AND K.RCLI = X.CCLI), ''),
                   X.CDATEA, X.CCOMM, X.CPRORAT
            FROM {b}.MOD090E X WHERE X.RSOC = ? AND X.CMOD = ?{perimetre} ORDER BY X.CDATEA DESC, X.CGEN, X.CCLI
            """, rd => new TarifProduit(new(rd.Entier(0), rd.Entier(1), rd.Entier(3)), Client(rd, 0), BaseDb2.DateAAAAMMJJ(rd.Entier(3)), rd.Texte(4), rd.Texte(5) == "O",
                [.. tranches[(rd.Entier(0), rd.Entier(1), rd.Entier(3))]]), cle));

        var prixDevis = await Lire($"""
            SELECT M8NLIG, M8DATE, M8DEV, M8VERS, M8HYPO, M8QTE, M8NBRF, M8PRIX, M8UV, M8OBS1, M8OBS2 FROM {b}.MOD080
            WHERE RSOC = ? AND RMODEL = ? ORDER BY M8DATE DESC, M8NLIG DESC
            """, rd => new PrixDevisProduit(rd.Entier(0), BaseDb2.DateAAAAMMJJ(rd.Entier(1)), rd.Entier(1) == 99999999,
                rd.Entier(2) == 0 ? "" : $"{rd.Entier(2):00000} v{rd.Entier(3)} h{rd.Entier(4)}", (long)rd.Nombre(5), rd.Entier(6), rd.Nombre(7), rd.Texte(8),
                string.Join("\n", new[] { rd.Texte(9), rd.Texte(10) }.Where(x => x != ""))), societe, numero);

        var indices = await Lire($"""
            SELECT RINDIC, M6DATE, M6OBS1, M6OBS2, M6OBS3, M6OBS4, M6OBS5 FROM {b}.MOD060 WHERE RSOC = ? AND RMODEL = ? ORDER BY M6DATE DESC, RINDIC DESC
            """, rd => new IndiceProduit(rd.Texte(0), BaseDb2.DateAAAAMMJJ(rd.Entier(1)),
                string.Join("\n", Enumerable.Range(2, 5).Select(rd.Texte).Where(x => x != ""))), societe, numero);

        var articles = await Lire($"""
            SELECT AARTIC, AINDIC, ADES, ARFIMP, AREMPL FROM {b}.SPF010 WHERE RSOC = ? AND AMODEL = ? ORDER BY AARTIC, AINDIC
            """, rd => new ArticleProduit(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), NetPrint.Noyau.Articles.LibellesArticle.Statut(rd.Texte(4))),
            societe, numero);

        var documents = await Lire($"""
            SELECT ID, PDDNOM, PDDATE FROM {b}.MODDOC WHERE RSOC = ? AND RMODEL = ? ORDER BY PDDATE DESC, ID DESC
            """, rd => new DocumentArticle(rd.Entier(0), rd.Texte(1), rd.IsDBNull(2) ? null : Convert.ToDateTime(rd.GetValue(2))), societe, numero);

        return new(tarifs, prixDevis, indices, articles, documents, tronque);
    }

    // Client du produit (pour le contrôle d'accès) ; null si le produit n'existe pas
    public async Task<CodeTiers?> LireClientAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT MGEN, MCLI FROM {Bib}.MOD010 WHERE RSOC = ? AND RMODEL = ?", [societe, numero]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return rd.Entier(1) == 0 ? CodeTiers.Vide : new CodeTiers($"{rd.Entier(0)} {rd.Entier(1)}", "");
    }

    public async Task<(int Produit, string Nom, byte[] Contenu)?> LireDocumentAsync(int societe, int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT RMODEL, PDDNOM, PDFILE FROM {Bib}.MODDOC WHERE RSOC = ? AND ID = ?", [societe, id]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return (rd.Entier(0), rd.Texte(1), rd.IsDBNull(2) ? [] : (byte[])rd.GetValue(2));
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
