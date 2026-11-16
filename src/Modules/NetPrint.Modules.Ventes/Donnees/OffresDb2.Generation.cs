using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Offres de prix, lot O2 : lecture de tout ce qu'il faut pour générer une offre depuis les modèles (OFR210).
// Les requêtes sont celles d'Offre.exe (FEN_Offre : DecodeEntete, PresentationLiasse / PresentationBrochure,
// DecodePrix, DecodeFrais, Chargement*), paramétrées, avec trois précisions :
//   - le devis est lu sur un seul type de coût (C d'abord) et l'hypothèse 1 d'abord : Offre.exe ne filtre pas et
//     prend la première ligne rendue ;
//   - les lectures faites élément par élément (couleurs D60003, libellés OFR020F, coefficients de pli) sont faites
//     en une fois ; les règles (Services/OffreRegles) choisissent en mémoire ;
//   - les lignes sont rendues telles quelles (LigneOffre) : aucune règle ici.
// =====================================================================
internal sealed partial class OffresDb2
{
    // langueDemandee : ' ' français, '1' anglais, null = langue du client (AA0003.CDOP10), comme à la création dans Offre.exe
    public async Task<DonneesGenerationOffre?> LireGenerationAsync(int societe, int numero, int version, string? langueDemandee, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);

        // ---- En-tête du devis (DecodeEntete) ----
        var entete = (await LignesAsync(cnx, $"""
            select a.rcout, a.rhypo, a.rgen, a.rcli, a.rdev, a.rvers, a.decat, a.descat, dedes1, dedes2, dedatj, dedatm, dedata,
                deinat, delrff, dehaff, decodh, dencah, dencar, delipc, decagl, decadl, decagd, decadd, deembp, derepr, derfim,
                decont, demodp, declal, deport, delieu, dedsds, dedsda, defrac, defatl, deqted, depvr, deunit, dedtpj, dedtpm,
                dedtpa, a.rprosp, dedosp, delrfa, dehafa, demon, deprof, de3cff, denorm, b.acnom, inom, inomex, iemail, itel,
                d.tlib1 as libunitevente, e.acini, f.tlib1 as libcat, g.tlib1 as libsouscat1, g.tlib2 as libsouscat2,
                dedep, devill, dechef, denaeo, deprio, alpost, alvill, depdse, f.ttypdt, m.cdop10,
                (case when m.cdop10 <> '' then noofr1a else noofr1 end) as noofr1x,
                (case when m.cdop10 <> '' then noofr2a else noofr2 end) as noofr2x,
                (case when m.cdop10 <> '' then noofr3a else noofr3 end) as noofr3x,
                (case when m.cdop10 <> '' then noofr4a else noofr4 end) as noofr4x
            from {b}.d5000f a
            left outer join {b}.ai00f b on a.deinat = b.acini
            left outer join {b}.b000f c on a.rsoc = c.rsoc and a.derepr = c.rrepr
            left outer join {b}.aa00081 d on a.rsoc = d.rsoc and d.rtable = 'UV' and a.deunit = d.rarg and d.ttag <> '*'
            left outer join {b}.ai00f e on a.deprof = e.rprf
            left outer join {b}.aa0009 f on a.rsoc = f.rsoc and a.decat = f.rcat
            left outer join {b}.ae0003 g on a.rsoc = g.rsoc and a.decat = g.rcat and a.descat = g.rscat
            left outer join {b}.nor010f j on a.rsoc = j.rsoc and a.denorm = j.nocod
                and a.dedata * 10000 + a.dedatm * 100 + a.dedatj between j.nodated and j.nodate
            left outer join {b}.d50001 k on a.rsoc = k.rsoc and a.rdev = k.rdev and a.rvers = k.rvers and a.rhypo = k.rhypo and a.rcout = k.rcout
            left outer join {b}.a500f l on k.rsoc = l.rsoc and a.rgen = l.rgen and a.rcli = l.rcli and k.deprio = l.alnlig
            left outer join {b}.aa0003 m on m.rsoc = a.rsoc and a.rgen = m.rgen and a.rcli = m.rcli
            where a.rsoc = ? and a.rdev = ? and a.rvers = ?
            order by case when a.rcout = 'C' then 0 else 1 end, a.rcout, a.rhypo
            fetch first 1 row only
            """, ct, societe, numero, version)).FirstOrDefault();
        if (entete is null) return null;
        var typeCout = entete.T("RCOUT");
        var langue = langueDemandee ?? (entete.T("CDOP10") == "" ? " " : entete.T("CDOP10"));

