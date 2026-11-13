using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Logistique.Donnees;

// =====================================================================
// Documents joints au BL selon la fiche client (remarque de David du 13/11, EnvoideBL → EXPEMANA2) :
//   - certificat de conformité (EXP045P) si PRT054F.CFEDIT = 'O' : une page par élément, article et lot des lignes de
//     négoce (EXP015 / EXP016 / NEG100), textes CFTXT1-5, signatures CFSIG1-3 ;
//   - liste de colisage (EXP046P par article, EXP046P2 par carton) si AA0003.CDRES2 = '1' ou '2' : palettes et cartons
//     (PROD_ENTITE) de chaque ligne du BL, avec la société, le destinataire et le chargement total (EXP009).
// Lecture seule.
// =====================================================================
internal sealed record OptionsJointsBl(
    bool Certificat, IReadOnlyList<string> TextesCertificat, IReadOnlyList<string> Signatures,
    string Colisage,          // "1" par article, "2" par carton, "" aucune (AA0003.CDRES2)
    bool SousTraitance,       // EXP009.HSTR = 'O' : pas de liste de colisage (EnvoideBL)
    bool FraisSeulement);     // aucun article stocké (SPF010.ASTK) : ni certificat ni liste (EnvoideBL « BL de frais »)

internal sealed record LigneCertificatBrute(
    int Element, int Dossier, string Cle, string ReferenceCommande, bool SansCodeArticle, string Article, string Indice,
    string Designation, string ReferenceImprime, string Specification, string NumeroAppel, string Lot, decimal Quantite, DateOnly? Livraison);

internal sealed record EnteteColisageBrut(
    int NumeroBl, IReadOnlyList<string> Fournisseur, IReadOnlyList<string> Destinataire, int Palettes, int Cartons, int PoidsBrut);

internal sealed record LigneColisageBrute(
    int Dossier, string Cle, string ReferenceCommande, string Article, string Designation, string ReferenceImprime, string DesignationArticle,
    decimal Quantite, int NumeroOpr, int UnitesConditionnement, int NumeroColisage);

internal sealed partial class EditionBlDb2
{
    public async Task<OptionsJointsBl?> LireOptionsJointsAsync(int societe, int numeroBl, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        await using var rd = await Lire(cnx, """
            SELECT COALESCE(p.CFEDIT, ''), COALESCE(p.CFTXT1, ''), COALESCE(p.CFTXT2, ''), COALESCE(p.CFTXT3, ''),
                   COALESCE(p.CFTXT4, ''), COALESCE(p.CFTXT5, ''), COALESCE(p.CFSIG1, ''), COALESCE(p.CFSIG2, ''), COALESCE(p.CFSIG3, ''),
                   COALESCE(c.CDRES2, ''), h.HSTR,
                   (SELECT COUNT(*) FROM {b}.EXP015 l JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.DART AND s.AINDIC = l.DIND
                    WHERE l.RSOC = h.RSOC AND l.DNBL = h.HNOBL AND s.ASTK = 'O')
            FROM {b}.EXP009 h
            LEFT OUTER JOIN {b}.PRT054F p ON p.RSOC = h.RSOC AND p.RGEN = h.HGENE AND p.RCLI = h.HCLIE
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = h.RSOC AND c.RGEN = h.HGENE AND c.RCLI = h.HCLIE
            WHERE h.RSOC = ? AND h.HNOBL = ?
            """, ct, societe, numeroBl);
        if (!await rd.ReadAsync(ct)) return null;
        var colisage = rd.Texte(9);
        return new OptionsJointsBl(rd.Texte(0) == "O",
            [.. Enumerable.Range(1, 5).Select(rd.Texte)], [.. Enumerable.Range(6, 3).Select(rd.Texte)],
            colisage is "1" or "2" ? colisage : "", rd.Texte(10) == "O", rd.Entier(11) == 0);
    }

