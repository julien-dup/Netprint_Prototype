using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Lectures du récapitulatif PDF du devis (DEV100P2), lot R2 : opérations des ateliers (D60002 type O, section C800F,
// opération D000F, règle de calcul AA000E, libellé d'atelier AA00081 « AT », désignation de l'élément D60001),
// sous-traitance (D60002 type S, fournisseur B500F) et livraisons (D50001, département A500F ou fiche client).
// =====================================================================
internal sealed partial class ComplementsDevisDb2
{
    public async Task<RecapSuiteBrut> LireRecapitulatifSuiteAsync(int societe, CleDevis cle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        object[] Cle() => [societe, cle.Numero, cle.Version, cle.Hypothese, cle.TypeCout];
        const string OuDevis = "a.RSOC = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ? AND a.RCOUT = ?";

        // ---------- Opérations (lignes à résultat non nul, comme DEV100P2) ----------
        var operations = new List<RecapOperationBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT a.DDATEL, a.RELMT, a.DDSEQ, a.DDREF, a.DDREGL, a.DDNBR, a.DDTPS, a.DDCADH, a.DDQTED, a.DDDIV, a.DDCOMF,
                   a.DDPRMA, a.DDPRMO, a.DDBASE, a.DDRSQT, a.DDRSMP, a.DDVALO,
                   s.RSLB6, o.OLIB, r.CCTPU, r.CCCAD, r.CCDIV, t.TLIBR, e.DDDESI, s.RSTOT
            FROM {b}.D60002 a
            LEFT OUTER JOIN {b}.C800F s ON s.RSOC = a.RSOC AND s.RSECT = SUBSTR(a.DDREF, 1, 3)
            LEFT OUTER JOIN {b}.D000F o ON o.RSOC = a.RSOC AND DIGITS(o.ROPE) = SUBSTR(a.DDREF, 4, 3)
            LEFT OUTER JOIN {b}.AA000E r ON r.RSOC = a.RSOC AND r.RREGLE = a.DDREGL
            LEFT OUTER JOIN {b}.AA00081 t ON t.RSOC = a.RSOC AND t.RTABLE = 'AT' AND t.RARG = a.DDATEL
            LEFT OUTER JOIN {b}.D60001 e ON e.RSOC = a.RSOC AND e.RCOUT = a.RCOUT AND e.RDEV = a.RDEV AND e.RVERS = a.RVERS
                 AND e.RHYPO = a.RHYPO AND e.RELMT = a.RELMT
            WHERE {OuDevis} AND a.DDTYPL = 'O' AND a.DDRSQT <> 0
            ORDER BY a.RELMT, a.DDLIG
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                operations.Add(new RecapOperationBrut(
                    rd.Texte(0), rd.Entier(1), rd.Entier(2), rd.Texte(3), rd.Texte(4), rd.Nombre(5), rd.Nombre(6), rd.Nombre(7),
                    rd.Nombre(8), rd.Nombre(9), rd.Texte(10), rd.Nombre(11), rd.Nombre(12), rd.Nombre(13), rd.Nombre(14),
                    rd.Nombre(15), rd.Nombre(16), rd.Texte(17), rd.Texte(18), rd.Texte(19) == "O", rd.Texte(20) == "O",
                    rd.Texte(21) == "O", rd.Texte(22), rd.Texte(23), rd.Texte(24)));

        // ---------- Sous-traitance (ordre de D60002L3), fournisseur = 3 premiers caractères de la référence ----------
        var sousTraitances = new List<RecapSousTraitanceBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT a.DDATEL, a.DDREF, a.DDLBRF, a.DDRSQT, a.DDVALO, a.DDRSMP, a.DDPXFP, a.DDPXF, a.DDQP, f.PMOT, z.HSTOT
            FROM {b}.D60002 a
            LEFT OUTER JOIN {b}.B500F f ON f.RSOC = a.RSOC AND DIGITS(f.RFOURN) = SUBSTR(a.DDREF, 1, 3)
                 AND SUBSTR(a.DDREF, 1, 3) <> '999'
            LEFT OUTER JOIN {b}.AZ00F z ON z.RSOC = a.RSOC AND DIGITS(z.RFOURN) = SUBSTR(a.DDREF, 1, 3)
                 AND z.ROPE = SUBSTR(a.DDREF, 4, 3)
            WHERE {OuDevis} AND a.DDTYPL = 'S' AND a.DDRSQT <> 0
            ORDER BY a.DDATEL, a.DDREF, a.DDREGL, a.DDTPS, a.DDCADH, a.DDDIV
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                sousTraitances.Add(new RecapSousTraitanceBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Nombre(3), rd.Nombre(4),
                    rd.Nombre(5), rd.Nombre(6), rd.Nombre(7), rd.Nombre(8), rd.Texte(9), rd.Texte(10)));

        // ---------- Livraison : conditions de l'en-tête (D5000F) ----------
        RecapConditionsLivraisonBrut? conditions = null;
        await using (var cmd = Commande(cnx, $"""
            SELECT a.DECLAL, a.DEFATL, a.DEPORT, a.DEMOIS, a.DEFRAC, a.DELIEU, c.CDEPT
            FROM {b}.D5000F a
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.RGEN AND c.RCLI = a.RCLI AND a.RPROSP = 0
            WHERE {OuDevis}
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct))
                conditions = new RecapConditionsLivraisonBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Entier(4),
                    rd.Entier(5), rd.Texte(6));

        // ---------- Livraisons (D50001) et département de l'adresse du carnet (A500F, n° = DEPRIO) ----------
        var livraisons = new List<RecapLivraisonBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT a.DERS, a.DEPOST, a.DEVILL, a.DEDEP, a.DEBART, a.DEPRIO, a.DEPDSL, a.DEMTP1, a.DEMTPM, l.ALDEP
            FROM {b}.D50001 a
            JOIN {b}.D5000F d ON d.RSOC = a.RSOC AND d.RCOUT = a.RCOUT AND d.RDEV = a.RDEV AND d.RVERS = a.RVERS AND d.RHYPO = a.RHYPO
            LEFT OUTER JOIN {b}.A500F l ON l.RSOC = a.RSOC AND l.RGEN = d.RGEN AND l.RCLI = d.RCLI AND l.ALNLIG = a.DEPRIO
                 AND a.DEPRIO <> 0
            WHERE {OuDevis}
            ORDER BY a.DEPRIO
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                livraisons.Add(new RecapLivraisonBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Entier(4),
                    rd.Entier(5), rd.Nombre(6), rd.Nombre(7), rd.Nombre(8), rd.Texte(9)));

        return new RecapSuiteBrut(operations, sousTraitances, conditions, livraisons);
    }
}

internal sealed record RecapSuiteBrut(
    List<RecapOperationBrut> Operations, List<RecapSousTraitanceBrut> SousTraitances,
    RecapConditionsLivraisonBrut? ConditionsLivraison, List<RecapLivraisonBrut> Livraisons);

// Ligne d'opération (D60002 type O). TempsAffiche / CadenceAffichee / DiviseurAffiche : règle AA000E (CCTPU, CCCAD,
// CCDIV = O) : la zone est affichée dans sa colonne au lieu d'entrer dans la base.
internal sealed record RecapOperationBrut(
    string Atelier, int Element, int Sequence, string Reference, string Regle, decimal Nombre, decimal Temps,
    decimal Cadence, decimal Quantite, decimal Diviseur, string Complement, decimal TauxMachine, decimal TauxMainOeuvre,
    decimal Base, decimal Resultat, decimal ResultatMillePlus, decimal Valeur, string LibelleSection,
    string LibelleOperation, bool TempsAffiche, bool CadenceAffichee, bool DiviseurAffiche, string LibelleAtelier,
    string DesignationElement, string CodeSousTotal = "");

internal sealed record RecapSousTraitanceBrut(
    string Atelier, string Reference, string LibelleLigne, decimal Quantite, decimal Valeur, decimal ResultatMillePlus,
    decimal PrixFixe, decimal PrixProportionnel, decimal QuantiteProportionnelle, string Fournisseur,
    string CodeSousTotal = "");

internal sealed record RecapConditionsLivraisonBrut(
    string ClauseLivraison, string TypeFacturation, string Port, int Mois, int Fractionnement, int Lieux,
    string DepartementClient);

internal sealed record RecapLivraisonBrut(
    string RaisonSociale, string CodePostal, string Ville, string Departement, int Bareme, int Adresse, decimal Poids,
    decimal Transport, decimal TransportMillePlus, string DepartementAdresse);