        // ---- Modèles par chapitre, avec repli (Chargement*) ----
        var modeles = await LignesAsync(cnx, $"""
            select omtypd, rcat, rscat, omchap, ompres from {b}.ofr210 where rsoc = ? and omlang = ?
            """, ct, societe, langue);
        var chapitres = new Dictionary<string, ModeleOffreBrut>();
        foreach (var chapitre in new[] { "E", "C", "P", "I" })
        {
            var choisi = ChoisirModele(modeles, chapitre, entete.T("TTYPDT"), entete.T("DECAT"), entete.T("DESCAT"));
            if (choisi is null) continue;
            var fichier = await LireFichierAsync(cnx, "OFR210", "OMFICH",
                "RSOC = ? AND OMTYPD = ? AND RCAT = ? AND RSCAT = ? AND OMCHAP = ? AND OMLANG = ?", ct,
                societe, Blanc(choisi.T("OMTYPD")), Blanc(choisi.T("RCAT")), Blanc(choisi.T("RSCAT")), chapitre, langue);
            if (fichier is not null) chapitres[chapitre] = new ModeleOffreBrut(fichier, choisi.T("OMPRES"));
        }
        var liasse = chapitres.TryGetValue("C", out var corps) && corps.Presentation == "L";

        // ---- Chemin de façonnage, client ou prospect, civilité du contact, textes techniques ----
        var chemin = (await LignesAsync(cnx, $"""
            select cftxt from {b}.dev066d where rsoc = ? and cfchem = ? order by cfnlig
            """, ct, societe, entete.T("DECHEF"))).Select(l => l.T("CFTXT")).ToList();

        LigneOffre? client;
        if (entete.E("DENAEO") != 0)
            client = (await LignesAsync(cnx, $"""
                select alfj as cfj, alrs as cnom, alrue1 as crue1, alrue2 as crue2, alpost as cposta, alvill as cville,
                    altelp as ctelep, altelc as ctelec, cmode, cnbjou, cjoule, carret, alpay as cpays, c.tlib1 as libreg, cdept
                from {b}.a500f a
                left outer join {b}.aa0003 b on a.rsoc = b.rsoc and a.rgen = b.rgen and a.rcli = b.rcli
                left outer join {b}.aa00081 c on b.rsoc = c.rsoc and b.cmode = c.rarg and c.rtable = 'RG' and c.ttag <> '*'
                where a.rsoc = ? and a.rgen = ? and a.rcli = ? and alnlig = ?
                """, ct, societe, entete.E("RGEN"), entete.E("RCLI"), entete.E("DENAEO"))).FirstOrDefault();
        else if (entete.E("RCLI") != 0)
            client = (await LignesAsync(cnx, $"""
                select cfj, cnom, crue1, crue2, cposta, cville, ctelep, ctelec, cmode, cnbjou, cjoule, carret, cpays,
                    b.tlib1 as libreg, cdept
                from {b}.aa0003 a
                left outer join {b}.aa00081 b on a.rsoc = b.rsoc and a.cmode = b.rarg and b.rtable = 'RG' and b.ttag <> '*'
                where a.rsoc = ? and rgen = ? and rcli = ?
                """, ct, societe, entete.E("RGEN"), entete.E("RCLI"))).FirstOrDefault();
        else
            client = (await LignesAsync(cnx, $"""
                select dfj as cfj, drs as cnom, drue1 as crue1, drue2 as crue2, dposta as cposta, dville as cville,
                    dtelep as ctelep, dtelec as ctelec, dmode as cmode, dnbjou as cnbjou, djoule as cjoule, darret as carret,
                    dpays as cpays, b.tlib1 as libreg, ddept as cdept
                from {b}.ax00f a
                left outer join {b}.aa00081 b on a.rsoc = b.rsoc and a.dmode = b.rarg and b.rtable = 'RG' and b.ttag <> '*'
                where a.rsoc = ? and rprosp = ?
                """, ct, societe, entete.E("RPROSP"))).FirstOrDefault();

