using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Facturation.Donnees;

// Paramètres de comptabilisation d'une société : FAC010 (journaux, préfixe, type PTYPEC, société comptable forcée PCRITB),
// compte d'escompte (FAC030 « ES » / « ** »), gestion par enseigne (AA0007.SOP03)
internal sealed record SocieteComptabilisation(ParametresComptabilisation Parametres, int Type, int SocieteComptableForcee,
    bool GestionEnseignes, CompteComptable? CompteEscompte);

// Critères de sélection des factures à comptabiliser : éditées (FDEDT = O), non supprimées ; Comptabilisees : déjà
// comptabilisées (regénération) au lieu de pas encore
internal sealed record SelectionComptabilisation(DateOnly? Du = null, DateOnly? Au = null, int? NumeroDu = null, int? NumeroAu = null,
    string? Profil = null, bool Comptabilisees = false, DateOnly? ComptabiliseesLe = null);

// Facture lue pour la comptabilisation : son en-tête et ses lignes, et la société comptable de ses écritures
internal sealed record FactureAComptabiliser(EnteteEcritures Entete, IReadOnlyList<LigneEcritures> Lignes, int SocieteComptable, string Enseigne);

// =====================================================================
// Lecture des factures à comptabiliser et des comptes de leurs lignes (FAC212) : FAC080, FAC090 (catégorie de l'élément), FAC100,
// FAC020 (type et code TVA du code ligne), FAC025 (taux daté), SPF010 / SPF016 (compte de l'article), FAC030 (compte du code
// ligne × catégorie, sinon « ** » ; compte de TVA), AA0003 (nom du client), PRT320F (société comptable de l'enseigne).
// =====================================================================
internal sealed partial class ComptabilisationDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Paramètres de la société et factures choisies ; null si la société n'a pas de paramètres de facturation (FAC010)
    public async Task<(SocieteComptabilisation Societe, List<FactureAComptabiliser> Factures, bool Tronque)?> LireAsync(int societe,
        SelectionComptabilisation selection, int maxi, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        if (await SocieteAsync(cnx, societe, ct) is not { } s) return null;
        var (factures, tronque) = await FacturesAsync(cnx, societe, s, selection, maxi, ct);
        return (s, factures, tronque);
    }

    public async Task<SocieteComptabilisation?> SocieteAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT p.PJALV, p.PJALA, p.PPREFX, p.PTYPEC, p.PCRITB, COALESCE(s.SOP03, 'N'), e.VGEN, COALESCE(e.VAUX, '')
            FROM {Bib}.FAC010 p
            LEFT OUTER JOIN {Bib}.AA0007 s ON s.RSOC = p.RSOC
            LEFT OUTER JOIN {Bib}.FAC030 e ON e.RSOC = p.RSOC AND e.RVENTE = 'ES' AND e.RCAT = '**'
            WHERE p.RSOC = ?
            """, ct, societe);
        if (!await rd.ReadAsync(ct)) return null;
        return new SocieteComptabilisation(new ParametresComptabilisation(rd.Texte(0).Trim(), rd.Texte(1).Trim(), rd.Texte(2) == "O"),
            rd.Entier(3), rd.Entier(4), rd.Texte(5) == "O", rd.Nul(6) ? null : new CompteComptable(rd.Entier(6), Auxiliaire(rd.Texte(7))));
    }

    public async Task<(List<FactureAComptabiliser> Factures, bool Tronque)> FacturesAsync(OdbcConnection cnx, int societe,
        SocieteComptabilisation s, SelectionComptabilisation c, int maxi, CancellationToken ct)
    {
        var (filtre, valeurs) = Filtre(societe, c);
        var entetes = new List<(EnteteEcritures Entete, string Enseigne, int SocieteEnseigne)>();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT f.RNFAC, f.FDANNE, f.FDMOIS, f.FDJOUR, f.FDTYPE,
                   CASE WHEN f.FDCLIF = 0 THEN f.FDGEND ELSE f.FDGENF END, CASE WHEN f.FDCLIF = 0 THEN f.FDCLID ELSE f.FDCLIF END,
                   CASE WHEN f.FDNOM <> ' ' THEN f.FDNOM ELSE COALESCE(c.CNOM, '') END,
                   f.FDMTN, f.FDPOT, f.FDPOE, f.FDMES, f.FDTVA, f.FDECHA, f.FDECHM, f.FDECHJ, f.FDRGLT, f.FDRELE, f.FDREP, f.FDENS,
                   (SELECT t.VGENTV FROM {Bib}.FAC030 t WHERE t.RSOC = f.RSOC AND t.RVENTE = f.FDENS || f.FDVEN ORDER BY t.RCAT FETCH FIRST 1 ROW ONLY),
                   (SELECT t.VAUXTV FROM {Bib}.FAC030 t WHERE t.RSOC = f.RSOC AND t.RVENTE = f.FDENS || f.FDVEN ORDER BY t.RCAT FETCH FIRST 1 ROW ONLY),
                   COALESCE(l.LTVA, ''),
                   COALESCE((SELECT MAX(n.ESOCC) FROM {Bib}.PRT320F n WHERE n.RSOC = f.RSOC AND n.RENSEI = f.FDENS), 0)
            FROM {Bib}.FAC080 f
            LEFT OUTER JOIN {Bib}.AA0003 c ON c.RSOC = f.RSOC AND c.RGEN = CASE WHEN f.FDCLIF = 0 THEN f.FDGEND ELSE f.FDGENF END
                 AND c.RCLI = CASE WHEN f.FDCLIF = 0 THEN f.FDCLID ELSE f.FDCLIF END
            LEFT OUTER JOIN {Bib}.FAC020 l ON l.RSOC = f.RSOC AND l.RLIGNE = f.FDVEN
            WHERE {filtre}
            ORDER BY f.FDANNE, f.FDMOIS, f.FDJOUR, f.RNFAC
            FETCH FIRST {maxi + 1} ROWS ONLY
            """, ct, [.. valeurs]))
        {
            while (await rd.ReadAsync(ct))
            {
                var date = new DateOnly(rd.Entier(1), rd.Entier(2), rd.Entier(3));
                var echeance = BaseDb2.Date(rd.Entier(13), rd.Entier(14), rd.Entier(15)) ?? date;
                var entete = new EnteteEcritures(rd.Entier(0), date, rd.Texte(4) == "A", new CompteComptable(rd.Entier(5), rd.Entier(6)),
                    rd.Texte(7), rd.Nombre(8), rd.Nombre(9), rd.Nombre(10), rd.Nombre(11), rd.Nombre(12), echeance, rd.Texte(16).Trim(),
                    rd.Texte(17).Trim(), rd.Entier(18), rd.Nul(20) ? null : new CompteComptable(rd.Entier(20), Auxiliaire(rd.Texte(21))),
                    rd.Texte(22).Trim(), s.CompteEscompte);
                entetes.Add((entete, rd.Texte(19), rd.Entier(23)));
            }
        }
        var tronque = entetes.Count > maxi;
        if (tronque) entetes.RemoveAt(maxi);
        if (entetes.Count == 0) return ([], false);

        // Lignes des factures retenues : même filtre, borné à la dernière facture gardée si la liste est coupée (tri date, n°)
        if (tronque)
        {
            var dernier = entetes[^1].Entete;
            filtre += " AND (f.FDANNE * 10000 + f.FDMOIS * 100 + f.FDJOUR < ? OR (f.FDANNE * 10000 + f.FDMOIS * 100 + f.FDJOUR = ? AND f.RNFAC <= ?))";
            valeurs.AddRange([BaseDb2.AAAAMMJJ(dernier.Date), BaseDb2.AAAAMMJJ(dernier.Date), dernier.Numero]);
        }
        var lignes = new Dictionary<(int, DateOnly), List<LigneEcritures>>();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT f.RNFAC, f.FDANNE, f.FDMOIS, f.FDJOUR, g.FGNEL, g.FGCDL, COALESCE(t.LTYPE, ''), COALESCE(t.LTVA, ''), g.FGMTN,
                   CASE WHEN g.FGART = ' ' THEN 0 ELSE COALESCE(
                       (SELECT a.ACPVTE FROM {Bib}.SPF010 a WHERE a.RSOC = g.RSOC AND a.AARTIC = g.FGART AND a.AINDIC = g.FGIND AND a.ACPVTE > 0
                        FETCH FIRST 1 ROW ONLY),
                       (SELECT a.ACCVTE FROM {Bib}.SPF016 a WHERE a.RSOC = g.RSOC AND a.AARTIC = g.FGART AND a.AINDIC = g.FGIND
                          AND a.ACENS = f.FDENS AND a.ACCLIG = g.FGCDL AND a.ACCVTE > 0 FETCH FIRST 1 ROW ONLY), 0) END,
                   COALESCE(k.VGEN, d.VGEN), COALESCE(k.VAUX, d.VAUX, ''), COALESCE(k.VGENTV, d.VGENTV), COALESCE(k.VAUXTV, d.VAUXTV, ''),
                   COALESCE(CASE WHEN v.CTTVA2 <> 0 AND v.CTDAT2 <> 0 AND v.CTDAT2 <= f.FDANNE * 10000 + f.FDMOIS * 100 + f.FDJOUR
                                 THEN v.CTTVA2 ELSE v.CTXTVA END, 0)
            FROM {Bib}.FAC080 f
            JOIN {Bib}.FAC100 g ON g.RSOC = f.RSOC AND g.RNFAC = f.RNFAC AND g.FGANNE = f.FDANNE AND g.FGMOIS = f.FDMOIS AND g.FGJOUR = f.FDJOUR
            LEFT OUTER JOIN {Bib}.FAC090 e ON e.RSOC = g.RSOC AND e.RNFAC = g.RNFAC AND e.FEANNE = g.FGANNE AND e.FEMOIS = g.FGMOIS
                 AND e.FEJOUR = g.FGJOUR AND e.FENUM = g.FGNEL
            LEFT OUTER JOIN {Bib}.FAC020 t ON t.RSOC = g.RSOC AND t.RLIGNE = g.FGCDL
            LEFT OUTER JOIN {Bib}.FAC025 v ON v.RSOC = t.RSOC AND v.CTVA = t.LTVA
            LEFT OUTER JOIN {Bib}.FAC030 k ON k.RSOC = g.RSOC AND k.RVENTE = f.FDENS || g.FGCDL AND k.RCAT = e.FECAT
            LEFT OUTER JOIN {Bib}.FAC030 d ON d.RSOC = g.RSOC AND d.RVENTE = f.FDENS || g.FGCDL AND d.RCAT = '**'
            WHERE {filtre}
            ORDER BY f.FDANNE, f.FDMOIS, f.FDJOUR, f.RNFAC, g.FGNEL, g.FGNLG
            """, ct, [.. valeurs]))
        {
            while (await rd.ReadAsync(ct))
            {
                var cle = (rd.Entier(0), new DateOnly(rd.Entier(1), rd.Entier(2), rd.Entier(3)));
                if (!lignes.TryGetValue(cle, out var liste)) lignes[cle] = liste = [];
                liste.Add(new LigneEcritures(rd.Entier(4), rd.Texte(5), rd.Texte(6).Trim(), rd.Texte(7).Trim(), rd.Nombre(8), rd.Entier(9),
                    rd.Nul(10) ? null : new CompteComptable(rd.Entier(10), Auxiliaire(rd.Texte(11))),
                    rd.Nul(12) ? null : new CompteComptable(rd.Entier(12), Auxiliaire(rd.Texte(13))), rd.Nombre(14)));
            }
        }

        var factures = entetes.Select(x => new FactureAComptabiliser(x.Entete,
            lignes.GetValueOrDefault((x.Entete.Numero, x.Entete.Date)) ?? [],
            SocieteComptable(societe, s, x.SocieteEnseigne), x.Enseigne)).ToList();
        return (factures, tronque);
    }

    // Société des écritures : PCRITB si renseignée (FAC21C), sinon celle de l'enseigne (gestion par enseigne, PRT320F.ESOCC), sinon
    // la société de la facture
    public static int SocieteComptable(int societe, SocieteComptabilisation s, int societeEnseigne) =>
        s.SocieteComptableForcee != 0 ? s.SocieteComptableForcee : s.GestionEnseignes && societeEnseigne != 0 ? societeEnseigne : societe;

    // Auxiliaire FAC030 (CHAR 8) : chiffres seulement, blanc ou zéros ⇒ 0
    public static int Auxiliaire(string texte) => int.TryParse(texte.Trim(), out var n) ? n : 0;

    private static (string Sql, List<object?> Valeurs) Filtre(int societe, SelectionComptabilisation c)
    {
        var sql = "f.RSOC = ? AND f.FDEDT = 'O' AND f.FDEDIT <> 'S' AND f.FDCOMP " + (c.Comptabilisees ? "= 'O'" : "<> 'O'");
        var v = new List<object?> { societe };
        if (c.Du is { } du) { sql += " AND " + BaseDb2.DateDepuis("f.FDANNE", "f.FDMOIS", "f.FDJOUR"); v.AddRange(BaseDb2.BorneDate(du)); }
        if (c.Au is { } au) { sql += " AND " + BaseDb2.DateJusqua("f.FDANNE", "f.FDMOIS", "f.FDJOUR"); v.AddRange(BaseDb2.BorneDate(au)); }
        if (c.NumeroDu is { } nd) { sql += " AND f.RNFAC >= ?"; v.Add(nd); }
        if (c.NumeroAu is { } na) { sql += " AND f.RNFAC <= ?"; v.Add(na); }
        if (!string.IsNullOrWhiteSpace(c.Profil)) { sql += " AND f.FDPROF = ?"; v.Add(c.Profil.Trim().ToUpperInvariant()); }
        if (c.ComptabiliseesLe is { } le) { sql += " AND f.FDCODA * 10000 + f.FDCODM * 100 + f.FDCODJ = ?"; v.Add(BaseDb2.AAAAMMJJ(le)); }
        return (sql, v);
    }
}
