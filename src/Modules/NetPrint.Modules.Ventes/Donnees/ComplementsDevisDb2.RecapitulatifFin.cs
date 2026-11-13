using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Lectures du récapitulatif PDF du devis (DEV100P2), lot R4 : dossiers précédents (chaîne AB001.CCDOSP, lignes NEG100
// des commandes de type 2), frais annexes (D50005) et dorure (matières dont la rubrique E300F a un code « D »).
// =====================================================================
internal sealed partial class ComplementsDevisDb2
{
    private const int DossiersPrecedentsMaximum = 50;   // DSDOS OCCURS(50)

    public async Task<RecapFinBrut> LireRecapitulatifFinAsync(int societe, CleDevis cle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);

        // ---------- Dossiers précédents : du dossier du devis (DEDOSP / DECLEP) au plus ancien, par CCDOSP / CCCLEP ----------
        var dossiers = new List<RecapDossierBrut>();
        var (dossier, cleDossier) = (0, "");
        await using (var cmd = Commande(cnx, $"""
            SELECT DEDOSP, DECLEP FROM {b}.D5000F WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? AND RCOUT = ?
            """, societe, cle.Numero, cle.Version, cle.Hypothese, cle.TypeCout))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct)) (dossier, cleDossier) = (rd.Entier(0), rd.Texte(1));
        var vus = new HashSet<(int, string)>();
        while (dossier != 0 && dossiers.Count < DossiersPrecedentsMaximum && vus.Add((dossier, cleDossier)))
        {
            RecapDossierBrut? d = null;
            int suivant = 0; string cleSuivante = "";
            await using (var cmd = Commande(cnx, $"""
                SELECT RDOSS, CCDCLE, CCDES1, CCMODL, CCINDC, CCDATJ, CCDATM, CCDATA, CCQTEC, CCPXVE, CCUNIT, CCPXQS, CCTYPC,
                       CCDOSP, CCCLEP
                FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
                """, societe, dossier, cleDossier == "" ? " " : cleDossier))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                if (await rd.ReadAsync(ct))
                {
                    d = new RecapDossierBrut(rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4), rd.Entier(5),
                        rd.Entier(6), rd.Entier(7), rd.Nombre(8), rd.Nombre(9), rd.Texte(10), rd.Nombre(11));
                    if (rd.Texte(12) == "2") d = d with { Fabrication = true };
                    (suivant, cleSuivante) = (rd.Entier(13), rd.Texte(14));
                }
            if (d is null) break;

            if (!d.Fabrication) dossiers.Add(d);
            else
            {
                // Commande de type 2 (SpMes) : une ligne par article des lignes de commande NEG100 rattachées (AB0020)
                await using var cmd = Commande(cnx, $"""
                    SELECT b.DNART, b.DNIND, SUM(b.DNQTEC), b.DNDESA, b.DNPUS, b.DNUV
                    FROM {b}.AB0020 a
                    JOIN {b}.NEG100 b ON a.RSOC = b.RSOC AND a.LADOSC = b.RDOSS AND a.LACLDC = b.DNDCLE
                         AND a.LAART = b.DNART AND a.LAIND = b.DNIND
                    WHERE a.RSOC = ? AND a.RDOSS = ? AND a.LADCLE = ?
                    GROUP BY a.LADOSC, a.LACLDC, b.DNART, b.DNIND, b.DNDESA, b.DNPUS, b.DNUV
                    ORDER BY b.DNART, b.DNIND
                    """, societe, d.Dossier, d.Cle == "" ? " " : d.Cle);
                await using var rd = await cmd.ExecuteReaderAsync(ct);
                while (await rd.ReadAsync(ct) && dossiers.Count < DossiersPrecedentsMaximum)
                {
                    var desa = rd.Texte(3);
                    dossiers.Add(d with
                    {
                        Designation = $"{rd.Texte(0)} {rd.Texte(1)} {(desa.Length > 21 ? desa[..21] : desa)}",
                        Quantite = rd.Nombre(2), PrixVente = rd.Nombre(4), Unite = rd.Texte(5),
                    });
                }
            }
            (dossier, cleDossier) = (suivant, cleSuivante);
        }

        // ---------- Frais annexes (D50005 : par version, sans hypothèse) ----------
        var frais = new List<RecapFraisAnnexeBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT F15ART, F15DES, F15QTE, F15PRU, F15PMA, F15PVT FROM {b}.D50005
            WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? ORDER BY F15LIG
            """, societe, cle.TypeCout, cle.Numero, cle.Version))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                frais.Add(new RecapFraisAnnexeBrut(rd.Texte(0), rd.Texte(1), rd.Nombre(2), rd.Nombre(3), rd.Nombre(4), rd.Nombre(5)));

        // ---------- Dorure : matières (ordre D60002L3) dont la rubrique (E300F, type C) a un code « D » ----------
        var dorure = new List<RecapDorureBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT a.RELMT, a.DDRSQT, a.DDRES1, a.DDRES2, a.DDRES4, c.GNOM, c.GGESSPE, c.GLARG, c.GHAUT
            FROM {b}.D60002 a
            JOIN {b}.E300F r ON r.RSOC = a.RSOC AND r.RTYPR = 'C' AND r.RRUB = a.DDRUBF
                 AND 'D' IN (r.TRCRD1, r.TRCRD2, r.TRCRD3, r.TRCRD4, r.TRCRD5)
            LEFT OUTER JOIN {b}.C000F c ON c.RSOC = a.RSOC AND DIGITS(c.RMATIE) = a.DDREF
            WHERE a.RSOC = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ? AND a.RCOUT = ?
              AND a.DDTYPL = 'M' AND a.DDRSQT > 0
            ORDER BY a.DDATEL, a.DDREF, a.DDREGL, a.DDTPS, a.DDCADH, a.DDDIV
            """, societe, cle.Numero, cle.Version, cle.Hypothese, cle.TypeCout))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                dorure.Add(new RecapDorureBrut(rd.Entier(0), rd.Nombre(1), rd.Nombre(2), rd.Nombre(3), rd.Nombre(4), rd.Texte(5),
                    rd.Texte(6) == "1", rd.Nombre(7), rd.Nombre(8)));

        // Le plus ancien en premier (DSDOS lue de 1 à 50, remplie de 50 vers 1)
        dossiers.Reverse();
        return new RecapFinBrut(dossiers, frais, dorure);
    }
}

internal sealed record RecapFinBrut(List<RecapDossierBrut> DossiersPrecedents, List<RecapFraisAnnexeBrut> FraisAnnexes,
    List<RecapDorureBrut> Dorure);

internal sealed record RecapDossierBrut(
    int Dossier, string Cle, string Designation, int Modele, string Indice, int Jour, int Mois, int Annee, decimal Quantite,
    decimal PrixVente, string Unite, decimal PrixQuantiteSup, bool Fabrication = false);

internal sealed record RecapFraisAnnexeBrut(string Article, string Designation, decimal Quantite, decimal PrixUnitaire,
    decimal CoefficientMarge, decimal PrixVente);

internal sealed record RecapDorureBrut(int Element, decimal SurfaceM2, decimal Avance, decimal Laize, decimal Rouleaux,
    string Matiere, bool GestionSpeciale, decimal LargeurMatiere, decimal HauteurMatiere);