        // Civilité : contact du devis tel quel, sinon sans son premier mot (la civilité saisie devant le nom)
        var contact = entete.T("DECONT");
        var civilite = await CiviliteAsync(cnx, societe, entete, contact, ct);
        if (civilite is null && contact.Contains(' '))
            civilite = await CiviliteAsync(cnx, societe, entete, contact[(contact.IndexOf(' ') + 1)..].Trim(), ct);

        var textes = (await LignesAsync(cnx, $"""
            select detxt1, detxt2, detxt3, detxt4, detxt5, detxt6 from {b}.d50002
            where rsoc = ? and rdev = ? and rvers = ? and rhypo = 1
            order by case when rcout = ? then 0 else 1 end
            fetch first 1 row only
            """, ct, societe, numero, version, typeCout)).FirstOrDefault();

        // ---- Éléments (PresentationLiasse : dans l'ordre des éléments ; PresentationBrochure : triés pour le regroupement) ----
        var elements = await LignesAsync(cnx, $"""
            select a.relmt, dddesi, ddsort, ddssor, ddfoub, ddbck, ddgram, ddcoul, ddlrfp, ddhafp, ddcro, ddcvo, ddsect, ddpose,
                ddidem, ddpage, ddsens, ddpqdf, ddcldf, rslb6, c.tlib1 as libsorte, d.tlib12 as libredssor,
                d.tlib1 as libsoussorte, e.tlib1 as libcodetot, f.tlibr as libredcoul, f.tlib1 as libcoul,
                g.tlib1 as libcoulrecto, h.tlib1 as libcoulverso, dddoug, ddccr, ddccv, ddhafa, ddlrfa, ddlrfo, ddhafo, ddpli,
                ddtfon, ddlrff, ddhaff, i.tlib1 as libstat1, j.tlib1 as libstat2, k.tlib1 as libstat3, ddepais, ddunepai
            from {b}.d60001 a
            left outer join {b}.c800f b on a.rsoc = b.rsoc and a.ddsect = b.rsect
            left outer join {b}.aa00081 c on a.rsoc = c.rsoc and a.ddsort = c.rarg and c.rtable = 'SP' and c.ttag <> '*'
            left outer join {b}.ae0004 d on a.rsoc = d.rsoc and a.ddsort = d.rsorte and a.ddssor = d.rssort
            left outer join {b}.aa00081 e on a.rsoc = e.rsoc and a.ddsens = e.rarg and e.rtable = 'TO' and e.ttag <> '*'
            left outer join {b}.aa00081 f on a.rsoc = f.rsoc and a.ddcoul = f.rarg and f.rtable = 'KL' and f.ttag <> '*'
            left outer join {b}.aa00081 g on a.rsoc = g.rsoc and a.ddccr = g.rarg and g.rtable = 'CQ' and g.ttag <> '*'
            left outer join {b}.aa00081 h on a.rsoc = h.rsoc and a.ddccv = h.rarg and h.rtable = 'CQ' and h.ttag <> '*'
            left outer join {b}.aa00081 i on d.rsoc = i.rsoc and d.tsta1 = i.rarg and i.rtable = 'S1' and i.ttag <> '*'
            left outer join {b}.aa00081 j on d.rsoc = j.rsoc and d.tsta2 = j.rarg and j.rtable = 'S2' and j.ttag <> '*'
            left outer join {b}.aa00081 k on d.rsoc = k.rsoc and d.tsta3 = k.rarg and k.rtable = 'S3' and k.ttag <> '*'
            where a.rsoc = ? and a.rdev = ? and a.rvers = ? and a.rhypo = 1 and a.rcout = ?
            order by {(liasse ? "a.relmt" : "ddsens, ddsort, ddssor, ddgram, ddcoul, ddcro, ddcvo, a.relmt")}
            """, ct, societe, numero, version, typeCout);

