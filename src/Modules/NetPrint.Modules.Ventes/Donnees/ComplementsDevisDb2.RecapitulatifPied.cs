using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Lectures du récapitulatif PDF du devis (DEV100P2), lot R3 : montants du pied enregistrés par DEV100 (D5000F),
// unité de vente (AA00083 « UV »), méthode de valorisation (AA000Z.CFTYPE), monnaie et prix de cession de la société
// (AA0007.SMON, SOP15), options d'édition (AA000Y.PGRECA, PGSTOT, PGDEVT) et codes de sous-totaux (AA00081 « ST »).
// =====================================================================
internal sealed partial class ComplementsDevisDb2
{
    public async Task<RecapPiedBrut?> LireRecapitulatifPiedAsync(int societe, CleDevis cle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);

        RecapPiedBrut? p = null;
        await using (var cmd = Commande(cnx, $"""
            SELECT a.DEQTED, a.DEUNIT, u.TLIB1, u.TNUM, a.DEPRA, a.DEPRAM, a.DEMFG, a.DEMFGM, a.DEMCO, a.DEMCOM, a.DEMES, a.DEMESM,
                   a.DEMRI, a.DEMRIM, a.DEMFA, a.DEMFAM, a.DEMFF, a.DEMFFM, a.DEMFS, a.DEMFSM, a.DEMCR, a.DEMCRM, a.DEMFMA, a.DEMFMM,
                   a.DEPR, a.DEPRM, a.DEPVM, a.DEPVMM, a.DEPVC, a.DEPVCM, a.DEPVR, a.DEPVRM, a.DEDTPJ, a.DEDTPM, a.DEDTPA,
                   a.DENMHO, a.DETXHO, a.DEMTHO, a.DEOPT1, a.DEOBSP, a.DEMON, a.DECAT, a.DESCAT
            FROM {b}.D5000F a
            LEFT OUTER JOIN {b}.AA00083 u ON u.RSOC = a.RSOC AND u.RTABLE = 'UV' AND u.RARG = a.DEUNIT AND u.TTAG <> '*'
            WHERE a.RSOC = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ? AND a.RCOUT = ?
            """, societe, cle.Numero, cle.Version, cle.Hypothese, cle.TypeCout))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            var m = new decimal[28];
            for (var i = 0; i < 28; i++) m[i] = rd.Nombre(4 + i);
            p = new RecapPiedBrut(rd.Nombre(0), rd.Texte(1), rd.Texte(2), rd.Nombre(3), m,
                rd.Entier(32), rd.Entier(33), rd.Entier(34), rd.Texte(35), rd.Nombre(36), rd.Nombre(37), rd.Texte(38) == "O",
                rd.Texte(39), rd.Texte(40), rd.Texte(41), rd.Texte(42), "", "", false, "", "", "", []);
        }

        var methode = await ValeurAsync(cnx, $"SELECT CFTYPE FROM {b}.AA000Z WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", ct, societe);
        string monnaieSociete = "", prixCession = "";
        await using (var cmd = Commande(cnx, $"SELECT SMON, SOP15 FROM {b}.AA0007 WHERE RSOC = ?", societe))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct)) (monnaieSociete, prixCession) = (rd.Texte(0), rd.Texte(1));
        string recapCahier = "", recapTotal = "", options = "";
        await using (var cmd = Commande(cnx, $"SELECT PGRECA, PGSTOT, PGDEVT FROM {b}.AA000Y WHERE RSOC = ?", societe))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct)) (recapCahier, recapTotal, options) = (rd.Texte(0), rd.Texte(1), rd.Texte(2));

        // Codes de sous-totaux « ST » (20 au plus, dans l'ordre de la table, comme DEV100P2)
        var codes = new List<(string Code, string Libelle)>();
        await using (var cmd = Commande(cnx, $"""
            SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'ST' ORDER BY RARG FETCH FIRST 20 ROWS ONLY
            """, societe))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) codes.Add((rd.Texte(0), rd.Texte(1)));

        return p! with
        {
            Methode = methode, MonnaieSociete = monnaieSociete, PrixDeCession = prixCession == "O",
            RecapParCahier = recapCahier, RecapTotal = recapTotal, OptionsEdition = options, CodesSousTotaux = codes,
        };
    }
}

// Montants : ordre de la requête (M[0] DEPRA … M[27] DEPVRM), voir RecapitulatifDevis.Pied
internal sealed record RecapPiedBrut(
    decimal Quantite, string Unite, string LibelleUnite, decimal DiviseurUnite, decimal[] M,
    int JourRemise, int MoisRemise, int AnneeRemise, string NomHonoraires, decimal TauxHonoraires, decimal MontantHonoraires,
    bool MajorationQuantiteJuste, string ObservationsPrix, string Monnaie, string Categorie, string SousCategorie,
    string Methode, string MonnaieSociete, bool PrixDeCession, string RecapParCahier, string RecapTotal,
    string OptionsEdition, List<(string Code, string Libelle)> CodesSousTotaux)
{
    public decimal Pra => M[0]; public decimal PraM => M[1];
    public decimal FraisGeneraux => M[2]; public decimal FraisGenerauxM => M[3];
    public decimal FraisCommerciaux => M[4]; public decimal FraisCommerciauxM => M[5];
    public decimal Majoration => M[6]; public decimal MajorationM => M[7];
    public decimal Risque => M[8]; public decimal RisqueM => M[9];
    public decimal FraisAdministratifs => M[10]; public decimal FraisAdministratifsM => M[11];
    public decimal FraisFinanciers => M[12]; public decimal FraisFinanciersM => M[13];
    public decimal FraisStockage => M[14]; public decimal FraisStockageM => M[15];
    public decimal MajorationClient => M[16]; public decimal MajorationClientM => M[17];
    public decimal FraisManutention => M[18]; public decimal FraisManutentionM => M[19];
    public decimal Pr => M[20]; public decimal PrM => M[21];
    public decimal PvMini => M[22]; public decimal PvMiniM => M[23];
    public decimal PvConseille => M[24]; public decimal PvConseilleM => M[25];
    public decimal PvRemis => M[26]; public decimal PvRemisM => M[27];
}