    // Requête d'EXP045P : lignes de négoce du BL, quantité par lot (EXP016), commande (AB001) et article (SPF010)
    public async Task<List<LigneCertificatBrute>> LireCertificatAsync(int societe, int numeroBl, CancellationToken ct)
    {
        var lignes = new List<LigneCertificatBrute>();
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        await using var rd = await Lire(cnx, """
            SELECT b.HNUM, b.HNODOS, b.HCLEF, COALESCE(f.CCREFC, ''), COALESCE(f.CCOP10, ''), c.DART, c.DIND,
                   COALESCE(s.ADES, ''), COALESCE(s.ARFIMP, ''), COALESCE(s.ANFSPC, ''), e.DNAPPE, d.DNLOT, SUM(d.DNQTPL),
                   a.HDEXAA, a.HDEXMM, a.HDEXJJ
            FROM {b}.EXP009 a
            JOIN {b}.EXP010 b ON b.RSOC = a.RSOC AND b.HNOBL = a.HNOBL
            JOIN {b}.EXP015 c ON c.RSOC = b.RSOC AND c.DNBL = b.HNOBL AND c.DNUM = b.HNUM
            JOIN {b}.EXP016 d ON d.RSOC = c.RSOC AND d.DNBL = c.DNBL AND d.DNUM = c.DNUM AND d.DNLIG = c.DNLIG
            JOIN {b}.NEG100 e ON e.RSOC = b.RSOC AND e.RDOSS = b.HNODOS AND e.DNDCLE = b.HCLEF AND e.DNART = c.DART
                 AND e.DNIND = c.DIND AND e.DNNLIG = c.DNUMLC
            LEFT OUTER JOIN {b}.AB001 f ON f.RSOC = b.RSOC AND f.RDOSS = b.HNODOS AND f.CCDCLE = b.HCLEF
            LEFT OUTER JOIN {b}.SPF010 s ON s.RSOC = c.RSOC AND s.AARTIC = c.DART AND s.AINDIC = c.DIND
            WHERE a.RSOC = ? AND a.HNOBL = ?
            GROUP BY b.HNUM, b.HNODOS, b.HCLEF, f.CCREFC, f.CCOP10, c.DNLIG, c.DART, c.DIND, s.ADES, s.ARFIMP, s.ANFSPC, e.DNAPPE, d.DNLOT,
                     a.HDEXAA, a.HDEXMM, a.HDEXJJ
            ORDER BY b.HNUM, c.DNLIG, c.DART, c.DIND, d.DNLOT
            """, ct, societe, numeroBl);
        while (await rd.ReadAsync(ct))
            lignes.Add(new LigneCertificatBrute(rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3), rd.Texte(4) == "O", rd.Texte(5),
                rd.Texte(6), rd.Texte(7), rd.Texte(8), rd.Texte(9), rd.Texte(10), rd.Texte(11), rd.Nombre(12),
                BaseDb2.Date(rd.Entier(13), rd.Entier(14), rd.Entier(15))));
        return lignes;
    }

    // Requêtes d'EXP046P / EXP046P2 : palettes et cartons (PROD_ENTITE) des lignes du BL, regroupés par OPR et colisage
    public async Task<(EnteteColisageBrut Entete, List<LigneColisageBrute> Lignes)?> LireColisageAsync(int societe, int numeroBl, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        EnteteColisageBrut entete;
        await using (var rd = await Lire(cnx, """
            SELECT COALESCE(s.SRS, ''), COALESCE(s.SRUE1, ''), COALESCE(s.SRUE2, ''), COALESCE(s.SPOST, ''), COALESCE(s.SVILLE, ''),
                   h.HRS, h.HRUE1, h.HRUE2, h.HCP, h.HVILLE,
                   COALESCE((SELECT MIN(p.TLIB1) FROM {b}.AA00081 p WHERE p.RSOC = h.RSOC AND p.RTABLE = 'PY' AND p.RARG = h.HPAYS), ''),
                   h.HNPALT, h.HNCOLT, h.HPDSTT
            FROM {b}.EXP009 h LEFT OUTER JOIN {b}.AA0007 s ON s.RSOC = h.RSOC
            WHERE h.RSOC = ? AND h.HNOBL = ?
            """, ct, societe, numeroBl))
        {
            if (!await rd.ReadAsync(ct)) return null;
            static IReadOnlyList<string> Adresse(params string[] l) => [.. l.Select(x => x.Trim()).Where(x => x != "")];
            entete = new EnteteColisageBrut(numeroBl,
                Adresse(rd.Texte(0), rd.Texte(1), rd.Texte(2), $"{rd.Texte(3)} {rd.Texte(4)}"),
                Adresse(rd.Texte(5), rd.Texte(6), rd.Texte(7), $"{rd.Texte(8)} {rd.Texte(9)}", rd.Texte(10)),
                rd.Entier(11), rd.Entier(12), rd.Entier(13));
        }
        var lignes = new List<LigneColisageBrute>();
        await using (var rd = await Lire(cnx, """
            SELECT b.HNODOS, b.HCLEF, COALESCE(d.CCREFC, ''), c.DART, c.DDES,
                   COALESCE((SELECT MIN(s.ARFIMP) FROM {b}.SPF010 s WHERE s.RSOC = c.RSOC AND s.AARTIC = c.DART), ''),
                   COALESCE((SELECT MIN(s.ADES) FROM {b}.SPF010 s WHERE s.RSOC = c.RSOC AND s.AARTIC = c.DART), ''),
                   SUM(p.QUANTITE_EX), p.NUMERO_OPR, COUNT(p.NUMERO_SSCC), p.NUMERO_COLISAGE
            FROM {b}.EXP009 a
            JOIN {b}.EXP010 b ON b.RSOC = a.RSOC AND b.HNOBL = a.HNOBL
            JOIN {b}.EXP015 c ON c.RSOC = b.RSOC AND c.DNBL = b.HNOBL AND c.DNUM = b.HNUM
            JOIN {b}.PROD_ENTITE p ON p.SOCIETE = c.RSOC AND p.NUMERO_BL = c.DNBL AND p.ELEMENT_BL = c.DNUM AND p.NUMERO_LIGNE_BL = c.DNLIG
            JOIN {b}.AB001 d ON d.RSOC = b.RSOC AND d.RDOSS = b.HNODOS AND d.CCDCLE = b.HCLEF
            WHERE a.RSOC = ? AND a.HNOBL = ?
            GROUP BY b.HNODOS, b.HCLEF, d.CCREFC, c.RSOC, c.DART, c.DDES, c.DQTE, p.NUMERO_OPR, p.NUMERO_COLISAGE
            """, ct, societe, numeroBl))
        {
            while (await rd.ReadAsync(ct))
                lignes.Add(new LigneColisageBrute(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
                    rd.Nombre(7), rd.Entier(8), rd.Entier(9), rd.Entier(10)));
        }
        return (entete, lignes);
    }
}