        // Couleurs des éléments (D60003) : libellés libres DDLBR / DDLBV, sinon libellé et complément de chaque couleur
        var jointures = string.Join("\n", Enumerable.Range(1, 8).SelectMany(n => new[]
        {
            $"left outer join {b}.aa00081 r{n} on a.rsoc = r{n}.rsoc and r{n}.rtable = 'CO' and r{n}.ttag <> '*' and ddcor{n} = r{n}.rarg",
            $"left outer join {b}.aa00081 v{n} on a.rsoc = v{n}.rsoc and v{n}.rtable = 'CO' and v{n}.ttag <> '*' and ddcov{n} = v{n}.rarg",
        }));
        var colonnes = string.Join(", ", Enumerable.Range(1, 8).Select(n =>
            $"ddlor{n}, r{n}.tlib1 as libcor{n}, ddlov{n}, v{n}.tlib1 as libcov{n}"));
        var couleurs = await LignesAsync(cnx, $"""
            select a.relmt, {colonnes}, ddlbr1, ddlbr2, ddlbv1, ddlbv2
            from {b}.d60003 a
            {jointures}
            where a.rsoc = ? and a.rdev = ? and a.rvers = ? and a.rhypo = 1 and a.rcout = ?
            """, ct, societe, numero, version, typeCout);

        var impressions = await LignesAsync(cnx, $"""
            select rtypd, rcro, rcvo, rccr, rccv, olclb1, olclb2 from {b}.ofr020f where rsoc = ?
            """, ct, societe);

        // Coefficients de pli : AA0001F en liasse, AA0001 en brochure (comme Offre.exe). Une table absente = pas de coefficient.
        List<LigneOffre> plis;
        try
        {
            plis = await LignesAsync(cnx, $"""
                select rpli, rpage, rorien, pinf1c, pinf2c, pindc1, pindc2 from {b}.{(liasse ? "aa0001f" : "aa0001")} where rsoc = ?
                """, ct, societe);
        }
        catch (OdbcException) { plis = []; }

        // ---- Prix par hypothèse (DecodePrix) et frais annexes (DecodeFrais) ----
        var prix = await LignesAsync(cnx, $"""
            select deqted, depvr, depvrm, depra, demri, demcr, demff, demfs, demfa, demfma, depvm, deunit, c.tnum,
                c.tlib1 as libuv, defatl, delieu, defrac
            from {b}.d5000f a
            left outer join {b}.aa00083 c on a.rsoc = c.rsoc and a.deunit = c.rarg and c.rtable = 'UV' and c.ttag <> '*'
            where a.rsoc = ? and a.rdev = ? and a.rvers = ? and a.rcout = ?
            order by deqted, a.rhypo
            """, ct, societe, numero, version, typeCout);

        var frais = await LignesAsync(cnx, $"""
            select f15des, f15pvt from {b}.d50005 where rsoc = ? and rcout = 'C' and rdev = ? and rvers = ? order by f15lig
            """, ct, societe, numero, version);

