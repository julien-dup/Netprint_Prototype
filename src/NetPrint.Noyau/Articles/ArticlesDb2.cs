using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Articles;

// Articles SPF010, libellés : familles AA0009, sous-familles AE0003, unités AA00083 'UV', codes stat AA00081 A1 à A3, clients
// AA0003, produits MOD010, normes NOR010F, fabricants AI00F, process PRC100, matières C000F. Requêtes paramétrées (le WinDev
// concaténait les critères, A5).
internal sealed partial class ArticlesDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Descriptions : 19 lignes commerciales (ADESC1 à ADESC9, ADES10 à ADES19) et 19 techniques (ADET01 à ADET19)
    internal static readonly string[] ColonnesCommerciales =
        [.. Enumerable.Range(1, 9).Select(i => $"ADESC{i}"), .. Enumerable.Range(10, 10).Select(i => $"ADES{i}")];
    internal static readonly string[] ColonnesTechniques = [.. Enumerable.Range(1, 19).Select(i => $"ADET{i:00}")];
    private static readonly string[] ZonesTexte = ["ADES", .. ColonnesCommerciales, .. ColonnesTechniques];

    // Mots de la désignation : « mot* » = commence par (le texte après l'étoile est ignoré, comme le WinDev), « *mot » = contient ;
    // un mot réduit à des étoiles ne compte pas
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

    public async Task<ResultatRecherche<ArticleResume>> RechercherAsync(int societe, CriteresRechercheArticles c, CancellationToken ct)
    {
        var b = Bib;
        var w = new List<string> { "A.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }
        // Début du code, ou « *texte » : contient
        void Code(string colonne, string saisie)
        {
            if (saisie == "") return;
            var contient = saisie.StartsWith('*');
            var texte = Echapper(contient ? saisie[1..] : saisie);
            Filtre($"UPPER(A.{colonne}) LIKE ? ESCAPE '\\'", (contient ? "%" : "") + texte + "%");
        }

        Code("AARTIC", c.Article);
        Code("ARFIMP", c.ReferenceImprimee);
        // Chaque mot dans la désignation ou les descriptions (R1), cherché dans une seule expression : les zones mises bout à
        // bout, chacune précédée de « | » ; « mot* » : une zone commence par le mot (« %|MOT% »), sinon le mot est contenu
        var texteArticle = "UPPER(" + string.Join(" || ", ZonesTexte.Select(z => $"'|' || RTRIM(A.{z})")) + ")";
        foreach (var (mot, debut) in MotsDesignation(c.Designation))
            Filtre($"{texteArticle} LIKE ? ESCAPE '\\'", (debut ? "%|" : "%") + Echapper(mot) + "%");
        if (c.CompteClient is > 0) Filtre("A.AGEN = ? AND A.ACLI = ?", c.CompteGeneral, c.CompteClient);
        if (c.Famille != "") Filtre("A.AFAM = ?", c.Famille);
        if (c.SousFamille != "") Filtre("A.ASFAM = ?", c.SousFamille);
        if (c.CodeStat1 != "") Filtre("UPPER(A.ASTA1) = ?", c.CodeStat1);
        if (c.CodeStat2 != "") Filtre("UPPER(A.ASTA2) = ?", c.CodeStat2);
        if (c.CodeStat3 != "") Filtre("UPPER(A.ASTA3) = ?", c.CodeStat3);
        if (c.LargeurFini is > 0) Filtre("A.ALRFF = ?", c.LargeurFini);
        if (c.HauteurFini is > 0) Filtre("A.AHAFF = ?", c.HauteurFini);
        if (c.TroisiemeCote is > 0) Filtre("A.A3COTE = ?", c.TroisiemeCote);
        if (c.LargeurOuvert is > 0) Filtre("A.ALRFO2 = ?", c.LargeurOuvert);
        if (c.HauteurOuvert is > 0) Filtre("A.AHAFO2 = ?", c.HauteurOuvert);
        if (c.Produit is > 0) Filtre("A.AMODEL = ?", c.Produit);
        if (c.Ean != "") Filtre("A.AEAN LIKE ? ESCAPE '\\'", Echapper(c.Ean) + "%");
        if (c.NumeroBox != "") Filtre("A.ANBOX = ?", c.NumeroBox);
        if (c.Marche != "") Filtre("A.ANOMARC = ?", c.Marche);
        if (c.Norme != "") Filtre("A.ACNORM = ?", c.Norme);
        for (var i = 0; i < c.Classements.Length && i < 5; i++)
            if (c.Classements[i] != "") Filtre($"UPPER(A.AFORM{i + 1}) = ?", c.Classements[i]);
        if (c.Approvisionneur != "") Filtre("A.AINIAP = ?", c.Approvisionneur);
        if (c.Type != TypeArticle.Tous) Filtre("A.ATYPEA = ?", ((int)c.Type).ToString());
        if (c.CodeOnglet != "") Filtre("A.ARFONG = ?", c.CodeOnglet);
        if (c.Fabricant != "") Filtre("A.AINIT = ?", c.Fabricant);
        if (c.Process is > 0) Filtre("A.APROC = ?", c.Process);
        // Article d'une commande (NEG100) ou d'un OF (AB0020) ; la clé est facultative
        if (c.Commande is > 0)
            Filtre($"EXISTS (SELECT 1 FROM {b}.NEG100 N WHERE N.RSOC = A.RSOC AND N.RDOSS = ?{(c.CleCommande != "" ? " AND N.DNDCLE = ?" : "")} AND N.DNART = A.AARTIC AND N.DNIND = A.AINDIC)",
                c.CleCommande != "" ? [c.Commande, c.CleCommande] : [c.Commande]);
        if (c.Of is > 0)
            Filtre($"EXISTS (SELECT 1 FROM {b}.AB0020 L WHERE L.RSOC = A.RSOC AND L.RDOSS = ?{(c.CleOf != "" ? " AND L.LADCLE = ?" : "")} AND L.LAART = A.AARTIC AND L.LAIND = A.AINDIC)",
                c.CleOf != "" ? [c.Of, c.CleOf] : [c.Of]);
        // Ni commande ni OF créé après la date
        if (c.SansCommandeNiOfDepuis is { } depuis)
        {
            var d = BaseDb2.AAAAMMJJ(depuis);
            Filtre($"""
                NOT EXISTS (SELECT 1 FROM {b}.NEG100 N JOIN {b}.AB001 D ON D.RSOC = N.RSOC AND D.RDOSS = N.RDOSS AND D.CCDCLE = N.DNDCLE
                            WHERE N.RSOC = A.RSOC AND N.DNART = A.AARTIC AND N.DNIND = A.AINDIC AND D.CCDATA * 10000 + D.CCDATM * 100 + D.CCDATJ > ?)
                AND NOT EXISTS (SELECT 1 FROM {b}.AB0020 L JOIN {b}.AB001 D ON D.RSOC = L.RSOC AND D.RDOSS = L.RDOSS AND D.CCDCLE = L.LADCLE
                            WHERE L.RSOC = A.RSOC AND L.LAART = A.AARTIC AND L.LAIND = A.AINDIC AND D.CCDATA * 10000 + D.CCDATM * 100 + D.CCDATJ > ?)
                """, d, d);
        }
        if (!c.AvecNonGeres) w.Add("A.ASTK = 'O'");
        // Actif = ni remplacé ni clôturé (blanc compris), comme la saisie de commande
        var exclus = new List<string>();
        if (!c.AvecRemplaces) exclus.Add("'O'");
        if (!c.AvecClotures) exclus.Add("'C'");
        if (exclus.Count > 0) w.Add($"A.AREMPL NOT IN ({string.Join(", ", exclus)})");

        var liste = new List<ArticleResume>();
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.AARTIC, A.AINDIC, A.ARFIMP, A.ADES, A.AGEN, A.ACLI, COALESCE(C.CMODIR, '') AS CMODIR, A.AFAM, A.ASFAM,
                   A.ALRFF, A.AHAFF, A.A3COTE, A.ALRFO2, A.AHAFO2, A.AUNITE, A.APVENT, A.ATYPEA, A.AREMPL, A.AMODEL, A.ASTK
            FROM {b}.SPF010 A LEFT OUTER JOIN {b}.AA0003 C ON C.RSOC = A.RSOC AND C.RGEN = A.AGEN AND C.RCLI = A.ACLI
            WHERE {string.Join(" AND ", w)}
            ORDER BY A.AARTIC, A.AINDIC FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY
            """, [.. v]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var col = Colonnes(rd);
        while (await rd.ReadAsync(ct))
        {
            string T(string n) => rd.Texte(col[n]);
            decimal N(string n) => rd.Nombre(col[n]);
            int E(string n) => rd.Entier(col[n]);
            liste.Add(new(T("AARTIC"), T("AINDIC"), T("ARFIMP"), T("ADES"),
                E("ACLI") == 0 ? CodeTiers.Vide : new($"{E("AGEN")} {E("ACLI")}", T("CMODIR")), T("AFAM"), T("ASFAM"),
                Format(N("ALRFF"), N("AHAFF"), N("A3COTE")), Format(N("ALRFO2"), N("AHAFO2"), 0), T("AUNITE"), N("APVENT"),
                LibellesArticle.Type(T("ATYPEA")), LibellesArticle.Statut(T("AREMPL")), E("AMODEL"), T("ASTK") == "O"));
        }
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    // « 210x297 », « 210x297x40 » ; vide sans largeur ni hauteur
    internal static string Format(decimal largeur, decimal hauteur, decimal cote)
    {
        static string N(decimal x) => x.ToString("0.##");
        if (largeur == 0 && hauteur == 0) return "";
        return string.Join("x", new[] { largeur, hauteur, cote }.Where((x, i) => i < 2 || x != 0).Select(N));
    }

    // % et _ saisis sont des caractères, pas des jokers
    internal static string Echapper(string texte) => texte.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<FicheArticle?> LireAsync(int societe, string article, string indice, CancellationToken ct)
    {
        var b = Bib;
        string Table(string table, string arg) =>
            $"COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = A.RSOC AND T.RTABLE = '{table}' AND T.RARG = A.{arg}), '')";
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.*,
                   COALESCE((SELECT MAX(C.CNOM) FROM {b}.AA0003 C WHERE C.RSOC = A.RSOC AND C.RGEN = A.AGEN AND C.RCLI = A.ACLI), '') AS L_CLIENT,
                   COALESCE((SELECT MAX(M.MDES1) FROM {b}.MOD010 M WHERE M.RSOC = A.RSOC AND M.RMODEL = A.AMODEL), '') AS L_PRODUIT,
                   COALESCE((SELECT MAX(F.TLIB1) FROM {b}.AA0009 F WHERE F.RSOC = A.RSOC AND F.RCAT = A.AFAM), '') AS L_FAMILLE,
                   COALESCE((SELECT MAX(S.TLIB1) FROM {b}.AE0003 S WHERE S.RSOC = A.RSOC AND S.RCAT = A.AFAM AND S.RSCAT = A.ASFAM), '') AS L_SFAMILLE,
                   COALESCE((SELECT MAX(U.TLIB1) FROM {b}.AA00083 U WHERE U.RSOC = A.RSOC AND U.RTABLE = 'UV' AND U.RARG = A.AUNITE), '') AS L_UNITE,
                   {Table("A1", "ASTA1")} AS L_STAT1, {Table("A2", "ASTA2")} AS L_STAT2, {Table("A3", "ASTA3")} AS L_STAT3,
                   COALESCE((SELECT MAX(N.NODES) FROM {b}.NOR010F N WHERE N.RSOC = A.RSOC AND N.NOCOD = A.ACNORM), '') AS L_NORME,
                   COALESCE((SELECT MAX(I.ACNOM) FROM {b}.AI00F I WHERE I.ACINI = A.AINIT AND A.AINIT <> ''), '') AS L_FABRICANT,
                   COALESCE((SELECT MAX(P.PRDES1) FROM {b}.PRC100 P WHERE P.RSOC = A.RSOC AND P.RPROCESS = A.APROC AND A.APROC <> 0), '') AS L_PROCESS,
                   COALESCE((SELECT MAX(G.GNOM) FROM {b}.C000F G WHERE G.RSOC = A.RSOC AND G.RMATIE = A.AMATUC AND A.AMATUC <> 0), '') AS L_MATUC,
                   COALESCE((SELECT MAX(G.GNOM) FROM {b}.C000F G WHERE G.RSOC = A.RSOC AND G.RMATIE = A.AMATPA AND A.AMATPA <> 0), '') AS L_MATPA,
                   COALESCE((SELECT MAX(X.ADES) FROM {b}.SPF010 X WHERE X.RSOC = A.RSOC AND X.AARTIC = A.AANCART AND X.AINDIC = A.AANCIND
                             AND A.AANCART <> ''), '') AS L_ANCIEN,
                   (SELECT COUNT(*) FROM {b}.EVE100 E WHERE E.RSOC = A.RSOC AND E.EVART = A.AARTIC AND E.EVIND = A.AINDIC AND E.EVMOD = 0
                    AND E.EVCDC = 0 AND E.EVDOSS = 0 AND E.EVCDS = 0 AND E.EVCDPA = 0 AND E.EVCDMA = 0) AS NBEVT,
                   (SELECT COUNT(*) FROM {b}.SPF018 F WHERE F.RSOC = A.RSOC AND F.AARTIC = A.AARTIC AND F.AINDIC = A.AINDIC) AS NBDOC
            FROM {b}.SPF010 A WHERE A.RSOC = ? AND A.AARTIC = ? AND A.AINDIC = ?
            """, [societe, article, indice]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        var col = Colonnes(rd);
        string T(string n) => rd.Texte(col[n]);
        decimal N(string n) => rd.Nombre(col[n]);
        int E(string n) => rd.Entier(col[n]);
        CodeTiers Code(string n, string libelle) => T(n) == "" ? CodeTiers.Vide : new(T(n), T(libelle));
        CodeTiers Numero(string n, string libelle) => E(n) == 0 ? CodeTiers.Vide : new(E(n).ToString(), T(libelle));
        IReadOnlyList<string> Lignes(IEnumerable<string> colonnes) => TexteSansFin([.. colonnes.Select(T)]);

        return new FicheArticle(
            T("AARTIC"), T("AINDIC"), LibellesArticle.Type(T("ATYPEA")), LibellesArticle.Statut(T("AREMPL")), T("ADES"), T("ARFIMP"),
            T("ARFCOL"), E("ACLI") == 0 ? CodeTiers.Vide : new($"{E("AGEN")} {E("ACLI")}", T("L_CLIENT")), Numero("AMODEL", "L_PRODUIT"),
            Code("AFAM", "L_FAMILLE"), Code("ASFAM", "L_SFAMILLE"), Code("AUNITE", "L_UNITE"), LibellesArticle.TypeFacturation(T("ATYFAC")),
            N("APVENT"), N("APRVT"), BaseDb2.Date(E("ADPRAA"), E("ADPRMM"), E("ADPRJJ")), N("APRCES"), E("ACPACH"), E("ACPVTE"),
            Code("ASTA1", "L_STAT1"), Code("ASTA2", "L_STAT2"), Code("ASTA3", "L_STAT3"),
            [.. Enumerable.Range(1, 5).Select(i => T($"AFORM{i}")).Where(x => x != "")], Code("ACNORM", "L_NORME"), T("AEAN"), T("AAUTCA"),
            T("AHSCODE"), T("ANBOX"), T("ANOMARC"), Code("AINIT", "L_FABRICANT"), Numero("APROC", "L_PROCESS"), E("AFORMULE"),
            Format(N("ALRFF"), N("AHAFF"), N("A3COTE")), Format(N("ALRFO2"), N("AHAFO2"), 0), LibellesArticle.UniteFormat(T("ACODHT")),
            Lignes(ColonnesCommerciales), Lignes(ColonnesTechniques),
            LibellesArticle.TypeEmballage(T("ATYEMB")), E("AEMBP"), E("ANCAR"), E("ANPAL"), N("APDSU"), N("APDSEX"),
            T("AFRACC") == "O", T("AFRACL") == "O", LibellesArticle.GestionUnite(T("AGESTU")), Numero("AMATUC", "L_MATUC"),
            Numero("AMATPA", "L_MATPA"), TexteSansFin([T("AREMCON1"), T("AREMCON2")]),
            T("ASTK") == "O", E("AQTREA"), E("AAPPRO"), E("AMINIL"), T("AINIAP"), T("ACEMPL"), T("ARFONG"), T("ARFCLA"), T("ALBCLA"),
            BaseDb2.DateAAAAMMJJ(E("ADTCDE")), BaseDb2.DateAAAAMMJJ(E("ADTFAB")), E("ADRDOS") == 0 ? "" : $"{E("ADRDOS"):00000}/{T("ADRCLE")}",
            T("AANCART") == "" ? CodeTiers.Vide : new($"{T("AANCART")} {T("AANCIND")}".Trim(), T("L_ANCIEN")), E("ADEV"),
            E("NBEVT"), E("NBDOC"), T("AREMPL") == "C");
    }

    // Lignes sans les lignes vides de la fin
    internal static IReadOnlyList<string> TexteSansFin(List<string> lignes)
    {
        var n = lignes.Count;
        while (n > 0 && lignes[n - 1] == "") n--;
        return lignes[..n];
    }

    // Position de chaque colonne par nom (lecture sans dépendre de l'ordre du SELECT)
    private static Dictionary<string, int> Colonnes(DbDataReader rd) =>
        Enumerable.Range(0, rd.FieldCount).ToDictionary(rd.GetName, i => i, StringComparer.OrdinalIgnoreCase);

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, object?[] valeurs) => Commande(cnx, null, sql, valeurs);

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
