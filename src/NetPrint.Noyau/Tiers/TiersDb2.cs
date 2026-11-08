using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Tiers;

// Clients AA0003, prospects AX00F, libellés AA00081 (PY pays, DP département, RG règlement, NA nature, C1 à C3 codes
// statistiques), représentants B000F. Requêtes paramétrées (le WinDev concaténait les critères).
internal sealed class TiersDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<int?> RepresentantImposeAsync(int societe, string profil, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await RepresentantImposeAsync(cnx, societe, profil, ct);
    }

    private async Task<int?> RepresentantImposeAsync(OdbcConnection cnx, int societe, string profil, CancellationToken ct)
    {
        await using var cmd = Commande(cnx,
            $"SELECT RREPR, ILIMIT FROM {Bib}.B000F WHERE RSOC = ? AND IPROF = ? AND ITAG <> '*' FETCH FIRST 1 ROW ONLY",
            societe, profil.ToUpperInvariant());
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        return rd.Texte(1) == "O" ? rd.Entier(0) : null;
    }

    // Représentant imposé et représentant du tiers (AA0003.CREPRE ou AX00F.DREPR) lus sur une seule connexion
    public async Task<bool> EstAccessibleAsync(int societe, string profil, CleTiers cle, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        var impose = await RepresentantImposeAsync(cnx, societe, profil, ct);
        await using var lecture = cle.EstProspect
            ? Commande(cnx, $"SELECT DREPR FROM {Bib}.AX00F WHERE RSOC = ? AND RPROSP = ?", societe, cle.Prospect)
            : Commande(cnx, $"SELECT CREPRE FROM {Bib}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, cle.CompteGeneral, cle.CompteClient);
        await using var tiers = await lecture.ExecuteReaderAsync(ct);
        return await tiers.ReadAsync(ct) && PerimetreRepresentant.Accessible(tiers.Entier(0), impose);
    }

    public async Task<ResultatRecherche<TiersResume>> RechercherAsync(int societe, CriteresTiers c, CancellationToken ct)
    {
        var b = Bib;
        var requetes = new List<(string Sql, List<object?> Valeurs)>();
        if (c.Types != TypesTiers.Prospects) requetes.Add(Clients(b, societe, c));
        // Prospects : pas de compte général, codes statistiques, SIREN, type de commande ni qualité
        if (c.Types != TypesTiers.Clients && !TiersService.CritereClientSeul(c)) requetes.Add(Prospects(b, societe, c));

        var liste = new List<TiersResume>();
        await using var cnx = await OuvrirAsync(ct);
        foreach (var (sql, valeurs) in requetes)
        {
            await using var cmd = Commande(cnx, $"{sql} ORDER BY 4 FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY", [.. valeurs]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
                liste.Add(new(rd.Texte(0) == "P", rd.Entier(1), rd.Entier(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
                    rd.Texte(7), rd.Texte(8), rd.Entier(9), rd.Texte(10), rd.Entier(11) == 1, rd.Texte(12)));
        }
        var tronque = liste.Count > LimitesRecherche.Maximum;
        return new(tronque ? liste[..LimitesRecherche.Maximum] : liste, tronque);
    }

    private static (string, List<object?>) Clients(string b, int societe, CriteresTiers c)
    {
        var w = new List<string> { "A.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }

        Mots(c.Texte, ["A.CNOM", "A.CMODIR", "A.CVILLE", "A.CTELEP", "A.CPOSTA"], Filtre);
        if (c.CompteGeneral is > 0) Filtre("A.RGEN = ?", c.CompteGeneral);
        if (c.Representant is > 0) Filtre("A.CREPRE = ?", c.Representant);
        if (c.CodeStat1 != "") Filtre("UPPER(A.CSTAT1) = ?", c.CodeStat1);
        if (c.CodeStat2 != "") Filtre("UPPER(A.CSTAT2) = ?", c.CodeStat2);
        if (c.CodeStat3 != "") Filtre("UPPER(A.CSTAT3) = ?", c.CodeStat3);
        if (c.Nature != "") Filtre("A.CNATCL = ?", c.Nature);
        if (c.Fabricant != "") Filtre("A.CINAT = ?", c.Fabricant);
        if (c.Pays != "") Filtre("A.CPAYS = ?", c.Pays);
        if (c.Departement != "") Filtre("A.CDEPT = ?", c.Departement);
        if (c.CodePostal != "") Filtre("A.CPOSTA LIKE ? ESCAPE '\\'", Echapper(c.CodePostal) + "%");
        if (c.Siren != "") Filtre("A.CSIREN = ?", c.Siren);
        if (c.TypeCommande != "") Filtre("A.CDTCDE = ?", c.TypeCommande);
        if (c.Qualite != "") Filtre("A.CQUACL = ?", c.Qualite);
        // Clôturé (R5) : date de fermeture ou tag de suppression
        if (c.Etat == EtatTiers.Actifs) w.Add("A.CDFERM = 0 AND A.CTAG <> '*'");
        if (c.Etat == EtatTiers.Clotures) w.Add("(A.CDFERM <> 0 OR A.CTAG = '*')");

        return ($"""
            SELECT 'C', A.RGEN, A.RCLI, A.CNOM, A.CMODIR, A.CPOSTA, A.CVILLE, A.CPAYS, A.CTELEP, A.CREPRE,
                   COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = A.RSOC AND R.RREPR = A.CREPRE AND A.CREPRE <> 0), ''),
                   CASE WHEN A.CDFERM <> 0 OR A.CTAG = '*' THEN 1 ELSE 0 END, A.CQUACL
            FROM {b}.AA0003 A WHERE {string.Join(" AND ", w)}
            """, v);
    }

    private static (string, List<object?>) Prospects(string b, int societe, CriteresTiers c)
    {
        var w = new List<string> { "P.RSOC = ?" };
        var v = new List<object?> { societe };
        void Filtre(string condition, params object?[] valeurs) { w.Add(condition); v.AddRange(valeurs); }

        Mots(c.Texte, ["P.DRS", "P.DMODIR", "P.DVILLE", "P.DTELEP", "P.DPOSTA"], Filtre);
        if (c.Representant is > 0) Filtre("P.DREPR = ?", c.Representant);
        if (c.Nature != "") Filtre("P.DNATCP = ?", c.Nature);
        if (c.Fabricant != "") Filtre("P.DINAT = ?", c.Fabricant);
        if (c.Pays != "") Filtre("P.DPAYS = ?", c.Pays);
        if (c.Departement != "") Filtre("P.DDEPT = ?", c.Departement);
        if (c.CodePostal != "") Filtre("P.DPOSTA LIKE ? ESCAPE '\\'", Echapper(c.CodePostal) + "%");
        // Prospect supprimé : DTAG = '*'
        if (c.Etat == EtatTiers.Actifs) w.Add("P.DTAG <> '*'");
        if (c.Etat == EtatTiers.Clotures) w.Add("P.DTAG = '*'");

        return ($"""
            SELECT 'P', 0, P.RPROSP, P.DRS, P.DMODIR, P.DPOSTA, P.DVILLE, P.DPAYS, P.DTELEP, P.DREPR,
                   COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = P.RSOC AND R.RREPR = P.DREPR AND P.DREPR <> 0), ''),
                   CASE WHEN P.DTAG = '*' THEN 1 ELSE 0 END, ''
            FROM {b}.AX00F P WHERE {string.Join(" AND ", w)}
            """, v);
    }

    // Chaque mot doit se trouver dans l'une des colonnes (R1)
    private static void Mots(string texte, string[] colonnes, Action<string, object?[]> filtre)
    {
        foreach (var mot in texte.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var motif = $"%{Echapper(mot.ToUpperInvariant())}%";
            filtre("(" + string.Join(" OR ", colonnes.Select(x => $"UPPER({x}) LIKE ? ESCAPE '\\'")) + ")", [.. colonnes.Select(_ => (object?)motif)]);
        }
    }

    // % et _ saisis sont des caractères, pas des jokers
    internal static string Echapper(string texte) => texte.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<FicheClient?> LireClientAsync(int societe, int general, int client, CancellationToken ct)
    {
        var b = Bib;
        string Libelle(string table, string colonne) =>
            $"COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = A.RSOC AND T.RTABLE = '{table}' AND T.RARG = A.{colonne}), '')";
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT A.CNOM, A.CMODIR, A.CFJ, A.CRUE1, A.CRUE2, A.CPOSTA, A.CVILLE, A.CPAYS, {Libelle("PY", "CPAYS")},
                   A.CDEPT, {Libelle("DP", "CDEPT")}, A.CTELEP, A.CTELEC, A.CEMAIL, A.CSIREN, A.CSIRET, A.ICAPE,
                   A.CMODE, {Libelle("RG", "CMODE")}, A.CNBJOU, A.CJOULE, A.CARRET, A.CFREX, A.CMON,
                   A.CREPRE, COALESCE((SELECT MAX(R.INOM) FROM {b}.B000F R WHERE R.RSOC = A.RSOC AND R.RREPR = A.CREPRE), ''),
                   A.CINAT, A.CSTAT1, {Libelle("C1", "CSTAT1")}, A.CSTAT2, {Libelle("C2", "CSTAT2")}, A.CSTAT3, {Libelle("C3", "CSTAT3")},
                   A.CNATCL, {Libelle("NA", "CNATCL")}, A.CREVEN, A.CDCDO, A.CDCFAC, A.CQUACL, A.CDTCDE, A.CDOPT2, A.CDOPT3,
                   A.CNBFC, A.CDOP10, A.CTXCO, A.CDTOUV, A.CDFERM, A.CDDTPC, A.CDDTDC, A.CDDDOS, A.CDDCLE, A.COMENT, A.CTAG
            FROM {b}.AA0003 A WHERE A.RSOC = ? AND A.RGEN = ? AND A.RCLI = ?
            """, societe, general, client);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        CodeTiers Code(int i) => rd.Texte(i) == "" ? CodeTiers.Vide : new(rd.Texte(i), rd.Texte(i + 1));
        DateOnly? Date(int i) => BaseDb2.DateAAAAMMJJ(rd.Entier(i));
        return new(general, client, rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
            Code(7), Code(9), rd.Texte(11), rd.Texte(12), rd.Texte(13), rd.Texte(14), rd.Texte(15), rd.Texte(16),
            Code(17), rd.Entier(19), rd.Entier(20), rd.Entier(21), rd.Texte(22), rd.Texte(23),
            rd.Entier(24) == 0 ? CodeTiers.Vide : new(rd.Entier(24).ToString(), rd.Texte(25)),
            rd.Texte(26), Code(27), Code(29), Code(31), Code(33), rd.Texte(35) == "O", rd.Texte(36) == "O", rd.Texte(37) == "O",
            rd.Texte(38), rd.Texte(39), rd.Texte(40), rd.Texte(41), rd.Entier(42), rd.Texte(43), rd.Nombre(44),
            Date(45), Date(46), Date(47), Date(48), rd.Entier(49) == 0 ? "" : $"{rd.Entier(49):00000}/{rd.Texte(50)}", rd.Texte(51),
            Cloture: rd.Entier(46) != 0 || rd.Texte(52) == "*");
    }

    // null si le client n'existe pas ou n'est pas dans le périmètre du représentant imposé
    public async Task<DetailClient?> LireDetailClientAsync(int societe, int general, int client, int? impose, CancellationToken ct)
    {
        var b = Bib;
        var max = LimitesRecherche.Maximum;
        await using var cnx = await OuvrirAsync(ct);
        await using (var cmd = Commande(cnx, $"SELECT CREPRE FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, general, client))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (!await rd.ReadAsync(ct) || !PerimetreRepresentant.Accessible(rd.Entier(0), impose)) return null;

        var tronque = false;
        // Lit au plus Maximum lignes (une de plus pour savoir si la liste est coupée)
        async Task<List<T>> Lire<T>(string sql, Func<System.Data.Common.DbDataReader, T> ligne)
        {
            await using var cmd = Commande(cnx, $"{sql} FETCH FIRST {max + 1} ROWS ONLY", societe, general, client);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            if (liste.Count <= max) return liste;
            tronque = true;
            return liste[..max];
        }
        // Textes : espaces de tête conservés (alignement du texte imprimé)
        static string Brut(System.Data.Common.DbDataReader rd, int i) => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.TrimEnd();
        static IReadOnlyList<string> NonVides(params string[] x) => [.. x.Where(s => s != "")];

        // Contacts actifs ; fonction : table AA00081 'FC'
        var contacts = await Lire($"""
            SELECT C.CNLIG, C.CNCIV, C.CNNOM, C.CNFONC,
                   COALESCE((SELECT MAX(T.TLIB1) FROM {b}.AA00081 T WHERE T.RSOC = C.RSOC AND T.RTABLE = 'FC' AND T.RARG = C.CNFONC), ''),
                   C.CNSERV, C.CNTELP, C.CNPOST, C.CNPORT, C.CNEMAI, C.CNNALL,
                   C.CNOFFRE, C.CNOFFRED, C.CNARC, C.CNARCD, C.CNBL, C.CNBLD, C.CNFAC, C.CNFACD, C.CNPVC, C.CNPVCD, C.CNBAGC, C.CNBAGCD
            FROM {b}.PRT051F C WHERE C.RSOC = ? AND C.RGEN = ? AND C.RCLI = ? AND C.CNTAG <> '*'
            ORDER BY C.CNLIG
            """, rd =>
            {
                string[] documents = ["Offre", "ARC", "BL", "Facture", "PV de contrôle", "BAG"];
                var roles = documents.Select((d, i) => (d, envoi: rd.Texte(11 + 2 * i), defaut: rd.Texte(12 + 2 * i)))
                    .Where(x => x.envoi == "O").Select(x => new RoleContact(x.d, x.defaut == "O")).ToList();
                return new ContactClient(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3) == "" ? CodeTiers.Vide : new(rd.Texte(3), rd.Texte(4)),
                    rd.Texte(5), rd.Texte(6), rd.Entier(7), rd.Texte(8), rd.Texte(9), rd.Entier(10), roles);
            });

        // Adresses actives ; « par défaut » : adresse de livraison (CDNAL) ou de facturation (CDNAF) du client
        var adresses = await Lire($"""
            SELECT A.ALNLIG, A.RPRIO, TRIM(A.ALFJ || ' ' || A.ALRS), A.ALRUE1, A.ALRUE2, A.ALRUE3, A.ALRUE4, A.ALPOST, A.ALVILL, A.ALPAY,
                   A.ALTELP, A.ALTELC, A.ALEMAI, A.ALTRS,
                   COALESCE((SELECT MAX(T.MNOM) FROM {b}.B200F T WHERE T.RSOC = A.RSOC AND T.RTRANS = A.ALTRS AND A.ALTRS <> 0), ''),
                   A.ALCONS, A.ALFACT, A.ALEOFF, A.ALEARC, A.ALCOMM, A.ALCOM2, A.ALCOM3, A.ALPARTE, C.CDNAL, C.CDNAF
            FROM {b}.A500F A JOIN {b}.AA0003 C ON C.RSOC = A.RSOC AND C.RGEN = A.RGEN AND C.RCLI = A.RCLI
            WHERE A.RSOC = ? AND A.RGEN = ? AND A.RCLI = ? AND A.ALTAG <> '*'
            ORDER BY A.ALNLIG
            """, rd =>
            {
                var numero = rd.Entier(0);
                return new AdresseClient(numero, rd.Entier(1), rd.Texte(2), NonVides(rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6)),
                    rd.Texte(7), rd.Texte(8), rd.Texte(9), rd.Texte(10), rd.Texte(11), rd.Texte(12),
                    rd.Entier(13) == 0 ? CodeTiers.Vide : new(rd.Entier(13).ToString(), rd.Texte(14)),
                    Livraison: rd.Texte(15) == "O", LivraisonParDefaut: rd.Texte(15) == "O" && rd.Entier(23) == numero,
                    Facturation: rd.Texte(16) == "O", FacturationParDefaut: rd.Texte(16) == "O" && rd.Entier(24) == numero,
                    Offre: rd.Texte(17) == "O", Arc: rd.Texte(18) == "O",
                    string.Join("\n", NonVides(rd.Texte(19), rd.Texte(20), rd.Texte(21))), rd.Texte(22));
            });

        // Jours de livraison : une ligne pour tout le client (RNAL 0) et une par adresse
        var jours = await Lire($"""
            SELECT J.RNAL, COALESCE((SELECT MAX(TRIM(A.ALFJ || ' ' || A.ALRS)) FROM {b}.A500F A WHERE A.RSOC = J.RSOC AND A.RGEN = J.RGEN
                                     AND A.RCLI = J.RCLI AND A.ALNLIG = J.RNAL AND A.ALTAG <> '*'), ''),
                   J.JLMODE, J.JLLUND, J.JLMARD, J.JLMERC, J.JLJEUD, J.JLVEND, J.JLSAME,
                   J.JLARLU, J.JLARMA, J.JLARME, J.JLARJE, J.JLARVE, J.JLARSA
            FROM {b}.PRT053F J WHERE J.RSOC = ? AND J.RGEN = ? AND J.RCLI = ? ORDER BY J.RNAL
            """, rd => new JoursLivraison(rd.Entier(0), rd.Texte(1), JoursLivraison.LibelleMode(rd.Texte(2)),
                [.. Enumerable.Range(3, 6).Select(i => rd.Texte(i) == "O")], [.. Enumerable.Range(9, 6).Select(i => JoursLivraison.Jour(rd.Texte(i)))]));

        var texteBl = await Lire($"SELECT CTTXT FROM {b}.CLITXB WHERE RSOC = ? AND RGEN = ? AND RCLI = ? ORDER BY CTNLIG", rd => Brut(rd, 0));
        var texteFacture = await Lire($"SELECT CTTXT FROM {b}.CLITXF WHERE RSOC = ? AND RGEN = ? AND RCLI = ? ORDER BY CTNLIG", rd => Brut(rd, 0));

        // Historique : une création peut porter le prospect d'origine (RPROSP de la ligne)
        var modifications = await Lire($"""
            SELECT HMDATE, HMTYPE, HMREPA, HMPROF, RPROSP FROM {b}.PRT056F
            WHERE RSOC = ? AND RGEN = ? AND RCLI = ?
            ORDER BY HMDATE DESC, HMLIG DESC
            """, rd => new ModificationClient(BaseDb2.DateAAAAMMJJ(rd.Entier(0)),
                ModificationClient.LibelleType(rd.Texte(1), rd.Entier(2), rd.Entier(4)), rd.Texte(3)));

        return new(contacts, adresses, jours, TexteSansFin(texteBl), TexteSansFin(texteFacture), modifications, tronque);
    }

    // Lignes de texte sans les lignes vides de la fin
    internal static IReadOnlyList<string> TexteSansFin(List<string> lignes)
    {
        var n = lignes.Count;
        while (n > 0 && lignes[n - 1] == "") n--;
        return lignes[..n];
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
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
