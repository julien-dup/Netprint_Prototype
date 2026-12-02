using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Chargement du référentiel de calcul des devis d'une société (lot S1b).
// Port des chargements de Devis2017 (AppService.LoadParametres et les Load… de ParametrageDevisRepository,
// SupportRepository, MachineRepository, MatiereRepository, SousTraitanceRepository, SocieteDB) :
// mêmes requêtes, mêmes lectures par position, même ordre de chargement (les rubriques ont besoin des règles,
// machines, matières et sous-traitances).
// Différences : SQL paramétré (« rsoc = ? ») et tables préfixées par la bibliothèque ; un chargement en échec est
// noté dans les anomalies du référentiel au lieu du journal Trace (comme LoadSafe, on continue avec le suivant).
// =====================================================================
internal sealed class ReferentielDevisDb2(IConfiguration config)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private string Bib => BaseDb2.Bibliotheque(config);

    public ReferentielDevis Charger(int societe)
    {
        var r = new ReferentielDevis(societe);
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();

        // Ordre de Devis2017 (AppService.LoadParametres)
        Etape(r, "SOP13", () => ChargerSop13(cnx, r));
        Etape(r, "ParametresGeneraux", () => ChargerParametresGeneraux(cnx, r));
        if (r.Parametre.MethodeCoefficient?.Trim() == "B") Etape(r, "DEV041F", () => ChargerCoefficientsQuantite(cnx, r));
        if (r.Parametre.MethodeCoefficient?.Trim() == "C") Etape(r, "F500F", () => ChargerTranchesMethodeC(cnx, r));
        Etape(r, "TypesProduit", () => ChargerTypesProduit(cnx, r));
        Etape(r, "UnitesVente", () => ChargerUnitesVente(cnx, r));
        Etape(r, "SousSortes", () => ChargerSousSortes(cnx, r));
        Etape(r, "MachinesImpression", () => ChargerMachinesImpression(cnx, r));
        Etape(r, "OperationsMachines", () => ChargerOperationsMachines(cnx, r));
        Etape(r, "Matieres", () => ChargerMatieres(cnx, r));
        Etape(r, "OperationsSousTraitance", () => ChargerOperationsSousTraitance(cnx, r));
        Etape(r, "ReglesCalcul", () => ChargerReglesCalcul(cnx, r));
        Etape(r, "Rubriques", () => ChargerRubriques(cnx, r));
        Etape(r, "RubriquesImpression", () => ChargerRubriquesImpression(cnx, r));
        Etape(r, "TableauxCalcul", () => ChargerTableauxCalcul(cnx, r));
        Etape(r, "TableauxRubrique", () => ChargerTableauxRubrique(cnx, r));
        Etape(r, "ControlesInterRubriques", () => ChargerControlesInterRubriques(cnx, r));
        Etape(r, "Port", () => ChargerPort(cnx, r));
        Etape(r, "MethodeGache", () => ChargerMethodeGache(cnx, r));
        Etape(r, "Plis", () => ChargerPlis(cnx, r));
        Etape(r, "Entete", () => ChargerEntete(cnx, r));
        r.ChargeLe = DateTime.Now;
        return r;
    }

    // Ex-LoadSafe : une erreur n'arrête pas le chargement des autres caches
    private static void Etape(ReferentielDevis r, string nom, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            r.Anomalie($"Erreur de chargement {nom} : {ex.Message}");
        }
    }

    // ---------- Types de pli (lot S3c-9) : AA0001, clé RSOC + RPLI + RPAGE + RORIEN ----------
    private void ChargerPlis(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT trim(RPLI), RPAGE, trim(RORIEN), trim(PILIB), PINF1C, PINDC1, PINF2C, PINDC2, PINFDE
            FROM {Bib}.AA0001 WHERE RSOC = ?
            ORDER BY RPLI, RPAGE, RORIEN
            """, r.Societe);
        var liste = new List<PliImposition>();
        while (read.Read())
            liste.Add(new PliImposition(read.GetString(0), read.GetInt32(1), read.GetString(2), read.GetString(3),
                read.GetInt32(4), read.GetInt32(5), read.GetInt32(6), read.GetInt32(7), read.GetInt32(8)));
        r.Plis = liste;
    }

    // ---------- SocieteDB.GetSOP13 ----------
    private void ChargerSop13(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"SELECT trim(SOP13) FROM {Bib}.AA0007 WHERE RSOC = ?", r.Societe);
        if (read.Read()) r.Sop13 = read.GetString(0);
    }

    // ---------- En-tête du devis (lot S3b-2, écran 1 de DEV100) ----------
    private void ChargerEntete(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        var representants = new Dictionary<int, RepresentantDevis>();
        using (var read = Lire(cnx, $"SELECT RREPR, trim(INOM), ITXCOM, ICOEF FROM {b}.B000F WHERE RSOC = ? AND ITAG = ' ' ORDER BY RREPR", r.Societe))
            while (read.Read())
                representants[read.GetInt32(0)] = new RepresentantDevis(read.GetInt32(0), read.GetString(1), read.GetDecimal(2), read.GetDecimal(3));

        // AI00L2 : fichier logique sur ACINI, fabricants seulement (ACFAB = 'O')
        var fabricants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var read = Lire(cnx, $"SELECT trim(ACINI), trim(ACNOM) FROM {b}.AI00F WHERE ACFAB = 'O' AND ACINI <> ' ' ORDER BY ACINI"))
            while (read.Read()) fabricants.TryAdd(read.GetString(0), read.GetString(1));

        // NOR010F (clé société, enseigne, code, dates de validité) : un libellé par code
        var normes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var read = Lire(cnx, $"SELECT trim(NOCOD), trim(NODES) FROM {b}.NOR010F WHERE RSOC = ? AND NOCOD <> ' ' ORDER BY NOCOD, NODATE DESC", r.Societe))
            while (read.Read()) normes.TryAdd(read.GetString(0), read.GetString(1));
        // Lot S5c : société gérée par enseigne (AA0007.SOP03 = O) : enseignes PRT320F
        Dictionary<string, string>? enseignes = null;
        using (var read = Lire(cnx, $"SELECT trim(SOP03) FROM {b}.AA0007 WHERE RSOC = ?", r.Societe))
            if (read.Read() && read.GetString(0) == "O") enseignes = new(StringComparer.OrdinalIgnoreCase);
        if (enseignes is not null)
            using (var read = Lire(cnx, $"SELECT trim(RENSEI), trim(ENRS) FROM {b}.PRT320F WHERE RSOC = ? AND ENTAG <> '*' ORDER BY RENSEI", r.Societe))
                while (read.Read()) enseignes.TryAdd(read.GetString(0), read.GetString(1));
        r.Entete = new ReferentielEntete(representants, fabricants, normes) { Enseignes = enseignes };
    }

    // ---------- Port des livraisons (lot S3b-1, DEV100 SPCLAD / SPCPOR) ----------
    private void ChargerPort(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        var tranches = new int[20];
        using (var read = Lire(cnx, $"""
                   SELECT TPCH1, TPCH2, TPCH3, TPCH4, TPCH5, TPCH6, TPCH7, TPCH8, TPCH9, TPCH10,
                          TPCH11, TPCH12, TPCH13, TPCH14, TPCH15, TPCH16, TPCH17, TPCH18, TPCH19, TPCH20
                   FROM {b}.B300F WHERE RSOC = ?
                   """, r.Societe))
            if (read.Read())
                for (var i = 0; i < 20; i++) tranches[i] = read.GetInt32(i);

        // Ordre des enregistrements : celui de la lecture séquentielle de DEV100 (B400L1, puis n° relatif)
        var baremes = new List<BaremeTransport>();
        using (var read = Lire(cnx, $"""
                   SELECT RDEP, RTRANS, trim(RDPT), RTRANC, BTBAR1, BTBAR2, BTBAR3, trim(BTUNPX), BTTAG
                   FROM {b}.B400F a WHERE RSOC = ?
                   ORDER BY RDEP, RDPT, RTRANC, RRN(a)
                   """, r.Societe))
            while (read.Read())
                baremes.Add(new BaremeTransport(read.GetInt32(0), read.GetInt32(1), read.GetString(2), read.GetInt32(3),
                    read.GetDecimal(4), read.GetDecimal(5), read.GetDecimal(6), read.GetString(7), read.GetString(8).Trim() == ""));

        // Transporteurs actifs (B200L1 : MTAG = ' ') et leurs frais fixes (MFRIMB)
        var frais = new Dictionary<int, decimal>();
        var noms = new Dictionary<int, string>();
        using (var read = Lire(cnx, $"SELECT RTRANS, MFRIMB, trim(MNOM) FROM {b}.B200F WHERE RSOC = ? AND MTAG = ' ' ORDER BY RTRANS", r.Societe))
            while (read.Read())
            {
                frais[read.GetInt32(0)] = read.GetDecimal(1);
                noms[read.GetInt32(0)] = read.GetString(2);
            }

        // Départements / zones géographiques (anomalie 1276) : DEV100 lit AA0008L1 (RTABLE « DP »), fichier logique sur
        // AA00080, AA00081, AA00082 et AA00083, lignes actives seulement (TTAG à blanc)
        var zones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var read = Lire(cnx, $"""
                   SELECT trim(RARG), trim(TLIB1) FROM {b}.AA00080 WHERE RSOC = ? AND RTABLE = 'DP' AND TTAG = ' '
                   UNION ALL SELECT trim(RARG), trim(TLIB1) FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'DP' AND TTAG = ' '
                   UNION ALL SELECT trim(RARG), '' FROM {b}.AA00082 WHERE RSOC = ? AND RTABLE = 'DP' AND TTAG = ' '
                   UNION ALL SELECT trim(RARG), trim(TLIB1) FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'DP' AND TTAG = ' '
                   """, r.Societe, r.Societe, r.Societe, r.Societe))
            while (read.Read()) zones.TryAdd(read.GetString(0), read.GetString(1));

        bool payantPour = false;
        using (var read = Lire(cnx, $"SELECT SOP12 FROM {b}.AA0007 WHERE RSOC = ?", r.Societe))
            if (read.Read()) payantPour = read.GetString(0).Trim() == "O";

        // AA000Y.PGPRTR : 6e caractère = méthode de poids (PGMETHP), 7e-8e = % de majoration du poids (PGPCMP)
        char methode = ' ';
        int majoration = 0;
        bool majorationRenseignee = false;
        using (var read = Lire(cnx, $"SELECT PGPRTR FROM {b}.AA000Y WHERE RSOC = ?", r.Societe))
            if (read.Read())
            {
                var prtr = read.GetString(0).PadRight(10);
                methode = prtr[5];
                majorationRenseignee = prtr.Substring(6, 2) != "  ";
                int.TryParse(prtr.Substring(6, 2).Trim(), out majoration);
            }
        r.Port = new ReferentielPort(tranches, baremes, frais, payantPour, methode, majoration, majorationRenseignee, noms, zones);
    }

    // AA000Y.PGPRTR, 5e caractère (PGMETHG) : méthode de la gâche par groupe de l'impression (revue du 09/11), lu à part
    // pour qu'une erreur sur les tables du port ne la laisse pas à sa valeur par défaut
    private void ChargerMethodeGache(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"SELECT PGPRTR FROM {Bib}.AA000Y WHERE RSOC = ?", r.Societe);
        if (read.Read()) r.RetirationDeduiteDeLaGache = read.GetString(0).PadRight(10)[4] == '2';
    }

    // ---------- ParametrageDevisRepository.LoadParametresGeneraux ----------
    private void ChargerParametresGeneraux(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT A.SNOMC, D.CFTYPE, D.CKFG1, D.CKFG2, D.CKFG3, D.CKFG4,
                   D.CKFG5, D.CKMA1, D.CKMA2, D.CKMA3, D.CKMA4, D.CKMA5, D.CFMA,
                   D.CFAD, D.CFRSTO, D.CFRFIN, D.TRP, D.TCM, D.CFOPT3, A.SOP15
            FROM {b}.aa0007 a JOIN {b}.aa000y b ON a.rsoc = b.rsoc JOIN {b}.aa000z d ON a.rsoc = d.rsoc
            WHERE a.rsoc = ?
            """, r.Societe);
        var p = new ParametresGeneraux();
        r.Parametre = p;
        if (!read.Read()) return;
        p.NomSociete = read.GetString(0).Trim();
        p.MethodeCoefficient = read.GetString(1);
        p.TauxFGPapierOuMethodeB = read.GetDecimal(2);
        p.TauxFGMainOeuvre = read.GetDecimal(3);
        p.TauxFGMachine = read.GetDecimal(4);
        p.TauxFGSousTraitance = read.GetDecimal(5);
        p.TauxFGMatiere = read.GetDecimal(6);
        p.TauxPVMini = read.GetDecimal(7);
        p.TauxPVConseille = read.GetDecimal(8);
        p.MajorationCR60 = read.GetDecimal(9);
        p.MajorationCR90 = read.GetDecimal(10);
        p.MajorationCR120 = read.GetDecimal(11);
        p.TauxManutention = read.GetDecimal(12);
        p.MontantFraisDossier = read.GetDecimal(13);
        p.TauxFraisStockageParMois = read.GetDecimal(14);
        p.TauxFraisFinanciersParMois = read.GetDecimal(15);

        // TRP : 10 ratios « 9,99 » ; TCM : 10 taux de commission « 99,99 » (Devis2017 ignorait une zone mal formée)
        var rat = read.GetString(16);
        var com = read.GetString(17);
        try
        {
            for (var i = 0; i < 10; i++)
                p.ratiosPV100[i] = decimal.Parse(rat.Substring(i * 3, 1) + ',' + rat.Substring(i * 3 + 1, 2), Fr);
            for (var i = 0; i < 10; i++)
                p.tauxCommission[i] = decimal.Parse(com.Substring(i * 4, 2) + ',' + com.Substring(i * 4 + 2, 2), Fr);
        }
        catch (Exception)
        {
            r.Anomalie("Ratios PV / taux de commission (AA000Z.TRP / TCM) mal formés");
        }
        // Lot S5d : coefficients de marge par défaut des postes (F17), zones étendues de CFOPT3
        if (!MargesPostes.LireParametres(read.GetString(18), p))
            r.Anomalie("Coefficients de marge des postes (AA000Z CMPMAT / CMPTRA / TVP / TMP / TVS / TMS) mal formés");
        // Lot S5f : méthode B
        p.CoefficientsStockage = MethodesPied.LireCoefficientsStockage(read.GetString(18));
        p.PrixCession = read.GetString(19).Trim() == "O";
    }

    // ---------- Lot S5f : DEV041F, coefficients de majoration « quantité juste » (méthode B, SPCMAJ) ----------
    private void ChargerCoefficientsQuantite(OdbcConnection cnx, ReferentielDevis r)
    {
        var colonnes = string.Join(", ", Enumerable.Range(1, 10).Select(i => i < 10 ? $"CQQTE{i}" : "CQQT10")
            .Concat(Enumerable.Range(1, 10).Select(i => i < 10 ? $"CQCOE{i}" : "CQCO10")));
        using var read = Lire(cnx, $"SELECT trim(RTYPD), trim(RCAT), trim(RSCAT), {colonnes} FROM {Bib}.DEV041F WHERE RSOC = ?", r.Societe);
        var liste = new List<CoefficientsQuantite>();
        while (read.Read())
            liste.Add(new CoefficientsQuantite(read.GetString(0), read.GetString(1), read.GetString(2),
                [.. Enumerable.Range(3, 10).Select(read.GetDecimal)], [.. Enumerable.Range(13, 10).Select(read.GetDecimal)]));
        r.CoefficientsQuantite = liste;
    }

    // ---------- Lot S5f : F500F, tranches de la méthode C (fichier décrit dans le programme : clé 8 car. + zone) ----------
    private void ChargerTranchesMethodeC(OdbcConnection cnx, ReferentielDevis r)
    {
        var soc = r.Societe.ToString("D4");
        using var read = Lire(cnx, $"SELECT * FROM {Bib}.F500F");
        var liste = new List<(string, string)>();
        while (read.Read())
        {
            var cle = read.GetString(0);
            if (cle.StartsWith(soc, StringComparison.Ordinal)) liste.Add((cle, read.GetString(1)));
        }
        r.TranchesMethodeC = liste;
    }

    // ---------- ParametrageDevisRepository.LoadUnitesVente ----------
    private void ChargerUnitesVente(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT trim(RARG), trim(TLIB1), TNUM FROM {Bib}.aa00083
            WHERE rsoc = ? AND RTABLE = 'UV' AND TTAG = ' '
            ORDER BY RARG
            """, r.Societe);
        var liste = new List<UniteVente>();
        while (read.Read())
        {
            liste.Add(new UniteVente
            {
                Id = read.GetString(0),
                Designation = read.GetString(1),
                DiviseurQuantite = read.GetInt32(2),
                Autout = read.GetInt32(2) == 999999999,
            });
        }
        r.UnitesVente = liste;
    }

    // ---------- ParametrageDevisRepository.LoadTypesProduit ----------
    private void ChargerTypesProduit(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT RTYPD, TPLIB, trim(RCAT), TPEPAI, TPGACA,
                   substr(tpopt1, 4, 1), substr(tpopt1, 5, 1),
                   VDFFXM, TPMILL,
                   TPMACU, TPLBFF, TPLBNC, substr(tpopt1, 2, 1), substr(tpopt1, 1, 1), ONCODH, VDCODH, ONNCAH, ONNCAR, substr(tpopt1, 3, 1),
                   vdidem, vaidem, vdnbpa, vanbpa, vdtypl, vatypl, vdprov, vdclal, vdport, vdlieu, vdfrac, vdmois, ongach, vdfoub,
                   onexpl, oncaro, onnlc, trim(tplbnl), substr(tpopt1, 7, 1), TPELMT, TPFGPA, ONNCAS, trim(TPLBCA),
                   substr(tpopt1, 10, 1)
            FROM {Bib}.aa0002
            WHERE rsoc = ?
            ORDER BY Rtypd, RCAT
            """, r.Societe);
        var liste = new List<TypeProduit>();
        while (read.Read())
        {
            var tp = new TypeProduit();
            tp.Id = read.GetString(0);
            tp.categorie = read.GetString(2);
            tp.Designation = read.GetString(1);
            tp.SaisieEpaisseur = read.GetString(3) == "O";
            tp.CalculGacheAutomatique = read.GetString(4) == "O";
            tp.MethodeImposition = read.GetString(5);
            tp.PresentationElement = read.GetString(6);
            tp.FraisFixesMultiplies = read.GetString(7) == "O";
            tp.GacheMillePlus = read.GetString(8) == "O";
            tp.PourcentageMacule = read.GetInt32(9);
            tp.libelleFormatFini = read.GetString(10);
            tp.libelleElements = read.GetString(11);
            tp.AfficheSensEnroulement = read.GetString(12) == "O";
            tp.AfficheFormatOuvert = read.GetString(13) == "O";
            tp.AfficheCodeHauteur = read.GetString(14) == "O";
            tp.UniteHauteurParDefaut = read.GetString(15);
            tp.AfficheNombreCahier = read.GetString(16) == "O";
            tp.AfficheNombreCarbone = read.GetString(17) == "O";
            tp.Affiche3emeCote = read.GetString(18) == "O";
            // Recette du 13/11, comme DEV100 (l. 6519-6527, écran DEV100FM, indicateurs 77 à 79) : VD* = indicateur
            // (« N » = zone masquée à l'écran des éléments), VA* = valeur par défaut (E4IDEM, E4PAGE, E4PLI).
            // Le portage de Devis2017 les avait inversés (comme la classe WinDev cTypeProduit avant son « sprint 9 »).
            tp.AfficheElementsIdentiques = read.GetString(19).Trim() != "N";
            int.TryParse(read.GetString(20).Trim(), out var nbEltId);
            tp.NombreElementsIdentiquesDefaut = nbEltId;
            tp.AfficheNombrePages = read.GetString(21).Trim() != "N";
            int.TryParse(read.GetString(22).Trim(), out var nbPages);
            tp.NombrePagesDefaut = nbPages;
            tp.AfficheTypePli = read.GetString(23).Trim() != "N";
            tp.TypePliParDefaut = read.GetString(24).Trim();
            tp.ProvenanceDefaut = read.GetString(25);
            tp.EnlevementAlivrerDefaut = read.GetString(26);
            tp.TypePortDefaut = read.GetString(27);
            tp.NombreLieuDefaut = read.GetInt32(28);
            tp.NombreFractionsLivraisonDefaut = read.GetInt32(29);
            tp.NombreMoisDefaut = read.GetInt32(30);
            tp.AfficheGacheVariable = read.GetString(31) == "O";
            tp.FeuilleOuBobineDefaut = read.GetString(32).Trim();
            tp.AfficheExemplairePli = read.GetString(33) != "N";   // DEV100 : protégé seulement si 'N'
            tp.AfficheCaroll = read.GetString(34) != "N";
            tp.AfficheLiassesCarnet = read.GetString(35) != "N";
            tp.libelleLiasses = read.GetString(36);
            tp.SansControleElements = read.GetString(37) == "7";
            tp.ControleOutil = read.GetString(42).Trim();   // recette du 27/11 : TPTOUT (10e car. de TPOPT1)
            tp.FondPerduDansBord = read.GetString(38).Trim() == "O";   // lot S3c-7 : TPELMT
            tp.FraisGenerauxPapierClient = read.GetString(39).Trim() != "N";   // TPFGPA (revue du 09/11)
            // Recette du 19/11 (Dennis) : zone « cahiers à assembler » du façonnage (DENRCA) : masquée si ONNCAS = 'N' (*IN88),
            // libellé TPLBCA (« cadence chaîne (nb cents/h) » chez GRAPHIDECOR)
            tp.AfficheCahiersAssembler = read.GetString(40).Trim() != "N";
            tp.libelleCahiersAssembler = read.GetString(41);
            liste.Add(tp);
        }
        r.TypesProduit = liste;
    }

    // ---------- SupportRepository.LoadSousSortes ----------
    private void ChargerSousSortes(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT trim(rsorte), trim(rssort), trim(a.tlib1), trim(b.tlib1), tnorm, tnatsu, tignor
            FROM {b}.aa00081 a JOIN {b}.ae0004 b
                 ON a.rsoc = b.rsoc AND a.rtable = 'SP' AND a.rarg = b.rsorte AND a.ttag = ' '
            WHERE a.rsoc = ? AND b.ttag = ' '
            ORDER BY rsorte, rssort
            """, r.Societe);
        var liste = new List<SousSorte>();
        var savSorte = string.Empty;
        var sorte = new Sorte();
        while (read.Read())
        {
            if (read.GetString(0) != savSorte)
            {
                sorte = new Sorte { code = read.GetString(0), nom = read.GetString(2) };
                savSorte = read.GetString(0);
            }
            // Recette du 19/11 : norme de la sous-sorte (TNORM) et « ignorer la norme » (TIGNOR) pour le contrôle 2407
            liste.Add(new SousSorte { code = read.GetString(1), nom = read.GetString(3), natureSupport = read.GetInt32(5), sorte = sorte,
                CodeNorme = read.GetString(4).Trim(), IgnorerNorme = read.GetString(6).Trim() == "O" });
        }
        // Sorte spéciale « * » (sans papier)
        liste.Add(new SousSorte { code = string.Empty, nom = "sans", natureSupport = 0, sorte = new Sorte { code = "*", nom = "sans" } });
        r.SousSortes = liste;
    }

    // ---------- MachineRepository.LoadMachinesImpression ----------
    private void ChargerMachinesImpression(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT A.RSECT, trim(A.RSLIB), A.RSLB6, A.RSATE, cast(B.MTTYPE as int), B.MTPOUM,
                   B.MTLRMI, b.mtHAMI, B.MTLRMX, b.mthamx, B.MTLRFT, B.MTHAFT,
                   B.MTPRPI, B.MTFIPR, B.MTBOFL,
                   MTGRM1, MTGRM2, MTGRM3, MTGRM4, MTGRM5, MTGRM6,
                   MTqte1, MTqte2, MTqte3, MTqte4, MTqte5, MTqte6,
                   mtpc1, mtpc2, mtpc3, mtpc4, mtpc5, mtpc6, mtpc7, mtpc8, mtpc9, mtpc10,
                   mtpc11, mtpc12, mtpc13, mtpc14, mtpc15, mtpc16, mtpc17, mtpc18, mtpc19, mtpc20,
                   mtpc21, mtpc22, mtpc23, mtpc24, mtpc25, MTROVO, MTGRX, MTPASS, MTDVLT,
                   MTDVA1, MTDVA2, MTDVA3, MTDVA4, MTDVA5, MTDVA6, MTDVA7, MTDVA8,
                   MTGRX1, MTGRX2, MTGRX3, MTGRX4, MTGRX5, MTGRX6, MTGRX7, MTGRX8, MTDVAM, MTDVAX
            FROM {b}.c800f a JOIN {b}.aa000j b ON a.rsoc = b.rsoc AND a.rsect = b.rsect AND mttype <> ' '
            WHERE a.rsoc = ? AND A.RSMCHT = 'O' AND A.RSTAG = ' '
            ORDER BY rsect
            """, r.Societe);
        var liste = new List<MachineImpression>();
        while (read.Read())
        {
            var machine = new MachineImpression();
            machine.Id = read.GetString(0);
            machine.Nom = read.GetString(1);
            machine.NomCourt = read.GetString(2);
            machine.Atelier = read.GetString(3);
            machine.Type = (TypeMachineImpression)read.GetInt32(4);
            machine.FormatMiniSupport = new FormatBase(read.GetDecimal(6), read.GetDecimal(7), FormatBase.UNITEMM);
            machine.FormatMaxiSupport = new FormatBase(read.GetDecimal(8), read.GetDecimal(9), FormatBase.UNITEMM);
            machine.FormatMaxiImpression = new FormatBase(read.GetDecimal(10), read.GetDecimal(11), read.GetString(5));
            machine.PriseDePince = read.GetInt32(12);
            machine.FinDePression = read.GetInt32(13);
            machine.BordDeFeuille = read.GetInt32(14);
            machine.RectoVersoEnUnPassage = read.GetString(52) == "O";
            machine.NombreDeGroupes = read.GetInt32(53);
            machine.PlusieursPassages = read.GetString(54).Trim() != "N";
            machine.Developpement = read.GetInt32(55);
            machine.DeveloppementsAuto = [.. Enumerable.Range(56, 8).Select(read.GetInt32)];          // lot S3c-5
            machine.GroupesMaxiDeveloppement = [.. Enumerable.Range(64, 8).Select(read.GetInt32)];
            machine.CodeHauteur = PoucesDevis.Code(read.GetString(5));                                  // lot S3c-8
            machine.DeveloppementMini = read.GetInt32(72);
            machine.DeveloppementMaxi = read.GetInt32(73);
            machine.grammages = [.. Enumerable.Range(15, 6).Select(read.GetInt32)];
            machine.quantites = [.. Enumerable.Range(21, 6).Select(read.GetInt32)];
            machine.abattements = [.. Enumerable.Range(27, 25).Select(read.GetInt32)];
            liste.Add(machine);
        }
        r.MachinesImpression = liste;
    }

    // ---------- MachineRepository.LoadOperationsMachines ----------
    // Revue du 09/11 : toutes les opérations actives (CALO de DEV100 lit C800L1, D000L1, D100L1 sans autre filtre) ; Devis2017
    // ne gardait que les natures C, T, A, L et les opérations des modèles de rubriques : une ligne d'une autre nature
    // (I à la société 11 : « Décalage préparation ») n'était pas calculée et comptait 0 € dans le prix
    private void ChargerOperationsMachines(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT A.RSECT, trim(A.RSLIB), A.RSLB6, A.RSATE, B.ROPE, trim(c.olib), c.olib6,
                   otypfr, B.SOPRMA, B.SOPRMO, B.SOTPST, B.SOCAST,
                   B.SOTPMI, trim(B.SOCOMM), B.SOGACH, B.SOGACF, SOSEQF, A.RSMARG
            FROM {b}.c800f a
            JOIN {b}.d100f b ON a.rsoc = b.rsoc AND a.rsect = b.rsect AND SOTAG = ' '
            JOIN {b}.d000f c ON b.rsoc = c.rsoc AND b.rope = c.rope AND OTAG = ' '
            WHERE a.rsoc = ? AND A.RSTAG = ' '
            ORDER BY b.rsect, b.rope
            """, r.Societe);
        var liste = new List<OperationMachine>();
        var savSect = string.Empty;
        var section = new Section();
        while (read.Read())
        {
            if (read.GetString(0) != savSect)
            {
                section = new Section { Id = read.GetString(0), Nom = read.GetString(1), NomCourt = read.GetString(2), Atelier = read.GetString(3),
                    Marge = read.GetDecimal(17) };
                savSect = read.GetString(0);
            }
            var ope = new OperationMachine();
            ope.section = section;
            ope.Operation = read.GetInt32(4);
            ope.Nom = read.GetString(5);
            ope.TypeFrais = read.GetString(7);
            ope.TauxHoraireMachine = read.GetDecimal(8);
            ope.TauxHoraireMO = read.GetDecimal(9);
            ope.TempsStandard = read.GetDecimal(10);
            ope.CadenceStandard = read.GetInt32(11);
            ope.TempsMini = read.GetDecimal(12);
            ope.Commentaire = read.GetString(13);
            ope.AvecGacheFixe = read.GetString(15) == "N";
            ope.AvecGacheVariable = read.GetString(14) == "N";
            ope.CadenceSurToursNets = read.GetString(14).Trim() == "O";
            ope.Sequence = read.GetInt32(16);
            liste.Add(ope);
        }
        r.OperationsMachines = liste;
    }

    // ---------- MatiereRepository.LoadMatieres ----------
    private void ChargerMatieres(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT RMATIE, trim(GNOM), GCOEF1, GPA1, GCRECD, digits(GDA1), substr(gopt03, 1, 1), GCAL, GTAG
            FROM {b}.c000f
            WHERE rsoc = ? AND GTAG IN (' ', '*')
              AND (digits(rmatie) IN (SELECT lcref FROM {b}.c50011 WHERE rsoc = ? AND lctypl = 'M')
                   OR digits(rmatie) IN (SELECT liref FROM {b}.c50021 WHERE rsoc = ? AND litypl = 'M')
                   OR gcrecd <> ' ')
            """, r.Societe, r.Societe, r.Societe);
        var liste = new List<Matiere>();
        while (read.Read())
        {
            var mat = new Matiere();
            mat.Id = read.GetInt32(0);
            mat.Nom = read.GetString(1);
            mat.Coefficient = read.GetDecimal(2);
            mat.PrixAchat = read.GetDecimal(3);
            mat.CodeRecherche = read.GetString(4);
            // CORRECTION : une date de tarif invalide (00000000…) arrêtait tout le chargement des matières dans Devis2017
            if (DateTime.TryParseExact(read.GetString(5), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                mat.DateTarif = date;
            mat.AvecGacheVariable = read.GetString(6) == "N";
            // Matière supprimée (GTAG = '*') : DEV100 la lit par C000L1 (GTAG = ' '), qui ne la trouve pas ; CALM garde alors
            // le coefficient et le prix de la ligne, et le GCAL de la dernière matière lue (imprévisible). Elle est gardée ici
            // avec sa fiche pour les lignes enregistrées, sans arrondi (CalculDev100.Calm) : mesure du 11/11 sur la société 9 (matière 000002, encre la plus utilisée,
            // supprimée aussi en production), 150 devis : 48 lignes en écart avec DEV100 sans elle, 37 avec l'arrondi, 13 sans
            mat.Supprimee = read.GetString(8) == "*";
            mat.ArrondiUnite = read.GetString(7).Trim() != "N";   // AJOUT lot S2b (GCAL)
            liste.Add(mat);
        }
        r.Matieres = liste;
    }

    // ---------- SousTraitanceRepository.LoadOperationsSousTraitance ----------
    private void ChargerOperationsSousTraitance(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        // Lot sous-traitance : fournisseurs actifs (B500F), y compris sans lien AZ00F (sous-traitance non codée 999)
        var fournisseurs = new Dictionary<int, Fournisseur>();
        using (var rf = Lire(cnx, $"SELECT RFOURN, trim(PMOT), trim(PRS), PTELEP, PEMAIL FROM {b}.b500f WHERE rsoc = ? AND ptag = ' ' ORDER BY RFOURN", r.Societe))
            while (rf.Read())
                fournisseurs[rf.GetInt32(0)] = new Fournisseur
                {
                    Id = rf.GetInt32(0), MotDirecteur = rf.GetString(1), RaisonSociale = rf.GetString(2),
                    Telephone = rf.GetString(3), Email = rf.GetString(4),
                };
        r.FournisseursSousTraitance = [.. fournisseurs.Values];
        using var read = Lire(cnx, $"""
            SELECT A.RFOURN, trim(A.PMOT), trim(A.PRS), A.PTELEP, A.PEMAIL, B.ROPE, trim(B.HLIB),
                   B.HPRFIX, B.HPRPRO, B.HQTEPR, trim(c.olib), c.olib6, otypfr, HOPT01
            FROM {b}.b500f a
            JOIN {b}.az00f b ON a.rsoc = b.rsoc AND a.rfourn = b.rfourn AND HTAG = ' '
            JOIN {b}.d000f c ON b.rsoc = c.rsoc AND b.rope = c.rope AND OTAG = ' '
            WHERE a.rsoc = ? AND ptag = ' '
            ORDER BY a.rfourn, b.rope
            """, r.Societe);
        var liste = new List<OperationSousTraitance>();
        var savFrn = 0;
        var frn = new Fournisseur();
        while (read.Read())
        {
            if (read.GetInt32(0) != savFrn)
            {
                frn = fournisseurs.TryGetValue(read.GetInt32(0), out var connu) ? connu : new Fournisseur
                {
                    Id = read.GetInt32(0), RaisonSociale = read.GetString(2), MotDirecteur = read.GetString(1),
                    Telephone = read.GetString(3), Email = read.GetString(4),
                };
                savFrn = read.GetInt32(0);
            }
            var ope = new OperationSousTraitance();
            ope.fournisseur = frn;
            ope.Operation = read.GetInt32(5);
            ope.Nom = read.GetString(6);
            ope.TypeFrais = read.GetString(12);
            ope.PrixFixe = read.GetDecimal(7);
            ope.PrixProp = read.GetDecimal(8);
            ope.QuantiteProp = read.GetDecimal(9);
            ope.Commentaire = read.GetString(13);
            ope.AvecGacheVariable = read.GetString(13) == "N";   // tel quel dans Devis2017 (HOPT01)
            liste.Add(ope);
        }
        r.OperationsSousTraitance = liste;
    }

    // ---------- ParametrageDevisRepository.LoadReglesCalcul ----------
    private void ChargerReglesCalcul(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT RREGLE, trim(CCLIB),
                   -- CORRECTION (lot S2b) : Devis2017 inversait CCMLEX et CCMLNT (MetrageElement = 2, MetrageEntete = 5)
                   CASE WHEN CCQTEX = 'O' THEN 1 WHEN CCMLEX = 'O' THEN 5 WHEN ccNTRT = 'O' THEN 4 WHEN CCNTRE = 'O' THEN 3
                        WHEN CCMLNT = 'O' THEN 2 WHEN CCNFP = 'O' THEN 6 WHEN cccond = 'O' THEN 7 ELSE 0 END AS base,
                   CASE WHEN ccsp = 'S' AND ccsfmt = '1' THEN 1 WHEN ccsp = 'S' AND ccsfmt = '2' THEN 2
                        WHEN ccsp = 'S' AND ccsfmt = '3' THEN 3 WHEN ccsp = 'S' AND ccsfmt = '4' THEN 4
                        WHEN ccsp = 'S' AND ccsfmt = '5' THEN 5 WHEN ccsp = 'S' AND ccsfmt = '6' THEN 6 ELSE 0 END AS baseSurface,
                   CASE WHEN ccsp = 'P' AND ccsfmt = '1' THEN 1 WHEN ccsp = 'P' AND ccsfmt = '2' THEN 2
                        WHEN ccsp = 'P' AND ccsfmt = '3' THEN 3 WHEN ccsp = 'P' AND ccsfmt = '4' THEN 4
                        WHEN ccsp = 'P' AND ccsfmt = '5' THEN 5 WHEN ccsp = 'P' AND ccsfmt = '6' THEN 6 ELSE 0 END AS basePoids,
                   CCFFM, CCNBR, trim(CCNBRP), CCTPU, trim(CCTPUP),
                   CCCAD, trim(CCCADP), CCQTE, trim(CCQTEP), CCDIV, trim(CCDIVP), CCTAB, CCOMS, CCABAC
            FROM {Bib}.aa000e
            WHERE rsoc = ? AND ccTAG = ' '
            ORDER BY RREGLE
            """, r.Societe);
        var liste = new List<RegleCalcul>();
        while (read.Read())
        {
            var regle = new RegleCalcul();
            regle.Id = read.GetString(0);
            regle.Nom = read.GetString(1);
            regle.typeBase = (TypeBase)read.GetInt32(2);
            regle.typeBaseSurface = (TypeBaseSurfacePoids)read.GetInt32(3);
            regle.typeBasePoids = (TypeBaseSurfacePoids)read.GetInt32(4);
            regle.ProportionnelElementsIdentiques = read.GetString(5) == "O";
            regle.UtilisationNombre = read.GetString(6) == "O";
            regle.PrecalculNombre = read.GetString(7);
            regle.UtilisationTemps = read.GetString(8) == "O";
            regle.PrecalculTemps = read.GetString(9);
            regle.UtilisationCadence = read.GetString(10) == "O";
            regle.PrecalculCadence = read.GetString(11);
            regle.UtilisationQuantite = read.GetString(12) == "O";
            regle.PrecalculQuantite = read.GetString(13);
            regle.UtilisationDiviseur = read.GetString(14) == "O";
            regle.PrecalculDiviseur = read.GetString(15);
            regle.UtilisationTableau = read.GetString(16) == "O";
            regle.TypeLigne = read.GetString(17);
            regle.AbattementCadence = read.GetInt32(18);   // AJOUT lot S2b
            liste.Add(regle);
        }
        r.ReglesCalcul = liste;
    }

    // ---------- ParametrageDevisRepository.LoadRubriques (rubriques, liens machine, modèles de lignes, réponses) ----------
    private void ChargerRubriques(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        var rubriques = new List<Rubrique>();
        r.Rubriques = rubriques;
        using (var read = Lire(cnx, $"""
            SELECT A.RRUB, A.TRLIBR, trim(A.TRQUE1), A.TRRSD1, A.TRRSF1, A.TRRVD1,
                   A.TRROB1, trim(A.TRQUE2), A.TRRSD2, A.TRRSF2, A.TRRVD2, A.TRROB2,
                   trim(A.TRQUE3), A.TRRSD3, A.TRRSF3, A.TRRVD3, A.TRROB3, trim(A.TRQUE4),
                   A.TRRSD4, A.TRRSF4, A.TRRVD4, A.TRROB4,
                   trim(A.TRQUE5), A.TRRSD5, A.TRRSF5,
                   A.TRRVD5, A.TRROB5, A.TRCRD1, A.TRCRD2, A.TRCRD3, A.TRCRD4, A.TRCRD5,
                   B.LCLIEE, B.LCMACH, B.LCGACH, trim(B.LCCTABV), trim(B.LCCTABF), B.LCCAD, trim(substr(B.LCOPT1, 1, 1)), B.LCNSEQ, B.LCPGAV,
                   C.LCTYPL, C.LCREF, C.LCREGL, C.LCNBR, C.LCTPS, C.LCCAD, C.LCQTE,
                   C.LCDIV, trim(C.LCCOM), trim(C.LCNBRR), trim(C.LCTPSR),
                   trim(C.LCCADR), trim(C.LCQTER), trim(C.LCDIVR), trim(LCPOUL), trim(TROPEP),
                   trim(B.LCEXPG), A.TRLRMI, A.TRHAMI, A.TRLRMX, A.TRHAMX
            FROM {b}.e300f a
            JOIN {b}.c50001 b ON a.rsoc = b.rsoc AND a.rrub = b.rrub
            JOIN {b}.c50011 c ON b.rsoc = c.rsoc AND b.rrub = c.rrub AND b.lcliee = c.lcliee AND b.lcmach = c.lcmach
            WHERE a.rsoc = ?
            ORDER BY a.rrub, b.lcliee, b.lcmach, c.lcnlig
            """, r.Societe))
        {
            var fin = !read.Read();
            while (!fin)
            {
                var rub = new Rubrique();
                rub.Id = read.GetInt32(0);
                rub.Nom = read.GetString(1);
                rub.OperationProcess = read.GetString(56);
                rub.LargeurMiniTirage = read.GetDecimal(58);
                rub.HauteurMiniTirage = read.GetDecimal(59);
                rub.LargeurMaxiTirage = read.GetDecimal(60);
                rub.HauteurMaxiTirage = read.GetDecimal(61);
                rub.Question1 = Question(read, 2, 27);
                rub.Question2 = Question(read, 7, 28);
                rub.Question3 = Question(read, 12, 29);
                rub.Question4 = Question(read, 17, 30);
                rub.Question5 = Question(read, 22, 31);

                var savId = rub.Id;
                while (!fin && read.GetInt32(0) == savId)
                {
                    var lien = new LienRubriqueMachine();
                    lien.LieMachine = read.GetString(32) == "O";
                    if (lien.LieMachine) lien.machine = r.GetMachineImpression(read.GetString(33));
                    lien.GacheFixeEtape = read.GetInt32(34);
                    lien.CodeRechercheTableauGacheVariable = read.GetString(35);
                    lien.CodeRechercheTableauGacheFixe = read.GetString(36);
                    lien.ReponseMultiplieLaGacheFixe = read.GetString(38);
                    lien.ExpressionGacheFixe = read.GetString(57);
                    lien.SequenceGache = read.GetInt32(39);
                    lien.GacheVariableEtape = read.GetDecimal(40);
                    lien.TypeReductionCadence = read.GetString(55);
                    lien.ReductionCadence = read.GetInt32(37);
                    var savLiee = read.GetString(32);
                    var savMach = read.GetString(33);
                    while (!fin && read.GetInt32(0) == savId && read.GetString(32) == savLiee && read.GetString(33) == savMach)
                    {
                        var ligne = ModeleFactory.CreateModele(read.GetString(41));
                        if (ligne != null)
                        {
                            ligne.regle = r.GetRegle(read.GetString(43));
                            if (ligne.regle != null)
                            {
                                ligne.Nombre = read.GetDecimal(44);
                                ligne.TempsUnitaire = read.GetDecimal(45);
                                ligne.Cadence = read.GetDecimal(46);
                                ligne.Quantite = read.GetDecimal(47);
                                ligne.Diviseur = read.GetDecimal(48);
                                ligne.Commentaire = read.GetString(49);
                                // Réponse à une question de la rubrique : « R1 » … « R5 »
                                if (NumeroReponse(read.GetString(50)) is { } rn) ligne.ReponseNombre = rn;
                                if (NumeroReponse(read.GetString(51)) is { } rt) ligne.ReponseTemps = rt;
                                if (NumeroReponse(read.GetString(52)) is { } rc) ligne.ReponseCadence = rc;
                                if (NumeroReponse(read.GetString(53)) is { } rq) ligne.ReponseQuantite = rq;
                                if (NumeroReponse(read.GetString(54)) is { } rd) ligne.ReponseDiviseur = rd;
                                AffecterReference(r, ligne, read.GetString(41), read.GetString(42), reponseMatiere: true);
                                lien.LignesDetail.Add(ligne);
                            }
                        }
                        fin = !read.Read();
                    }
                    rub.LiensMachine.Add(lien);
                }
                rubriques.Add(rub);
            }
        }

        // Réponses prédéfinies des questions des rubriques
        using (var read = Lire(cnx, $"""
            SELECT RRUB, TLQUE, trim(TLLIB), TLVAL FROM {b}.e300b WHERE rsoc = ? ORDER BY RRUB, TLQUE, TLLIG
            """, r.Societe))
        {
            while (read.Read())
            {
                var rub = r.GetRubrique(read.GetInt32(0));
                var question = read.GetInt32(1) switch
                {
                    1 => rub?.Question1, 2 => rub?.Question2, 3 => rub?.Question3, 4 => rub?.Question4, 5 => rub?.Question5, _ => null,
                };
                // CORRECTION : Devis2017 plantait (NullReferenceException) sur une réponse d'une question sans libellé
                question?.ValeursPossibles.Add(new ValeurPossible { Libelle = read.GetString(2), Valeur = read.GetDecimal(3) });
            }
        }
    }

    // Question n de la rubrique : libellé, bornes, réponse par défaut, obligatoire (5 colonnes), code de recherche
    private static QuestionDefinition? Question(LecteurDb2 read, int debut, int colonneCodeRecherche)
    {
        if (read.GetString(debut) == string.Empty) return null;
        return new QuestionDefinition
        {
            Libelle = RubriquesDevis.SansToucheF4(read.GetString(debut)),
            BorneMini = read.GetDecimal(debut + 1),
            BorneMaxi = read.GetDecimal(debut + 2),
            ReponseParDefaut = read.GetDecimal(debut + 3),
            reponseObligatoire = read.GetString(debut + 4) == "O",
            codeRecherche = read.GetString(colonneCodeRecherche),
        };
    }

    // « R3 » → 3 (Devis2017 : Int32.Parse(x.Substring(1, 1)))
    private static int? NumeroReponse(string code) =>
        code.Length >= 2 && int.TryParse(code.Substring(1, 1), out var n) ? n : null;

    // Référence d'une ligne modèle : opération (section + opération), matière (code, ou « Rn » = réponse n),
    // sous-traitance (fournisseur + opération)
    private static void AffecterReference(ReferentielDevis r, ModeleLigneRubrique ligne, string type, string reference, bool reponseMatiere)
    {
        switch (ligne)
        {
            case ModeleLigneRubriqueOperation o when type == "O":
                o.operationMachine = r.GetOperationMachine(reference);
                break;
            case ModeleLigneRubriqueMatiere m when type == "M":
                if (reponseMatiere && reference.StartsWith('R'))
                {
                    if (NumeroReponse(reference) is { } n) m.ReponseMatiere = n;
                }
                else
                {
                    m.matiere = r.GetMatiere(reference.Trim());
                }
                break;
            case ModeleLigneRubriqueSousTraitance s when type == "S":
                s.operationSousTraitance = r.GetOperationSousTraitance(reference);
                break;
        }
    }

    // ---------- ParametrageDevisRepository.LoadRubriquesImpression (modèles d'impression par machine et couleurs) ----------
    private void ChargerRubriquesImpression(OdbcConnection cnx, ReferentielDevis r)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT a.RSECT, a.LICRO, a.LICVO, a.LICBA, LIGACH, LIGACG, LINSEQ,
                   B.LITYPL, B.LIREF, B.LIREGL, B.LINBR, B.LITPS, B.LICAD, B.LIQTE,
                   B.LIDIV, B.LICOM, B.LINBRR, B.LITPSR, B.LICADR, B.LIQTER, B.LIDIVR, LIPGAV, trim(LICTABV), trim(LICTABF), B.LINLIG,
                   trim(LIEXPG)
            FROM {b}.c50002 a
            LEFT JOIN {b}.c50021 b ON a.rsoc = b.rsoc AND a.rsect = b.rsect AND a.licro = b.licro AND a.licvo = b.licvo AND a.licba = b.licba
            WHERE a.rsoc = ?
            ORDER BY a.rsect, a.licro, a.licvo, a.licba, b.linlig
            """, r.Societe);
        var liste = new List<RubriqueImpression>();
        var fin = !read.Read();
        while (!fin)
        {
            var rubI = new RubriqueImpression();
            rubI.machine = r.GetMachineImpression(read.GetString(0));
            rubI.CasGeneral = read.GetString(1) == "**";
            // Lot S3c-5 : rubrique « > » (plusieurs passages), choisie par SPDFAB quand CALPAS donne plus d'un passage
            rubI.MultiPassage = read.GetString(1).Trim() == ">";
            if (!rubI.CasGeneral && !rubI.MultiPassage)
            {
                rubI.CouleursRecto = int.Parse(read.GetString(1));
                rubI.CouleursVerso = int.Parse(read.GetString(2));
                rubI.CouleursBasculees = int.Parse(read.GetString(3));
            }
            rubI.GacheFixeInitiale = read.IsDBNull(4) ? 0 : read.GetInt32(4);
            rubI.GacheFixeParGroupe = read.IsDBNull(5) ? 0 : read.GetInt32(5);
            rubI.SequenceGache = read.IsDBNull(6) ? 0 : read.GetInt32(6);
            // Recette du 02/12 (Dennis, GRA 29, machine FEU) : rubrique d'impression SANS ligne de détail (C50021), par exemple
            // une machine en 0 / 0 / 0 couleurs : gardée (LEFT JOIN), comme le CHAIN de C50002 de DEV100. L'INNER JOIN la
            // perdait : la machine était refusée (9010) et l'imposition (« Coupé en ») n'était pas calculée.
            rubI.GacheVariableEtape = read.IsDBNull(21) ? 0 : read.GetDecimal(21);
            rubI.CodeRechercheTableauGacheVariable = read.IsDBNull(22) ? "" : read.GetString(22);
            rubI.CodeRechercheTableauGacheFixe = read.IsDBNull(23) ? "" : read.GetString(23);
            rubI.ExpressionGacheFixe = read.IsDBNull(25) ? "" : read.GetString(25);   // lot S3c-1 (gâche fixe au changement de machine)
            var savMach = read.GetString(0);
            var savCro = read.GetString(1);
            var savCvo = read.GetString(2);
            var savCba = read.GetString(3);
            // Le JOIN c50002 × c50021 peut produire des doublons de lignes : dédoublonnage par n° de ligne (comme Devis2017)
            var vues = new HashSet<int>();
            while (!fin && read.GetString(0) == savMach && read.GetString(1) == savCro && read.GetString(2) == savCvo && read.GetString(3) == savCba)
            {
                if (!read.IsDBNull(24) && vues.Add(read.GetInt32(24)))   // sans ligne de détail : rubrique vide
                {
                    var ligne = ModeleFactory.CreateModele(read.GetString(7));
                    if (ligne != null)
                    {
                        ligne.regle = r.GetRegle(read.GetString(9));
                        if (ligne.regle != null)
                        {
                            ligne.Nombre = read.GetDecimal(10);
                            ligne.TempsUnitaire = read.GetDecimal(11);
                            ligne.Cadence = read.GetDecimal(12);
                            ligne.Quantite = read.GetDecimal(13);
                            ligne.Diviseur = read.GetDecimal(14);
                            ligne.Commentaire = read.GetString(15);
                            ligne.NumeroLigne = read.GetInt32(24);
                            AffecterReference(r, ligne, read.GetString(7), read.GetString(8), reponseMatiere: false);
                            rubI.LignesDetail.Add(ligne);
                        }
                    }
                }
                fin = !read.Read();
            }
            liste.Add(rubI);
        }
        r.RubriquesImpression = liste;
    }

    // ---------- ParametrageDevisRepository.LoadTableauxCalcul (abaques H000F) ----------
    private void ChargerTableauxCalcul(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT RREF, RREGLE, TMCRIX, TMCRIY, TMRCHX, TMRCHY, TMRESU, TMABS, TMORD, TMRES, TMSPEC, TMRESP,
                   TMCAD, TMQTE, TMTPS, TMNBR, TMDIV, TMSEQ
            FROM {Bib}.h000f
            WHERE rsoc = ?
            ORDER BY RREF, RREGLE, TMSEQ
            """, r.Societe);
        var liste = new List<TableauCalcul>();
        while (read.Read())
        {
            var tab = new TableauCalcul();
            tab.regle = r.GetRegle(read.GetString(1));
            if (tab.regle == null) continue;
            tab.reference = read.GetString(0);
            tab.critereX = read.GetString(2);
            tab.critereY = read.GetString(3);
            tab.modeRechercheX = read.GetString(4);
            tab.modeRechercheY = read.GetString(5);
            tab.TypeResultat = read.GetString(6);
            tab.Special = read.GetString(10) == "O";
            tab.Proportionnel = read.GetString(11) == "O";
            // Lot S5h : tableau spécial et séquence (TABMAC)
            tab.ResultatCadence = read.GetString(12) == "O";
            tab.ResultatQuantite = read.GetString(13) == "O";
            tab.ResultatTemps = read.GetString(14) == "O";
            tab.ResultatNombre = read.GetString(15) == "O";
            tab.ResultatDiviseur = read.GetString(16) == "O";
            tab.Sequence = read.GetInt32(17);
            var abs = read.GetString(7);
            var ord = read.GetString(8);
            var res = read.GetString(9);
            try
            {
                for (var i = 0; i < 10; i++) tab.abcisses[i] = decimal.Parse(abs.Substring(i * 9, 9), Fr);
                for (var i = 0; i < 20; i++) tab.ordonnees[i] = decimal.Parse(ord.Substring(i * 9, 9), Fr);
                for (var i = 0; i < 200; i++)
                    tab.resultats[i] = decimal.Parse(res.Substring(i * 8, 6) + ',' + res.Substring(i * 8 + 6, 2), Fr);
                liste.Add(tab);
            }
            catch (Exception)
            {
                r.Anomalie($"Tableau de calcul {tab.reference} / {tab.regle.Id} mal formé (ignoré)");
            }
        }
        r.TableauxCalcul = liste;
    }

    // ---------- ParametrageDevisRepository.LoadTableauxRubrique (AA000O) ----------
    private void ChargerTableauxRubrique(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT RTYPD, RTYPR, trim(RCAT), trim(RSCAT), trim(RSECT), TBCR, TBLR, TBON, trim(TBCHEM) FROM {Bib}.AA000O WHERE rsoc = ?
            """, r.Societe);
        var liste = new List<TableauRubrique>();
        while (read.Read())
        {
            var tab = new TableauRubrique();
            tab.typeProduit = read.GetString(0);
            tab.typeTableau = read.GetString(1);
            tab.catégorie = read.GetString(2);
            tab.sousCategorie = read.GetString(3);
            tab.machine = read.GetString(4);
            tab.chemin = read.GetString(8);
            var rub = read.GetString(5);
            var lib = read.GetString(6);
            var ouinon = read.GetString(7);
            try
            {
                for (var i = 0; i < 68; i++)
                {
                    tab.rubriques[i] = int.Parse(rub.Substring(i * 4, 4));
                    tab.libelles[i] = lib.Substring(i * 13, 13);
                    tab.dft[i] = ouinon.Substring(i, 1) == "O";
                }
                liste.Add(tab);
            }
            catch (Exception)
            {
                r.Anomalie($"Tableau de rubriques {tab.typeProduit} / {tab.catégorie} / {tab.machine} mal formé (ignoré)");
            }
        }
        r.TableauxRubriques = liste;
    }

    // ---------- Contrôles inter-rubriques DEV075E (SPCIR de DEV100), lot S3c-2 ----------
    private void ChargerControlesInterRubriques(OdbcConnection cnx, ReferentielDevis r)
    {
        using var read = Lire(cnx, $"""
            SELECT RTYPD, RTYPR, trim(RCAT), trim(RSCAT), trim(RSECT), RNLIG, TBTCTL, TBCT1, TBCT2, trim(TBOBS)
            FROM {Bib}.DEV075E WHERE rsoc = ? ORDER BY RTYPD, RTYPR, RCAT, RSCAT, RSECT, RNLIG
            """, r.Societe);
        var liste = new List<ControleInterRubriques>();
        while (read.Read())
        {
            var c = new ControleInterRubriques
            {
                TypeProduit = read.GetString(0).Trim(), TypeTableau = read.GetString(1).Trim(), Categorie = read.GetString(2),
                SousCategorie = read.GetString(3), Section = read.GetString(4), Ligne = read.GetInt32(5),
                TypeControle = read.GetString(6).Trim(), Observation = read.GetString(9),
            };
            var l1 = read.GetString(7).PadRight(272);
            var l2 = read.GetString(8).PadRight(272);
            for (var i = 0; i < 68; i++)
            {
                c.Liste1[i] = int.TryParse(l1.Substring(i * 4, 4).Trim(), out var a) ? a : 0;
                c.Liste2[i] = int.TryParse(l2.Substring(i * 4, 4).Trim(), out var b) ? b : 0;
            }
            liste.Add(c);
        }
        r.ControlesInterRubriques = liste;
    }

    // ---------- Outils ----------
    private static LecteurDb2 Lire(OdbcConnection cnx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return new LecteurDb2(cmd, cmd.ExecuteReader());
    }
}

