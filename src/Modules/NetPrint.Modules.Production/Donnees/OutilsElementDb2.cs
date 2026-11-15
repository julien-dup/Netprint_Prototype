using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Outils (FOU001P, première fiche du n° ; pignon AA00083 « PI ») et formes de découpe (FDD010), en lecture
internal sealed class OutilsElementDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    internal sealed record OutilLu(
        string Type, string Forme, decimal Laize, decimal Avance, int PosesLaize, int PosesDeveloppement, decimal CentreACentre, decimal Pas,
        int LaizeUtile, int Dents, string CodePignon, decimal? Pignon, decimal Rayon, string Coin, string Geometrie, bool AvecPasse, string Machine,
        string Observations, string Pdf)
    {
        public string Classement { get; init; } = "";
        public string Client { get; init; } = "";
        public int Fabricant { get; init; }
        public DateOnly? Reception { get; init; }
        public string Papier { get; init; } = "";
        public FormePasse? Forme1 { get; init; }
        public FormePasse? Forme2 { get; init; }
        public decimal Ecart { get; init; }
    }

    public async Task<OutilLu?> OutilAsync(int societe, int numero, CancellationToken ct)
    {
        if (numero is <= 0 or > 99_999) return null;   // ONOUT : 5 chiffres
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT o.OTYPE, o.OFORME, o.OFMTHA, o.OFMTLA, o.OPOLZE, o.OPODVL, o.OCAC, o.OPAS, o.OLZUTI, o.ONDTS,
                   (SELECT MAX(p.TNUM) FROM {b}.AA00083 p WHERE p.RSOC = o.RSOC AND p.RTABLE = 'PI' AND p.RARG = o.OPIGN AND p.TTAG <> '*'
                      AND o.OPIGN <> ' '),
                   o.ORAYON, o.OCOMCOIN, {Geometrie(b, "o.OCGEOM")}, o.OTPASSE, o.OMAC, TRIM(o.OOBSE) || ' ' || TRIM(o.OOBSE2), o.OTCHEPDF,
                   o.ONCLAS, o.OGEN, o.OCLI, COALESCE(c.CNOM, ''), o.OFAB, o.ODTREC, TRIM(o.OSORT) || '/' || TRIM(o.OSSOR),
                   o.OF1LA, o.OF1HA, {Geometrie(b, "o.OF1GEOM")}, o.OF1RAYON, o.OF2LA, o.OF2HA, {Geometrie(b, "o.OF2GEOM")}, o.OF2RAYON, o.OECAF1F2,
                   o.OPIGN
            FROM {b}.FOU001P o
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = o.RSOC AND c.RGEN = o.OGEN AND c.RCLI = o.OCLI AND o.OCLI <> 0
            WHERE o.RSOC = ? AND o.ONOUT = ? ORDER BY RRN(o) FETCH FIRST 1 ROW ONLY
            """, ct, societe, numero);
        if (!await rd.ReadAsync(ct)) return null;
        return new OutilLu(rd.Texte(0), rd.Texte(1), rd.Nombre(2), rd.Nombre(3), rd.Entier(4), rd.Entier(5), rd.Nombre(6), rd.Nombre(7),
            rd.Entier(8), rd.Entier(9), rd.Texte(34), rd.IsDBNull(10) ? null : rd.Nombre(10) / 100_000_000m, rd.Nombre(11), rd.Texte(12), rd.Texte(13),
            rd.Texte(14) == "O", rd.Texte(15), rd.Texte(16).Trim(), rd.Texte(17))
        {
            Classement = rd.Texte(18), Client = rd.Entier(20) == 0 ? "" : $"{rd.Entier(19)} {rd.Entier(20)} {rd.Texte(21)}".Trim(),
            Fabricant = rd.Entier(22), Reception = BaseDb2.DateAAAAMMJJ(rd.Entier(23)), Papier = rd.Texte(24).Trim('/'),
            Forme1 = new FormePasse(rd.Nombre(25), rd.Nombre(26), rd.Texte(27), rd.Nombre(28)),
            Forme2 = new FormePasse(rd.Nombre(29), rd.Nombre(30), rd.Texte(31), rd.Nombre(32)), Ecart = rd.Nombre(33),
        };
    }

    // Libellé d'une géométrie (table « FG »), sinon son code
    private static string Geometrie(string b, string colonne) =>
        $"COALESCE((SELECT MAX(TRIM(g.TLIB1)) FROM {b}.AA00081 g WHERE g.RSOC = o.RSOC AND g.RTABLE = 'FG' AND g.RARG = {colonne} AND g.TTAG <> '*' AND {colonne} <> ' '), {colonne})";

    // Nom du PDF d'un outil (OTCHEPDF), d'une forme (FDCHEPDF) ou de son étude (FDPDFETU) ; null si inconnu
    public async Task<string?> FichierPdfAsync(int societe, DocumentOutil document, int numero, CancellationToken ct)
    {
        if (document == DocumentOutil.Outil ? numero is <= 0 or > 99_999 : numero is <= 0 or >= 999_999) return null;
        var sql = document switch
        {
            DocumentOutil.Outil => $"SELECT OTCHEPDF FROM {Bib}.FOU001P WHERE RSOC = ? AND ONOUT = ? ORDER BY RRN(FOU001P) FETCH FIRST 1 ROW ONLY",
            DocumentOutil.Forme => $"SELECT FDCHEPDF FROM {Bib}.FDD010 WHERE RSOC = ? AND FDFORME = ?",
            _ => $"SELECT FDPDFETU FROM {Bib}.FDD010 WHERE RSOC = ? AND FDFORME = ?",
        };
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, sql, ct, societe, numero);
        return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
    }

    public async Task<FicheForme?> FormeAsync(int societe, int numero, CancellationToken ct)
    {
        if (numero is <= 0 or >= 999_999) return null;   // 999999 : sans forme
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT FDREFUS, FDDES, FDLARGF, FDHAUTF, FDPOSES, FDPOSX, FDPOSY, FDMACD,
                   TRIM(FDOBSG1) || ' ' || TRIM(FDOBSG2) || ' ' || TRIM(FDOBSG3), FDCHEPDF, FDPDFETU
            FROM {b}.FDD010 WHERE RSOC = ? AND FDFORME = ?
            """, ct, societe, numero);
        if (!await rd.ReadAsync(ct)) return null;
        return new FicheForme(numero, rd.Texte(0), rd.Texte(1), rd.Nombre(2), rd.Nombre(3), rd.Entier(4), rd.Entier(5), rd.Entier(6), rd.Texte(7),
            rd.Texte(8).Trim(), rd.Texte(9), rd.Texte(10), false, false);
    }
}
