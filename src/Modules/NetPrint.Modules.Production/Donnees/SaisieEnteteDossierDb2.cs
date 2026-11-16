using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Données de la modification de l'en-tête d'un dossier de fabrication (DOS500 option 02) : paramètres, listes, lecture de
// AB001, contrôles d'existence, écriture en une transaction (tables journalisées). Voir SaisieEnteteDossierService.
// =====================================================================
internal sealed class SaisieEnteteDossierDb2(IConfiguration config, ILogger<SaisieEnteteDossierDb2>? journal = null)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    public async Task<ContexteSaisieDossier> ContexteAsync(int societe, string profil, string programme, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var (tolerance, sousTraitance) = (false, false);
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT PCTRTOL, PSTRIS FROM {b}.DOS005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (tolerance, sousTraitance) = (rd.Texte(0) == "O", rd.Texte(1) == "O");

        async Task<IReadOnlyList<CodeLibelleDossier>> Codes(string sql)
        {
            var liste = new List<CodeLibelleDossier>();
            await using var rd = await Db2Production.Lire(cnx, null, sql, ct, societe);
            while (await rd.ReadAsync(ct)) liste.Add(new(rd.Texte(0), rd.Texte(1)));
            return liste;
        }
        return new ContexteSaisieDossier(
            Modifier: await PermisAsync(cnx, b, programme, profil.ToUpperInvariant(), 2, ct),
            ToleranceObligatoire: tolerance, SousTraitanceSaisissable: sousTraitance,
            ModesReglement: await Codes($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'RG' AND TTAG <> '*' ORDER BY RARG"),
            CodesVente: await Codes($"SELECT RLIGNE, LLIB FROM {b}.FAC020 WHERE RSOC = ? AND LTYPE = 'V' ORDER BY RLIGNE"),
            // Unités : arguments de 2 caractères (les autres sont les libellés anglais), un seul par argument
            Unites: await Codes($"""
                SELECT RARG, MAX(TLIB1) FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND LENGTH(RTRIM(RARG)) = 2
                GROUP BY RARG ORDER BY RARG
                """),
            TypesProduction: await Codes($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'TP' AND TTAG <> '*' ORDER BY RARG"));
    }

    // Droit de modifier et tolérance obligatoire : seuls paramètres utiles à l'enregistrement (sans les listes de l'écran)
    public async Task<(bool Modifier, bool ToleranceObligatoire)> ParametresModificationAsync(int societe, string profil, string programme,
        CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var tolerance = false;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT PCTRTOL FROM {b}.DOS005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) tolerance = rd.Texte(0) == "O";
        return (await PermisAsync(cnx, b, programme, profil.ToUpperInvariant(), 2, ct), tolerance);
    }

    // Option n (0 = Total, 1 = Création, 2 = Modification…) de PRT000P1 pour un profil
    public async Task<bool> PermisAsync(string profil, string programme, int option, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await PermisAsync(cnx, Bib, programme, profil.ToUpperInvariant(), option, ct);
    }

    // Option n (0 = Total … 7 = MAJ) de PRT000P1 pour le profil, sinon pour son groupe ; sans paramétrage : permis ; « ** » = interdit
    private static async Task<bool> PermisAsync(OdbcConnection cnx, string b, string programme, string profil, int option, CancellationToken ct)
    {
        const string options = "AOPT01, AOPT02, AOPT03, AOPT04, AOPT05, AOPT06, AOPT07, AOPT08";
        await using (var rd = await Db2Production.Lire(cnx, null,
                         $"SELECT {options} FROM {b}.PRT000P1 WHERE APGM = ? AND AUSR = ? FETCH FIRST 1 ROW ONLY", ct, programme, profil))
            if (await rd.ReadAsync(ct)) return Permis(rd, option);
        var groupe = "";
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT AGROUP FROM {b}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY", ct, profil))
            if (await rd.ReadAsync(ct)) groupe = rd.Texte(0);
        if (groupe == "") return true;
        await using (var rd = await Db2Production.Lire(cnx, null,
                         $"SELECT {options} FROM {b}.PRT000P1 WHERE APGM = ? AND AGROUP = ? FETCH FIRST 1 ROW ONLY", ct, programme, groupe))
            if (await rd.ReadAsync(ct)) return Permis(rd, option);
        return true;
    }

    // « ** » sur l'option ou sur Total (AOPT01) : interdit
    private static bool Permis(DbDataReader rd, int option) => rd.Texte(0) != "**" && rd.Texte(option) != "**";

    // ------------------------------------------------------------------
    // Lecture
    // ------------------------------------------------------------------
    private const string Colonnes = """
        a.RDOSS, a.CCDCLE, a.CCTYPC, a.RGEN, a.RCLI, c.CNOM, a.CCENSE, a.CCAT, a.CCSCAT, a.CCDATA, a.CCDATM, a.CCDATJ, a.CCMODL, a.CCTAGS,
        c.CDOPT6, c.CDOPT5,
        a.CCDES1, a.CCDES2, a.CCQTEC, a.CCQTOL, a.CCTOLP, a.CCRFIM, a.CCDEV, a.CCVERS, a.CCHYP, a.CCDOSP, a.CCCLEP, a.CCDOSM, a.CCCLEM,
        a.CCDTLA, a.CCDTLM, a.CCDTLJ, a.CCDTSS, a.CCDTSA, a.CCHRLV, a.CCECAL, a.CCPORT, a.CCNBLV, a.CCLFAC, a.CCNBFR, a.CCESPM,
        a.CCREFC, a.CCDENA, a.CCDENM, a.CCDENJ, a.CCNINT, a.CGENF, a.CCLIF, a.CCREP, a.CCTXCO, a.CCPXVE, a.CCUNIT, a.CCTYPV, a.CCRCVD,
        a.CCNAEA, a.CCINAT, a.CCOPT6, a.CCMACP, a.CCMACS, a.CCBAT, a.CCTBAT, a.CCBATA, a.CCBATM, a.CCBATJ, a.CCMAQ, a.CCMAQA, a.CCMAQM,
        a.CCMAQJ, a.CCNORM, a.CCLRFF, a.CCHAFF, a.CC3CFF, a.CCLRFA, a.CCHAFA, a.CCEXPL, a.CCNEXP, a.CCEMBP, a.CCPDSE,
        a.CCMOD, a.CCECH, a.CCLE, a.CCART, a.CCREL, a.CCFACT, a.CCADEV, a.CCEDIT, a.CCEDIQ, a.CCOP10, a.CCSTA1, a.CCSTA2, a.CCSTA3,
        a.CCPXCE, a.CCOPT9, a.CCDMADC, a.CCDCONF, a.CCOP13, a.CCNCAH, a.CCNCAR, a.CCNEXL
        """;

    public async Task<EnteteDossierSaisie?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await LireAsync(cnx, null, Bib, societe, numero, cle, representant, ct);
    }

    private static async Task<EnteteDossierSaisie?> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero,
        string cle, int? representant, CancellationToken ct)
    {
        object?[] p = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT {Colonnes}
            FROM {b}.AB001 a
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.RGEN AND c.RCLI = a.RCLI
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, p);
        if (!await rd.ReadAsync(ct)) return null;
        return Lire(rd);
    }

    internal static EnteteDossierSaisie Lire(DbDataReader rd)
    {
        int? N(int i) => rd.Entier(i) is var v && v != 0 ? v : null;
        long? L(int i) => rd.Nombre(i) is var v && v != 0 ? (long)v : null;
        decimal? D(int i) => rd.Nombre(i) is var v && v != 0 ? v : null;
        DateOnly? Date(int i) => BaseDb2.Date(rd.Entier(i), rd.Entier(i + 1), rd.Entier(i + 2));
        return new EnteteDossierSaisie
        {
            Numero = rd.Entier(0), Cle = rd.Texte(1), Type = rd.Texte(2) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple,
            CompteGeneral = rd.Entier(3), CompteClient = rd.Entier(4), NomClient = rd.Texte(5), Enseigne = rd.Texte(6),
            Categorie = rd.Texte(7), SousCategorie = rd.Texte(8), DateDossier = Date(9), Modele = rd.Entier(12), Solde = rd.Texte(13) != "",
            InterlocuteurObligatoire = rd.Texte(14) == "O", PoidsObligatoire = rd.Texte(15) == "O",
            Designation1 = rd.Texte(16), Designation2 = rd.Texte(17), Quantite = (long)rd.Nombre(18), QuantiteTolerance = L(19),
            PourcentageTolerance = D(20), ReferenceImprime = rd.Texte(21), Devis = N(22), VersionDevis = rd.Entier(22) == 0 ? null : rd.Entier(23),
            HypotheseDevis = rd.Entier(22) == 0 ? null : rd.Entier(24), DossierPrecedent = N(25), CleDossierPrecedent = rd.Texte(26),
            DossierMere = N(27), CleDossierMere = rd.Texte(28),
            DateLivraison = Date(29), SemaineLivraison = N(32), AnneeLivraison = N(33),
            Heure = SaisieEnteteDossierService.HeureTexte(rd.Nombre(34)), EnlevementOuLivraison = rd.Texte(35),
            Port = rd.Texte(36), NbLieux = N(37), AdresseLivraison = rd.Texte(38), NbFractions = N(39), EspacementMois = N(40),
            ReferenceCommande = rd.Texte(41), DateCommandeClient = Date(42), Interlocuteur = rd.Texte(45),
            CompteGeneralFacture = N(46), CompteClientFacture = N(47), Representant = N(48), TauxCommission = D(49), Prix = D(50),
            Unite = rd.Texte(51), CodeVente = rd.Texte(52), Revendeur = rd.Texte(53) == "O", AdresseArc = N(54),
            Fabricant = rd.Texte(55), TypeProduction = rd.Texte(56), MachinePrincipale = rd.Texte(57), MachineSecondaire = rd.Texte(58),
            Bat = rd.Texte(59) == "O", TypeBat = rd.Texte(60), DateBat = Date(61), Maquette = rd.Texte(64) == "O", DateMaquette = Date(65),
            Norme = rd.Texte(68), LargeurFini = D(69), HauteurFini = D(70), TroisiemeCote = D(71), LargeurOuvert = D(72), HauteurOuvert = D(73),
            ExemplaireOuPli = rd.Texte(74), NombreExemplaires = rd.Nombre(75) is var nex && nex != 0 ? (int)nex : null,
            EmballagePar = L(76), Poids = D(77),
            ModeReglement = rd.Texte(78), Echeance = N(79), Le = N(80), Arrete = N(81), Releve = rd.Texte(82),
            TypeFacturation = rd.Texte(83), AvecDevis = rd.Texte(84) == "O", EditionDossier = rd.Texte(85) == "O",
            EditionEtiquettes = rd.Texte(86) == "O", SousTraitee = rd.Texte(87) == "O",
            CodeStat1 = rd.Texte(88), CodeStat2 = rd.Texte(89), CodeStat3 = rd.Texte(90),
            PrixCession = rd.Nombre(91), BatMachine = rd.Texte(92) == "O",
            DateMiseADisposition = BaseDb2.DateAAAAMMJJ(rd.Entier(93)), DateConfirmee = BaseDb2.DateAAAAMMJJ(rd.Entier(94)),
            UneReferenceParMontage = rd.Texte(95) == "O",
            NbElements = N(96), NbElementsSupplementaires = N(97), NbLiasses = N(98),
        };
    }

    // Type de produit de la catégorie (AA0009.TTYPDT → AA0002 de la catégorie, sinon sans catégorie), comme DOS500 SPPROD
    public async Task<TypeProduitDossier?> TypeProduitAsync(int societe, string categorie, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT t.TPLBFF, t.TPLBNC, t.TPLBNL, SUBSTR(t.TPOPT1, 1, 1), SUBSTR(t.TPOPT1, 3, 1), t.ONNCAR, t.ONNLC
            FROM {b}.AA0009 c JOIN {b}.AA0002 t ON t.RSOC = c.RSOC AND t.RTYPD = c.TTYPDT AND t.RCAT IN (c.RCAT, ' ')
            WHERE c.RSOC = ? AND c.RCAT = ?
            ORDER BY CASE WHEN t.RCAT = ' ' THEN 1 ELSE 0 END
            FETCH FIRST 1 ROW ONLY
            """, ct, societe, categorie);
        if (!await rd.ReadAsync(ct)) return null;
        var d = TypeProduitDossier.ParDefaut;
        string L(int i, string defaut) => rd.Texte(i) is { Length: > 0 } v ? v : defaut;
        return new TypeProduitDossier(L(0, d.LibelleFormatFini), L(1, d.LibelleElements), L(2, d.LibelleLiasses),
            rd.Texte(3) != "N", rd.Texte(4) != "N", rd.Texte(5) != "N", rd.Texte(6) != "N");
    }

    // ------------------------------------------------------------------
    // Contrôles d'existence (R21, R25, R28)
    // ------------------------------------------------------------------
    public async Task<ReferencesDossier> VerifierAsync(int societe, EnteteDossierSaisie s, EnteteDossierSaisie avant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        async Task<bool> Existe(string sql, params object?[] v)
        {
            await using var rd = await Db2Production.Lire(cnx, null, sql, ct, v);
            return await rd.ReadAsync(ct);
        }
        Task<bool> Table(string table, string code) => Existe(
            $"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = ? AND RARG = ? AND TTAG <> '*'", societe, table, code);

        var semaineDate = s.DateLivraison is { } d ? await CreationDossierDb2.SemaineAsync(cnx, null, b, societe, d, ct) : null;
        string? typeCode = null;
        if (s.CodeVente != "")
            await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT LTYPE FROM {b}.FAC020 WHERE RSOC = ? AND RLIGNE = ?", ct, societe, s.CodeVente))
                if (await rd.ReadAsync(ct)) typeCode = rd.Texte(0);

        // Devis client (RCOUT 'C') ; « déjà passé en commande » (DETAG = '*') ne compte que pour un devis nouvellement lié
        var (devisExiste, devisCommande) = (true, false);
        if (s.Devis is > 0)
        {
            await using var rd = await Db2Production.Lire(cnx, null, $"""
                SELECT DETAG FROM {b}.D5000F WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? AND RCOUT = 'C'
                """, ct, societe, s.Devis, s.VersionDevis ?? 0, s.HypotheseDevis ?? 0);
            devisExiste = await rd.ReadAsync(ct);
            var memeDevis = s.Devis == avant.Devis && s.VersionDevis == avant.VersionDevis && s.HypotheseDevis == avant.HypotheseDevis;
            devisCommande = devisExiste && rd.Texte(0) == "*" && !memeDevis;
        }

        bool[] stats = new bool[3];
        string[] codesStat = [s.CodeStat1, s.CodeStat2, s.CodeStat3];
        for (var i = 0; i < 3; i++) stats[i] = codesStat[i] == "" || await Table($"A{i + 1}", codesStat[i]);

        return new ReferencesDossier(
            ClientFactureExiste: s.CompteClientFacture is not > 0
                || await Existe($"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, s.CompteGeneralFacture ?? 0, s.CompteClientFacture),
            RepresentantExiste: s.Representant is not > 0 || await Existe($"SELECT 1 FROM {b}.B000F WHERE RSOC = ? AND RREPR = ?", societe, s.Representant),
            FabricantExiste: s.Fabricant == "" || await Existe($"SELECT 1 FROM {b}.AI00F WHERE ACINI = ?", s.Fabricant),
            TypeProductionExiste: s.TypeProduction == "" || await Table("TP", s.TypeProduction),
            MachinePrincipaleExiste: s.MachinePrincipale == "" || await Existe($"SELECT 1 FROM {b}.C800F WHERE RSOC = ? AND RSECT = ?", societe, s.MachinePrincipale),
            MachineSecondaireExiste: s.MachineSecondaire == "" || await Existe($"SELECT 1 FROM {b}.C800F WHERE RSOC = ? AND RSECT = ?", societe, s.MachineSecondaire),
            NormeExiste: s.Norme == "" || await Existe($"SELECT 1 FROM {b}.NOR010F WHERE RSOC = ? AND NOCOD = ?", societe, s.Norme),
            TypeCodeVente: typeCode,
            UniteExiste: s.Unite == "" || await Existe($"SELECT 1 FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND RARG = ? AND TTAG <> '*'", societe, s.Unite),
            ModeReglementExiste: s.ModeReglement == "" || await Table("RG", s.ModeReglement),
            AdresseArcExiste: s.AdresseArc is not > 0 || await Existe(
                $"SELECT 1 FROM {b}.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND ALNLIG = ? AND ALTAG <> '*'",
                societe, s.CompteGeneral, s.CompteClient, s.AdresseArc),
            DevisExiste: devisExiste, DevisDejaCommande: devisCommande,
            DossierPrecedentExiste: s.DossierPrecedent is not > 0 || await Existe(
                $"SELECT 1 FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, s.DossierPrecedent, s.CleDossierPrecedent),
            DossierMereValide: s.DossierMere is not > 0 || await Existe(
                $"SELECT 1 FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ? AND CCTYPC IN ('1', '2')", societe, s.DossierMere, s.CleDossierMere),
            SemaineExiste: s.SemaineLivraison is not > 0
                || await Existe($"SELECT 1 FROM {b}.D300F WHERE RSOC = ? AND RAN = ? AND RSEM = ?", societe, s.AnneeLivraison ?? 0, s.SemaineLivraison),
            SemaineDeLaDate: semaineDate, CodesStatExistent: stats);
    }

    // ------------------------------------------------------------------
    // Modification (SPVAL de DOS500 en option 02), en une transaction ; null si l'en-tête a changé depuis sa lecture
    // ------------------------------------------------------------------
    public async Task<IReadOnlyList<string>?> ModifierAsync(int societe, string profil, EnteteDossierSaisie s, EnteteDossierSaisie lu,
        Func<EnteteDossierSaisie, string> empreinte, CancellationToken ct)
    {
        var b = Bib;
        var infos = new List<string>();
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            // Verrou de la ligne pour la durée de la transaction, puis relecture et comparaison avec la lecture de l'écran
            await using (var cmd = Db2Production.Commande(cnx, tx, $"UPDATE {b}.AB001 SET CCDES1 = CCDES1 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                             [societe, s.Numero, lu.Cle]))
                await cmd.ExecuteNonQueryAsync(ct);
            var actuel = await LireAsync(cnx, tx, b, societe, s.Numero, lu.Cle, null, ct);
            if (actuel is null || empreinte(actuel) != s.Empreinte || actuel.Solde)
            {
                await tx.RollbackAsync(ct);
                return null;
            }

            var colonnes = ColonnesEcrites(s);
            await using (var cmd = Db2Production.Commande(cnx, tx,
                             $"UPDATE {b}.AB001 SET {string.Join(", ", colonnes.Select(c => c.Colonne + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                             [.. colonnes.Select(c => c.Valeur), societe, s.Numero, lu.Cle]))
                await cmd.ExecuteNonQueryAsync(ct);

            var maintenant = DateTime.Now;
            var heure = maintenant.Hour * 10000 + maintenant.Minute * 100 + maintenant.Second;

            // Journal NEG100E, ligne 0 du dossier (R36) : quantité, prix, unité, représentant ou type changés
            if ((actuel.Quantite ?? 0) != (s.Quantite ?? 0) || (actuel.Prix ?? 0) != (s.Prix ?? 0) || actuel.Unite != s.Unite
                || (actuel.Representant ?? 0) != (s.Representant ?? 0))
                await using (var cmd = Db2Production.Commande(cnx, tx, $"""
                    INSERT INTO {b}.NEG100E (RSOC, RDOSS, DNDCLE, DNNLIG, ANCART, ANCND, ANCQTE, ANCPUS, ANCUV, ANCPXC, DNART, DNIND, DNQTEC,
                        DNPUS, DNUV, DNPXCE, DEDTMO, DEDTHE, DETYMO, DETRAI, DEPROF, ANCREP, DNREP, ANCTYC, DNTYPC)
                    VALUES (?, ?, ?, 0, ' ', ' ', ?, ?, ?, ?, ' ', ' ', ?, ?, ?, ?, ?, ?, 'M', 'N', ?, ?, ?, ?, ?)
                    """, [societe, s.Numero, lu.Cle, actuel.Quantite ?? 0, actuel.Prix ?? 0m, actuel.Unite, actuel.PrixCession,
                        s.Quantite ?? 0, s.Prix ?? 0m, s.Unite, actuel.PrixCession, BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant)), heure,
                        profil.ToUpperInvariant(), actuel.Representant ?? 0, s.Representant ?? 0, Type(actuel.Type), Type(s.Type)]))
                    await cmd.ExecuteNonQueryAsync(ct);

            // Devis lié (R42) : l'ancien n'est plus « passé en commande », le nouveau l'est (devis client seulement)
            if (actuel.Devis != s.Devis || actuel.VersionDevis != s.VersionDevis || actuel.HypotheseDevis != s.HypotheseDevis)
            {
                if (actuel.Devis is > 0)
                    await DemarquerDevisAsync(cnx, tx, b, societe, actuel, ct);
                if (s.Devis is > 0)
                    await MarquerDevisAsync(cnx, tx, b, societe, s, "*", ct);
            }

            // Date de fin de fabrication des articles (R47) : ceux qui avaient l'ancienne date de livraison suivent la nouvelle ;
            // ÉCART : les autres sont gardés et signalés (DOS500 demandait confirmation dans la fenêtre DOS50006)
            if (s.Type == TypeDossier.Of && actuel.DateLivraison is { } ancienne && s.DateLivraison is { } nouvelle && ancienne != nouvelle)
            {
                await using (var cmd = Db2Production.Commande(cnx, tx, $"""
                    UPDATE {b}.AB0020 SET LADTFF = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LADTFF = ? AND LASOLD <> 'O'
                    """, [BaseDb2.AAAAMMJJ(nouvelle), societe, s.Numero, lu.Cle, BaseDb2.AAAAMMJJ(ancienne)]))
                    await cmd.ExecuteNonQueryAsync(ct);
                await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                    SELECT COUNT(*) FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LADTFF <> ? AND LASOLD <> 'O'
                    """, ct, societe, s.Numero, lu.Cle, BaseDb2.AAAAMMJJ(nouvelle)))
                    if (await rd.ReadAsync(ct) && rd.Entier(0) > 0)
                        infos.Add($"{rd.Entier(0)} article(s) à fabriquer gardent leur propre date de fin de fabrication.");
            }

            // Historique DOS040 (R38) : seulement pour un dossier antérieur au jour, comme DOS500. La clé de DOS040 (dossier, date,
            // heure à la seconde) est unique : un second enregistrement dans la même seconde n'ajoute pas de ligne
            if (s.DateDossier is { } dd && dd < DateOnly.FromDateTime(maintenant))
                await using (var cmd = Db2Production.Commande(cnx, tx, $"""
                    INSERT INTO {b}.DOS040 (RSOC, RDOSS, HICLE, HIGEN, HICLI, HIINAM, HITYPM, HIDTMA, HIDTMM, HIDTMJ, HIHEUR)
                    SELECT CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), CAST(? AS NUMERIC(6, 0)),
                           CAST(? AS NUMERIC(7, 0)), CAST(? AS CHAR(3)), 'EN', CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(2, 0)),
                           CAST(? AS NUMERIC(2, 0)), CAST(? AS NUMERIC(6, 0))
                    FROM SYSIBM.SYSDUMMY1
                    WHERE NOT EXISTS (SELECT 1 FROM {b}.DOS040 WHERE RSOC = ? AND RDOSS = ? AND HICLE = ? AND HIDTMA = ? AND HIDTMM = ?
                                      AND HIDTMJ = ? AND HIHEUR = ?)
                    """, [societe, s.Numero, lu.Cle, s.CompteGeneral, s.CompteClient, s.Fabricant, maintenant.Year, maintenant.Month,
                        maintenant.Day, heure, societe, s.Numero, lu.Cle, maintenant.Year, maintenant.Month, maintenant.Day, heure]))
                    await cmd.ExecuteNonQueryAsync(ct);

            // Marqueurs Direct Planning (R39) et agenda BAT / maquette d'une commande simple (R48)
            await MarqueursAgendaDb2.MarqueursAsync(cnx, tx, b, societe, s, lu.Cle, maintenant, ct);
            static int Date(bool coche, DateOnly? d) => coche && d is { } x ? BaseDb2.AAAAMMJJ(x) : 0;
            var (batAvant, batApres) = (Date(actuel.Bat, actuel.DateBat), Date(s.Bat, s.DateBat));
            var (maqAvant, maqApres) = (Date(actuel.Maquette, actuel.DateMaquette), Date(s.Maquette, s.DateMaquette));
            if (s.Type == TypeDossier.CommandeSimple && (batAvant != batApres || maqAvant != maqApres)
                && await MarqueursAgendaDb2.ContexteAgendaAsync(cnx, tx, b, societe, s, ct) is { } agenda)
            {
                await MarqueursAgendaDb2.AgendaAsync(cnx, tx, b, societe, s, lu.Cle, agenda, "9001", batAvant, batApres, profil, maintenant, ct);
                await MarqueursAgendaDb2.AgendaAsync(cnx, tx, b, societe, s, lu.Cle, agenda, "9002", maqAvant, maqApres, profil, maintenant, ct);
            }

            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        await AuditAsync(cnx, b, societe, profil, s.Numero, lu.Cle, "MO");
        return infos;
    }

    private static string Type(TypeDossier t) => t == TypeDossier.Of ? "2" : "1";

    // L'ancien devis n'est plus « passé en commande » que si aucun autre dossier ne le lie encore (l'AB001 modifié ne le lie plus)
    private static async Task DemarquerDevisAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, EnteteDossierSaisie e,
        CancellationToken ct)
    {
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            UPDATE {b}.D5000F d SET DETAG = ' '
            WHERE d.RSOC = ? AND d.RDEV = ? AND d.RVERS = ? AND d.RHYPO = ? AND d.RCOUT = 'C'
              AND NOT EXISTS (SELECT 1 FROM {b}.AB001 a WHERE a.RSOC = d.RSOC AND a.CCDEV = d.RDEV AND a.CCVERS = d.RVERS AND a.CCHYP = d.RHYPO)
            """, [societe, e.Devis, e.VersionDevis ?? 0, e.HypotheseDevis ?? 0]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task MarquerDevisAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, EnteteDossierSaisie e,
        string marque, CancellationToken ct)
    {
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            UPDATE {b}.D5000F SET DETAG = ? WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? AND RCOUT = 'C'
            """, [marque, societe, e.Devis, e.VersionDevis ?? 0, e.HypotheseDevis ?? 0]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Audit EVE200 (EVE400) : hors transaction (table non journalisée), jamais bloquant ; trois essais si un autre poste a pris
    // le même n° de ligne (MAX + 1), comme l'audit des commandes
    private async Task AuditAsync(OdbcConnection cnx, string b, int societe, string profil, int numero, string cle, string type)
    {
        Exception? echec = null;
        for (var essai = 0; essai < 3; essai++)
        try
        {
            await using var cmd = Db2Production.Commande(cnx, null, $"""
                INSERT INTO {b}.EVE200 (AMLIG, RSOC, AMTYPE, AMDATE, AMPROF, AMDOSS, AMDCLE)
                SELECT COALESCE(MAX(AMLIG), 0) + 1, CAST(? AS NUMERIC(4, 0)), CAST(? AS CHAR(2)), CURRENT TIMESTAMP,
                       CAST(? AS CHAR(10)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)) FROM {b}.EVE200
                """, [societe, type, profil.ToUpperInvariant(), numero, cle]);
            await cmd.ExecuteNonQueryAsync(CancellationToken.None);
            return;
        }
        catch (Exception ex)
        {
            echec = ex;   // audit non bloquant
        }
        journal?.LogWarning(echec, "Audit EVE200 non écrit : société {Societe}, dossier {Numero}{Cle}, type {Type}, profil {Profil}",
            societe, numero, cle, type, profil);
    }

    // Colonnes AB001 écrites par la modification de l'en-tête. Prix et unité : commande simple seulement (un OF n'a pas de
    // prix de vente, R34) ; prix en monnaie de la société et de la commande identiques (ÉCART : plus de francs / euros).
    internal static List<(string Colonne, object? Valeur)> ColonnesEcrites(EnteteDossierSaisie s)
    {
        static string ON(bool v) => v ? "O" : "N";
        static int A(DateOnly? d) => d?.Year ?? 0;
        static int M(DateOnly? d) => d?.Month ?? 0;
        static int J(DateOnly? d) => d?.Day ?? 0;
        var colonnes = new List<(string, object?)>
        {
            ("CCDES1", s.Designation1), ("CCDES2", s.Designation2), ("CCQTEC", s.Quantite ?? 0), ("CCQTOL", s.QuantiteTolerance ?? 0),
            ("CCTOLP", s.PourcentageTolerance ?? 0m), ("CCRFIM", s.ReferenceImprime),
            ("CCDEV", s.Devis ?? 0), ("CCVERS", s.Devis is > 0 ? s.VersionDevis ?? 0 : 0), ("CCHYP", s.Devis is > 0 ? s.HypotheseDevis ?? 0 : 0),
            ("CCDOSP", s.DossierPrecedent ?? 0), ("CCCLEP", s.DossierPrecedent is > 0 ? s.CleDossierPrecedent : ""),
            ("CCDOSM", s.DossierMere ?? 0), ("CCCLEM", s.DossierMere is > 0 ? s.CleDossierMere : ""),
            ("CCDTLA", A(s.DateLivraison)), ("CCDTLM", M(s.DateLivraison)), ("CCDTLJ", J(s.DateLivraison)),
            ("CCDTSA", s.SemaineLivraison is > 0 ? s.AnneeLivraison ?? 0 : 0), ("CCDTSS", s.SemaineLivraison ?? 0),
            ("CCHRLV", SaisieEnteteDossierService.HeureNumerique(s.Heure)), ("CCECAL", s.EnlevementOuLivraison), ("CCPORT", s.Port),
            ("CCNBLV", s.NbLieux ?? 0), ("CCLFAC", s.AdresseLivraison), ("CCNBFR", s.NbFractions ?? 0), ("CCESPM", s.EspacementMois ?? 0),
            ("CCREFC", s.ReferenceCommande), ("CCDENA", A(s.DateCommandeClient)), ("CCDENM", M(s.DateCommandeClient)),
            ("CCDENJ", J(s.DateCommandeClient)), ("CCNINT", s.Interlocuteur),
            ("CGENF", s.CompteClientFacture is > 0 ? s.CompteGeneralFacture ?? 0 : 0), ("CCLIF", s.CompteClientFacture ?? 0),
            ("CCREP", s.Representant ?? 0), ("CCTXCO", s.TauxCommission ?? 0m), ("CCTYPV", s.CodeVente), ("CCRCVD", ON(s.Revendeur)),
            ("CCNAEA", s.AdresseArc ?? 0), ("CCINAT", s.Fabricant), ("CCOPT6", s.TypeProduction), ("CCMACP", s.MachinePrincipale),
            ("CCMACS", s.MachineSecondaire), ("CCBAT", ON(s.Bat)), ("CCOPT9", ON(s.BatMachine)), ("CCTBAT", s.TypeBat), ("CCBATA", A(s.DateBat)), ("CCBATM", M(s.DateBat)),
            ("CCBATJ", J(s.DateBat)), ("CCMAQ", ON(s.Maquette)), ("CCMAQA", A(s.DateMaquette)), ("CCMAQM", M(s.DateMaquette)),
            ("CCMAQJ", J(s.DateMaquette)), ("CCNORM", s.Norme), ("CCLRFF", s.LargeurFini ?? 0m), ("CCHAFF", s.HauteurFini ?? 0m),
            ("CC3CFF", s.TroisiemeCote ?? 0m), ("CCLRFA", s.LargeurOuvert ?? 0m), ("CCHAFA", s.HauteurOuvert ?? 0m),
            ("CCEXPL", s.ExemplaireOuPli), ("CCNEXP", s.NombreExemplaires ?? 0), ("CCEMBP", s.EmballagePar ?? 0), ("CCPDSE", s.Poids ?? 0m),
            ("CCMOD", s.ModeReglement), ("CCECH", s.Echeance ?? 0), ("CCLE", s.Le ?? 0), ("CCART", s.Arrete ?? 0), ("CCREL", s.Releve),
            ("CCFACT", s.TypeFacturation), ("CCADEV", ON(s.AvecDevis)), ("CCEDIT", ON(s.EditionDossier)), ("CCEDIQ", ON(s.EditionEtiquettes)),
            ("CCOP10", ON(s.SousTraitee)), ("CCSTA1", s.CodeStat1), ("CCSTA2", s.CodeStat2), ("CCSTA3", s.CodeStat3),
            ("CCDMADC", s.DateMiseADisposition is { } mad ? BaseDb2.AAAAMMJJ(mad) : 0),
            ("CCDCONF", s.DateConfirmee is { } conf ? BaseDb2.AAAAMMJJ(conf) : 0), ("CCOP13", ON(s.UneReferenceParMontage)),
            ("CCNCAH", s.NbElements ?? 0), ("CCNCAR", s.NbElementsSupplementaires ?? 0), ("CCNEXL", s.NbLiasses ?? 0),
        };
        if (s.Type == TypeDossier.CommandeSimple)
            colonnes.AddRange([("CCPXVE", s.Prix ?? 0m), ("CCPAVE", s.Prix ?? 0m), ("CCUNIT", s.Unite)]);
        return colonnes;
    }
}