        return new DonneesGenerationOffre(langue, entete, chemin, client, civilite, textes, elements, couleurs, impressions, plis, prix,
            frais, chapitres);
    }

    // Repli d'Offre.exe : sous-catégorie à blanc, puis catégorie à blanc, puis type de produit à blanc
    internal static LigneOffre? ChoisirModele(IEnumerable<LigneOffre> modeles, string chapitre, string type, string categorie, string sousCategorie)
    {
        var duChapitre = modeles.Where(m => m.T("OMCHAP") == chapitre).ToList();
        foreach (var (t, c, s) in new[] { (type, categorie, sousCategorie), (type, categorie, ""), (type, "", ""), ("", "", "") })
            if (duChapitre.FirstOrDefault(m => m.T("OMTYPD") == t.Trim() && m.T("RCAT") == c.Trim() && m.T("RSCAT") == s.Trim()) is { } trouve)
                return trouve;
        return null;
    }

    private async Task<string?> CiviliteAsync(OdbcConnection cnx, int societe, LigneOffre entete, string nom, CancellationToken ct)
    {
        if (nom == "") return null;
        var lignes = await LignesAsync(cnx, $"""
            select cnciv, i.tlib1 from {Bib}.prt051f h
            left outer join {Bib}.aa00081 i on h.rsoc = i.rsoc and upper(i.rarg) = upper(h.cnciv) and i.rtable = 'CI' and i.ttag <> '*'
            where h.rsoc = ? and h.rgen = ? and h.rcli = ? and h.rprosp = ? and cnnom = ?
            """, ct, societe, entete.E("RGEN"), entete.E("RCLI"), entete.E("RPROSP"), nom);
        return lignes.FirstOrDefault()?.T("TLIB1");
    }

    private static string Blanc(string valeur) => valeur == "" ? " " : valeur;

    private static async Task<List<LigneOffre>> LignesAsync(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, sql, valeurs);
        var lignes = new List<LigneOffre>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct)) lignes.Add(LigneOffre.Lire(rd));
        return lignes;
    }
}

// Ligne lue telle quelle : colonnes par nom (majuscules). T = texte sans espaces autour, N = nombre, E = entier.
internal sealed class LigneOffre(Dictionary<string, object?> valeurs)
{
    public LigneOffre() : this(new Dictionary<string, object?>()) { }

    public object? this[string colonne] { set => valeurs[colonne.ToUpperInvariant()] = value; }

    public string T(string colonne) =>
        valeurs.TryGetValue(colonne, out var v) && v is not null and not DBNull
            ? (v is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : v.ToString() ?? "").Trim()
            : "";

    public decimal N(string colonne) =>
        valeurs.TryGetValue(colonne, out var v) && v is not null and not DBNull
            ? v is string s
                ? decimal.TryParse(s.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0m
                : Convert.ToDecimal(v, System.Globalization.CultureInfo.InvariantCulture)
            : 0m;

    public int E(string colonne) => (int)N(colonne);

    public static LigneOffre Lire(DbDataReader rd)
    {
        var valeurs = new Dictionary<string, object?>(rd.FieldCount);
        for (var i = 0; i < rd.FieldCount; i++)
            valeurs[rd.GetName(i).ToUpperInvariant()] = rd.IsDBNull(i) ? null : rd.GetValue(i);
        return new LigneOffre(valeurs);
    }
}

internal sealed record ModeleOffreBrut(byte[] Docx, string Presentation);

// Tout ce qu'il faut pour générer l'offre d'une version dans une langue (' ' français, '1' anglais)
internal sealed record DonneesGenerationOffre(
    string Langue, LigneOffre Entete, IReadOnlyList<string> Chemin, LigneOffre? Client, string? Civilite, LigneOffre? Textes,
    IReadOnlyList<LigneOffre> Elements, IReadOnlyList<LigneOffre> Couleurs, IReadOnlyList<LigneOffre> Impressions,
    IReadOnlyList<LigneOffre> Plis, IReadOnlyList<LigneOffre> Prix, IReadOnlyList<LigneOffre> Frais,
    IReadOnlyDictionary<string, ModeleOffreBrut> Chapitres);
