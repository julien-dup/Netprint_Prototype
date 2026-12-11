using System.Data.Odbc;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Prépa CFP (lot CF2), reprise de CFPpreBL (articles_controllerCFP.php de rest_netprintGRA) : lignes du pré-BL non livré
// (EXP510 élément, EXP516 ligne, EXP509 en-tête, SPF010 article, AA0003 client) et, par ligne, les unités prévues (EXP517
// et PROD_ENTITE) : quantité préparée (unités au statut ≠ 0), palettes complètes (quantité = colisage × palettisation de
// l'article ou de la ligne), nombre d'unités. Tous dépôts (le filtre par dépôt de la tablette est en commentaire dans le PHP).
// =====================================================================
internal sealed partial class ProduitsFinisDb2
{
    public async Task<PreBlCfp?> PreBlCfpAsync(OdbcConnection cnx, int societe, int numero, CancellationToken ct)
    {
        var lignes = new List<LignePreBlCfp>();
        string dateDepart = "", client = "";
        var nombre = 0;
        await using (var rd = await Lire(cnx, """
                         SELECT a.HNUM, c.HNPALT, c.HDEXAA * 10000 + c.HDEXMM * 100 + c.HDEXJJ, a.DART, a.DIND, d.DNQTPL, d.DNDEP,
                                d.DNLOT, COALESCE(art.ARFIMP, ''), COALESCE(cli.CMODIR, ''), COALESCE(TRIM(art.ADES), ''), a.DEEMBPE,
                                a.DEMBP1, d.DCLOTU, d.DNLIG,
                                COALESCE((SELECT SUM(CAST(b.QUANTITE_EX AS INTEGER)) FROM {b}.EXP517 z
                                          JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                          WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG
                                            AND b.STATUT <> '0'), 0),
                                (SELECT COUNT(*) FROM {b}.EXP517 z
                                 JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                 WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG
                                   AND (b.QUANTITE_EX = a.DEMBP1 * art.ANPAL OR b.QUANTITE_EX = a.DEEMBPE * a.DENPALE)),
                                (SELECT COUNT(*) FROM {b}.EXP517 z
                                 JOIN {b}.PROD_ENTITE b ON z.RSOC = b.SOCIETE AND z.DPSSCC = b.NUMERO_SSCC
                                 WHERE z.RSOC = a.RSOC AND z.DNBL = a.HNOBL AND z.DNUM = a.HNUM AND z.DNLIG = d.DNLIG)
                         FROM {b}.EXP510 a
                         LEFT OUTER JOIN {b}.SPF010 art ON a.RSOC = art.RSOC AND a.DART = art.AARTIC AND a.DIND = art.AINDIC
                         JOIN {b}.EXP509 c ON a.RSOC = c.RSOC AND a.HNOBL = c.HNOBL
                         JOIN {b}.AA0003 cli ON cli.RSOC = a.RSOC AND cli.RGEN = c.HGENE AND cli.RCLI = c.HCLIE
                         JOIN {b}.EXP516 d ON a.RSOC = d.RSOC AND a.HNOBL = d.DNBL AND a.HNUM = d.DNUM
                         WHERE a.RSOC = ? AND a.HNOBL = ? AND c.HENBL <> 'O'
                         ORDER BY d.DCLOTU DESC, a.HNUM, d.DNLIG
                         """, ct, societe, numero))
        {
            while (await rd.ReadAsync(ct))
            {
                if (lignes.Count == 0) (nombre, dateDepart, client) = (rd.Entier(1), rd.Date(2), rd.Texte(9).Trim());
                var preparee = rd.Nombre(15);
                var completes = rd.Entier(16);
                lignes.Add(new LignePreBlCfp(
                    Element: rd.Entier(0), Ligne: rd.Entier(14), Article: rd.Texte(3).Trim(), Indice: rd.Texte(4).Trim(),
                    Designation: rd.Texte(10).Trim(), RefClient: rd.Texte(8).Trim(), Lot: rd.Texte(7).Trim(), Depot: rd.Entier(6),
                    QuantiteAttendue: rd.Nombre(5), QuantitePreparee: preparee, PalettesCompletes: completes,
                    PalettesIncompletes: ReglesPrepaCfp.PalettesIncompletes(rd.Entier(17), completes),
                    QuantiteColisIncomplet: ReglesPrepaCfp.ColisIncomplet(preparee, rd.Nombre(11), rd.Nombre(12)),
                    Cloturee: ReglesPrepaCfp.Cloturee(rd.Texte(13))));
            }
        }
        return lignes.Count == 0 ? null : new PreBlCfp(numero, dateDepart, client, nombre, lignes);
    }
}