// Lecture par position avec la sémantique du pilote IBM.Data.DB2.iSeries utilisé par Devis2017 :
// GetString ne retire pas les blancs de fin ; nombres convertis quel que soit le type DB2 (DECIMAL, NUMERIC, INTEGER).
// Écart volontaire : une valeur NULL (jointure externe) donne "" ou 0 au lieu d'une exception.
internal sealed class LecteurDb2(DbCommand commande, DbDataReader lecteur) : IDisposable
{
    public bool Read() => lecteur.Read();

    public bool IsDBNull(int i) => lecteur.IsDBNull(i);

    public string GetString(int i) =>
        lecteur.IsDBNull(i) ? string.Empty : Convert.ToString(lecteur.GetValue(i), CultureInfo.InvariantCulture) ?? string.Empty;

    public int GetInt32(int i) => lecteur.IsDBNull(i) ? 0 : Convert.ToInt32(lecteur.GetValue(i), CultureInfo.InvariantCulture);

    public long GetInt64(int i) => lecteur.IsDBNull(i) ? 0 : Convert.ToInt64(lecteur.GetValue(i), CultureInfo.InvariantCulture);

    public decimal GetDecimal(int i) => lecteur.IsDBNull(i) ? 0m : Convert.ToDecimal(lecteur.GetValue(i), CultureInfo.InvariantCulture);

    public DateTime GetDateTime(int i) => lecteur.IsDBNull(i) ? DateTime.MinValue : Convert.ToDateTime(lecteur.GetValue(i), CultureInfo.InvariantCulture);

    public void Dispose()
    {
        lecteur.Dispose();
        commande.Dispose();
    }
}
