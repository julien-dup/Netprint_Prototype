using System.Data.Odbc;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Socle.Donnees;
using CleDevis = NetPrint.Modules.Ventes.Contrats.CleDevis;
using Devis = NetPrint.Modules.Ventes.Moteur.Modele.Devis;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Chargement complet d'un devis dans le modèle du moteur (lot S1c).
// Port de Devis2017 DevisDB.GetDevisById + ChargeRubriquesChoisiesElement + TexteLibreRepository.Load… :
// mêmes requêtes et mêmes lectures par position, en SQL paramétré.
// CORRECTIONS (port WinDev 2026 et relecture) :
//   - le type de coût du devis est respecté (Devis2017 ne lisait que RCOUT = 'C', les devis types étaient introuvables) ;
//   - jointures D6001C et D50002 aussi sur RCOUT (clés de ces tables) ;
//   - colonnes D60001 présentes dans le modèle mais jamais relues par Devis2017 (perdues à la resauvegarde) :
//     DDBCK, DDCOUL, DDPROV, DDPAPI, DDLRFP / DDHAFP, DDPLI, DDDOUG, DDFOND, DDLOUH, DDFRN, DDUA, DDPA, DDCOMM,
//     DDNBFT, DDEPAIS, DDGRAM, DDSORT, DDSSOR, DDOPT1 à DDOP19 ;
//   - D5000F : DEOPT1 à DEOPT4 relues aussi dans Option1 à Option4 (Devis2017 ne les lisait que dans
//     quantiteJuste / productionStockee / sensEnroulement / enseigne) ;
//   - unité de vente (DEUNIT) recherchée sans les blancs de fin, comme les codes du référentiel ;
//   - une rubrique introuvable ou sans lien machine ne fait plus planter le chargement (anomalie notée).
// En plus du modèle, on relève les valeurs calculées par DEV100 (montants, poids, valeurs des lignes) pour le
// recalcul à blanc du lot S2.
// =====================================================================
internal sealed class ChargementDevisDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string CleDevisSql = "a.rsoc = ? AND a.RCOUT = ? AND a.rdev = ? AND a.rvers = ? AND a.rhypo = ?";

    private static object[] Cle(int societe, CleDevis cle) => [societe, cle.TypeCout, cle.Numero, cle.Version, cle.Hypothese];

    // null si le devis n'existe pas
    // creation (lot S5a) : colonnes D5000F du devis à créer ; l'en-tête est alors une ligne virtuelle (rien n'est lu dans
    // D5000F), sans taux du pied enregistrés (SPRECA, CreationDevis.TauxPied) ; cle : clé provisoire qui n'existe pas
    public DevisCharge? Charger(int societe, CleDevis cle, ReferentielDevis r, IReadOnlyDictionary<string, object>? creation = null)
    {
        var anomalies = new List<string>();
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();

        string? source = null;
        object?[] valeursSource = [];
        if (creation is not null)
        {
            var v = new Dictionary<string, object>(creation, StringComparer.OrdinalIgnoreCase)
            {
                ["RSOC"] = societe, ["RCOUT"] = cle.TypeCout, ["RDEV"] = cle.Numero, ["RVERS"] = cle.Version, ["RHYPO"] = cle.Hypothese,
            };
            (source, valeursSource) = LigneVirtuelleDb2.Sql(cnx, Bib, "D5000F", v);
        }

        var devis = new Devis { IsNew = false, TypeDevis = cle.TypeCout };
        ValeursEnregistreesDevis enregistre;
        DefautsEnteteClient defauts;
        using (var read = Lire(cnx, RequeteEntete(source), [.. valeursSource, .. Cle(societe, cle)]))
        {
            if (!read.Read()) return null;
            LireEntete(read, devis, cle, r);
            var prospect = devis.ClientId == 0 && devis.ProspectId != 0;
            defauts = prospect
                ? new DefautsEnteteClient(true, read.GetInt32(132), 0, read.GetString(133), "")
                : new DefautsEnteteClient(false, read.GetInt32(128), read.GetDecimal(129), read.GetString(130), read.GetString(131));
            enregistre = new ValeursEnregistreesDevis(
                Pra: read.GetDecimal(94), FraisGeneraux: read.GetDecimal(95), Commission: read.GetDecimal(96),
                Escompte: read.GetDecimal(97), Ristourne: read.GetDecimal(98), MajorationReglement: read.GetDecimal(99),
                FraisFinanciers: read.GetDecimal(100), FraisStockage: read.GetDecimal(101), FraisAdministratifs: read.GetDecimal(102),
                FraisManutention: read.GetDecimal(103), PrixRevient: read.GetDecimal(104), PvMini: read.GetDecimal(105),
                PvConseille: read.GetDecimal(106), PvRemis: read.GetDecimal(26), PoidsPapier: read.GetDecimal(107),
                Elements: [], Lignes: [],
                Taux: creation is not null ? null : new TauxPiedEnregistres(
                    Commission: read.GetDecimal(112), FraisGeneraux: read.GetDecimal(113), Ristourne: read.GetDecimal(114),
                    MargeMini: read.GetDecimal(115), MargeConseillee: read.GetDecimal(116), MajorationReglement: read.GetDecimal(117),
                    Manutention: read.GetDecimal(118), FraisAdministratifs: read.GetDecimal(119), FraisStockage: read.GetDecimal(120),
                    FraisFinanciers: read.GetDecimal(121), Escompte: read.GetDecimal(122), TauxHonoraires: read.GetDecimal(123),
                    MontantHonoraires: read.GetDecimal(124)));
        }

        devis.TexteLibre = LireTexteLibre(cnx, societe, cle, null);
        devis.texteTechniqueDetail = LireTexteTechnique(cnx, societe, cle);   // recette du 27/11 : saisi dans l'en-tête

        // Éléments (hors pseudo-éléments 31 / 32)
        var elementsEnregistres = new List<ValeursEnregistreesElement>();
        var lignesEnregistrees = new List<ValeursEnregistreesLigne>();
        using (var read = Lire(cnx, RequeteElements(), Cle(societe, cle)))
        {
            while (read.Read())
            {
                var element = LireElement(read, devis, r);
                elementsEnregistres.Add(new ValeursEnregistreesElement(element.Id, read.GetDecimal(44), read.GetDecimal(31),
                    read.GetDecimal(45), read.GetDecimal(46), read.GetDecimal(32), read.GetDecimal(78)));
                devis.Elements.Add(element);
            }
        }
        foreach (var element in devis.Elements)
        {
            ChargerRubriquesChoisies(cnx, societe, cle, element, r, anomalies, lignesEnregistrees);
            element.TexteLibre = LireTexteLibre(cnx, societe, cle, element.Id);
        }

        // Pseudo-éléments Prépresse (31) et Façonnage (32) : pas de ligne D60001, seulement des lignes D60002
        var prepresse = new ElementDevis(devis, 31, "Pre-presse");
        ChargerRubriquesChoisies(cnx, societe, cle, prepresse, r, anomalies, lignesEnregistrees);
        prepresse.TexteLibre = LireTexteLibre(cnx, societe, cle, 31);      // lot S3c-5 : texte libre D60004 RELMT 31
        devis.Prepresse = prepresse;
        var faconnage = new ElementDevis(devis, 32, "Façonnage");
        ChargerRubriquesChoisies(cnx, societe, cle, faconnage, r, anomalies, lignesEnregistrees);
        faconnage.TexteLibre = LireTexteLibre(cnx, societe, cle, 32);      // RELMT 32
        devis.Faconnage = faconnage;

        devis.nombreElements = devis.Elements.Count;
        var perteBobine = LirePerteBobine(cnx, societe, devis);
        var port = LirePort(cnx, societe, cle);
        var livraisons = LireLivraisons(cnx, societe, cle);
        var adresses = LireAdresses(cnx, societe, cle, devis);
        foreach (var l in livraisons) AdressesLivraison.Completer(l, adresses);   // comme le chargement de DEV100
        // Lot S5a : élément vierge (SPAVDF) d'après les valeurs par défaut du type de produit
        var defautsTp = devis.Categorie is { produit: { Length: > 0 } tp } categorie ? LireDefautsTypeProduit(cnx, societe, tp, categorie.Id ?? "") : null;
        var vierge = defautsTp is null ? null : ChargerElementVierge(cnx, societe, cle, devis, r, CreationDevis.Element(defautsTp));
        return new DevisCharge(devis, enregistre with { Elements = elementsEnregistres, Lignes = lignesEnregistrees, Port = port }, anomalies, perteBobine,
            livraisons, adresses.Routeur, adresses)
        {
            Contacts = LireContacts(cnx, societe, cle, devis), DefautsClient = defauts,
            FraisAnnexes = LireFraisAnnexes(cnx, societe, cle),
            CoefficientsPrix = LireCoefficientsPrix(cnx, societe, cle), MargesPostes = LireMargesPostes(cnx, societe, cle),
            DefautsTypeProduit = defautsTp, ElementVierge = vierge,
        };
    }

    // ---------- Création d'un devis et élément vierge (lot S5a) ----------

    // Élément n° 0 lu dans une ligne D60001 virtuelle (valeurs de SPAVDF, le reste à blanc ou à zéro), sans rubrique
    private ElementDevis? ChargerElementVierge(OdbcConnection cnx, int societe, CleDevis cle, Devis devis, ReferentielDevis r,
        Dictionary<string, object> valeurs)
    {
        var v = new Dictionary<string, object>(valeurs, StringComparer.OrdinalIgnoreCase)
        {
            ["RSOC"] = societe, ["RCOUT"] = cle.TypeCout, ["RDEV"] = cle.Numero, ["RVERS"] = cle.Version, ["RHYPO"] = cle.Hypothese, ["RELMT"] = 0,
        };
        var (sql, valeursSql) = LigneVirtuelleDb2.Sql(cnx, Bib, "D60001", v);
        using var read = Lire(cnx, RequeteElements(sql), [.. valeursSql, .. Cle(societe, cle)]);
        return read.Read() ? LireElement(read, devis, r) : null;
    }

    // AA0002 de la société, du type de produit et de la catégorie, sinon de la catégorie à blanc (SPPROD)
    private DefautsTypeProduit? LireDefautsTypeProduit(OdbcConnection cnx, int societe, string typeProduit, string categorie)
    {
        var cat = categorie.Trim() == "" ? " " : categorie.Trim();
        using var read = Lire(cnx, $"""
            SELECT VDEXPL, VDCODH, VDNCAH, VDNCAR, VDNEXP, VDCBG, VDCGDT, VDCBD, VDCDDT, VDNLC, VDEMB, VDUNIT, VDQTBM,
                   VDCLAL, VDPORT, VDTRS, VDLIEU, VDLFAC, VDFRAC, VDMOIS, VDFATL,
                   VDFONP, VDDG, VDSSFB, VDTFON, VDPROV, VDFOUB, VDTDG, VDFFXM, VDIDEM, VAIDEM, VANBPA, VATYPL
            FROM {Bib}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT IN (?, ' ')
            ORDER BY CASE WHEN RCAT = ? THEN 0 ELSE 1 END
            FETCH FIRST 1 ROW ONLY
            """, societe, typeProduit.Trim(), cat, cat);
        if (!read.Read()) return null;
        string S(int i) => read.GetString(i).Trim();
        return new DefautsTypeProduit
        {
            ExemplairePli = S(0), CodeHauteur = S(1), Cahiers = read.GetInt32(2), Carbones = read.GetInt32(3), NbPli = read.GetDecimal(4),
            CarollGauche = read.GetInt32(5), CarollGaucheOn = S(6), CarollDroite = read.GetInt32(7), CarollDroiteOn = S(8),
            LiassesParCarnet = read.GetInt32(9), EmballagePar = read.GetInt32(10), Unite = S(11), QuantiteSupOuMille = S(12),
            Enlevement = S(13), TypePort = S(14), Transporteur = read.GetInt32(15), Lieux = read.GetInt32(16), TypeAdresse = S(17),
            Fractions = read.GetInt32(18), Espacement = read.GetInt32(19), Facturation = S(20),
            FondPerdu = S(21), Depassant = S(22), SensFibres = S(23), TailleFondPerdu = read.GetDecimal(24), Provenance = S(25),
            FeuilleOuBobine = S(26), TailleDepassant = read.GetDecimal(27), FraisFixesMultiplies = S(28), ElementIdentifiant = S(29),
            Identiques = read.GetInt32(30), Pages = read.GetInt32(31), TypePli = S(32),
        };
    }

    // Lectures de l'écran 0 (SPCLI, SPCAT, SPPROD) : client ou prospect, monnaie de la société, catégorie, sous-catégorie,
    // valeurs par défaut du type de produit
    public DonneesCreation LireCreation(int societe, DemandeCreation d)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        var b = Bib;
        TiersCreation? tiers = null;
        if (d.TypeCout != "T" && (d.Client != 0 || d.Prospect != 0))
        {
            using var read = d.Client != 0
                ? Lire(cnx, $"""
                    SELECT trim(CNOM), CDFERM, trim(CQUACL), trim(CMON), trim(CMODTR), CTRANS, CRIST, CESCOM, CNBJOU, CJOULE
                    FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND CTAG <> '*'
                    """, societe, d.General, d.Client)
                : Lire(cnx, $"""
                    SELECT trim(DRS), 0, trim(DQUALI), ' ', ' ', DTRANS, 0, 0, DNBJOU, DJOULE
                    FROM {b}.AX00F WHERE RSOC = ? AND RPROSP = ? AND DTAG <> '*'
                    """, societe, d.Prospect);
            if (read.Read())
                tiers = new TiersCreation(read.GetString(0).Trim(), read.GetInt32(1), read.GetString(2).Trim(), read.GetString(3).Trim(),
                    read.GetString(4).Trim(), read.GetInt32(5), read.GetDecimal(6), read.GetDecimal(7), read.GetInt32(8), read.GetInt32(9));
        }
        var monnaie = "";
        using (var read = Lire(cnx, $"SELECT trim(SMON) FROM {b}.AA0007 WHERE RSOC = ?", societe))
            if (read.Read()) monnaie = read.GetString(0).Trim();
        string? typeProduit = null;
        var libelleCategorie = "";
        using (var read = Lire(cnx, $"SELECT trim(TTYPDT), trim(TLIB1) FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ? AND TTAG <> '*'",
                   societe, Cle2(d.Categorie)))
            if (read.Read()) { typeProduit = read.GetString(0).Trim(); libelleCategorie = read.GetString(1).Trim(); }
        string? libelleSousCategorie = null;
        using (var read = Lire(cnx, $"SELECT trim(TLIB1) FROM {b}.AE0003 WHERE RSOC = ? AND RCAT = ? AND RSCAT = ? AND TTAG <> '*'",
                   societe, Cle2(d.Categorie), Cle2(d.SousCategorie)))
            if (read.Read()) libelleSousCategorie = read.GetString(0).Trim();
        var defauts = typeProduit is null ? null : LireDefautsTypeProduit(cnx, societe, typeProduit == "" ? " " : typeProduit, d.Categorie);
        // Lot S5c : chemin de façonnage (SPCAT : DEV066E, clé RSOC + CFCHEM), contrôlé s'il est saisi
        var cheminInconnu = false;
        if (d.CheminFaconnage.Trim() != "")
        {
            using var read = Lire(cnx, $"SELECT 1 FROM {b}.DEV066E WHERE RSOC = ? AND CFCHEM = ?", societe, d.CheminFaconnage.Trim().ToUpperInvariant());
            cheminInconnu = !read.Read();
        }
        return new DonneesCreation(d.TypeCout, d.General, d.Client, d.Prospect, tiers, monnaie, typeProduit, libelleCategorie,
            libelleSousCategorie, defauts, cheminInconnu);
    }

    // Lot P3b (imposition d'un élément de dossier) : type de produit de la catégorie (AA0009) et tailles par défaut du fond
    // perdu et du dépassant (AA0002 VDTFON / VDTDG) ; null si la catégorie est inconnue
    public (string TypeProduit, decimal TailleFondPerdu, decimal TailleDepassant)? LireProduitImposition(int societe, string categorie)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        string typeProduit;
        using (var read = Lire(cnx, $"SELECT trim(TTYPDT) FROM {Bib}.AA0009 WHERE RSOC = ? AND RCAT = ? AND TTAG <> '*'", societe, Cle2(categorie)))
        {
            if (!read.Read()) return null;
            typeProduit = read.GetString(0).Trim();
        }
        var defauts = LireDefautsTypeProduit(cnx, societe, typeProduit == "" ? " " : typeProduit, categorie);
        return (typeProduit, defauts?.TailleFondPerdu ?? 0, defauts?.TailleDepassant ?? 0);
    }

    private static string Cle2(string code) => code.Trim() == "" ? " " : code.Trim().ToUpperInvariant();

    // Initiales du profil utilisateur (AI00F, clé RPRF) : fabricant d'une copie si SOP13 = 2 ou 3 (lot S3b-2)
    // Lot S5i : copie vers un autre tiers (devis déjà modifié : clés, type) : interlocuteurs, valeurs de la fiche
    // (AA0003 : CREPRE, CTXCO, CINAT, CDOPT4 ; AX00F : DREPR, DINAT) et adresses du destinataire
    public (List<ContactClient> Contacts, DefautsEnteteClient Defauts, AdressesClient Adresses) LireTiers(int societe, CleDevis cle, Devis devis)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        var defauts = DefautsEnteteClient.Vide;
        if (cle.TypeCout != "T" && devis.ClientId != 0)
        {
            using var read = Lire(cnx, $"SELECT CREPRE, CTXCO, trim(CINAT), trim(CDOPT4) FROM {Bib}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
                societe, devis.CollectifClient, devis.ClientId);
            if (read.Read()) defauts = new DefautsEnteteClient(false, read.GetInt32(0), read.GetDecimal(1), read.GetString(2), read.GetString(3));
        }
        else if (cle.TypeCout != "T" && devis.ProspectId != 0)
        {
            using var read = Lire(cnx, $"SELECT DREPR, trim(DINAT) FROM {Bib}.AX00F WHERE RSOC = ? AND RPROSP = ?", societe, devis.ProspectId);
            if (read.Read()) defauts = new DefautsEnteteClient(true, read.GetInt32(0), 0, read.GetString(1), "");
        }
        return (LireContacts(cnx, societe, cle, devis), defauts, LireAdresses(cnx, societe, cle, devis));
    }

    // Lot S5i (AB0019R2) : événements du dossier de commande (AB0019) dont le type est affiché au renouvellement
    // (DOS030L1 : TEAPRE = 'O'), par type puis n° de ligne ; liste vide si les tables sont absentes
    public List<EvenementDossier> LireEvenementsDossier(int societe, int dossier, string cleDossier)
    {
        var liste = new List<EvenementDossier>();
        try
        {
            using var cnx = BaseDb2.Connexion(config);
            cnx.Ouvrir();
            using var read = Lire(cnx, $"""
                SELECT trim(a.FATE), trim(t.TELIB), a.FADATE, trim(a.FATXT1), trim(a.FATXT2)
                FROM {Bib}.AB0019 a
                JOIN {Bib}.DOS030 t ON t.RSOC = a.RSOC AND RTRIM(t.TETYPE) = RTRIM(a.FATE) AND t.TEAPRE = 'O'
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.FADCLE = ?
                ORDER BY t.TETYPE, a.FALIG
                """, societe, dossier, cleDossier.Trim() == "" ? " " : cleDossier.Trim());
            while (read.Read())
            {
                var d = read.GetInt32(2);
                DateTime? date = d > 19000101 && DateTime.TryParseExact(d.ToString(CultureInfo.InvariantCulture), "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var j) ? j : null;
                liste.Add(new EvenementDossier(read.GetString(0), read.GetString(1), date, read.GetString(3), read.GetString(4)));
            }
        }
        catch (OdbcException) { }
        return liste;
    }

    public string? InitialesProfil(string profil)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"SELECT trim(ACINI) FROM {Bib}.AI00F WHERE RPRF = ?", profil.Trim().ToUpperInvariant());
        return read.Read() ? read.GetString(0) : null;
    }

    // Fichier papier B7000F d'une sorte / sous-sorte (fenêtre B7000FR de DEV100), fournisseur 1, lot S3c-1.
    // Garde-fou : 10 001 lignes au plus (la fenêtre en affiche 10 000).
    public List<PapierCatalogue> LirePapiers(int societe, string sorte, string sousSorte)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"""
            SELECT RPAPIE, trim(FSORTE), trim(FSSORT), trim(FBCK), trim(FEUBOB), FGRAMM, trim(FCOLOR), FLAIZE, FHAUT,
                   FFRN1, trim(FUA1), FDA1, FPA1, trim(FCO1), FCON1, trim(FLI1), trim(FSSTOK), FEPAIS, trim(FUNEPAI), trim(FUTILD)
            FROM {Bib}.B7000F
            WHERE RSOC = ? AND FSORTE = ? AND FSSORT = ? AND FTAG = ' '
            ORDER BY FGRAMM, FLAIZE, FHAUT, RPAPIE
            FETCH FIRST 10001 ROWS ONLY
            """, societe, sorte, sousSorte);
        var liste = new List<PapierCatalogue>();
        while (read.Read())
            liste.Add(new PapierCatalogue(read.GetInt32(0), read.GetString(1), read.GetString(2), read.GetString(3), read.GetString(4),
                read.GetInt32(5), read.GetString(6), read.GetInt32(7), read.GetInt32(8), read.GetInt32(9), read.GetString(10),
                read.GetInt32(11), read.GetDecimal(12), read.GetString(13), read.GetInt32(14), read.GetString(15), read.GetString(16),
                read.GetInt32(17), read.GetString(18), read.GetString(19)));
        return liste;
    }

    // Recette du 18/11 : fiche papier saisie par son code (onglet Éléments), fiche non supprimée (FTAG = ' ') ; null si inconnue
    public PapierCatalogue? LirePapier(int societe, int code)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"""
            SELECT RPAPIE, trim(FSORTE), trim(FSSORT), trim(FBCK), trim(FEUBOB), FGRAMM, trim(FCOLOR), FLAIZE, FHAUT,
                   FFRN1, trim(FUA1), FDA1, FPA1, trim(FCO1), FCON1, trim(FLI1), trim(FSSTOK), FEPAIS, trim(FUNEPAI), trim(FUTILD)
            FROM {Bib}.B7000F
            WHERE RSOC = ? AND RPAPIE = ? AND FTAG = ' '
            FETCH FIRST 1 ROWS ONLY
            """, societe, code);
        if (!read.Read()) return null;
        return new PapierCatalogue(read.GetInt32(0), read.GetString(1), read.GetString(2), read.GetString(3), read.GetString(4),
            read.GetInt32(5), read.GetString(6), read.GetInt32(7), read.GetInt32(8), read.GetInt32(9), read.GetString(10),
            read.GetInt32(11), read.GetDecimal(12), read.GetString(13), read.GetInt32(14), read.GetString(15), read.GetString(16),
            read.GetInt32(17), read.GetString(18), read.GetString(19));
    }

    // Lot S5b : fiches papier par code (B7000F, clé société + RPAPIE, comme le CHAIN B7000L1 de SPRPAP), pour le prix du jour
    public Dictionary<int, PapierCatalogue> LirePapiersParCode(int societe, IReadOnlyCollection<int> codes)
    {
        var resultat = new Dictionary<int, PapierCatalogue>();
        if (codes.Count == 0) return resultat;
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        foreach (var lot in codes.Distinct().Chunk(100))
        {
            using var read = Lire(cnx, $"""
                SELECT RPAPIE, trim(FSORTE), trim(FSSORT), trim(FBCK), trim(FEUBOB), FGRAMM, trim(FCOLOR), FLAIZE, FHAUT,
                       FFRN1, trim(FUA1), FDA1, FPA1, trim(FCO1), FCON1, trim(FLI1), trim(FSSTOK), FEPAIS, trim(FUNEPAI), trim(FUTILD)
                FROM {Bib}.B7000F
                WHERE RSOC = ? AND RPAPIE IN ({string.Join(", ", lot.Select(_ => "?"))})
                """, [societe, .. lot.Cast<object>()]);
            while (read.Read())
                resultat[read.GetInt32(0)] = new PapierCatalogue(read.GetInt32(0), read.GetString(1), read.GetString(2), read.GetString(3),
                    read.GetString(4), read.GetInt32(5), read.GetString(6), read.GetInt32(7), read.GetInt32(8), read.GetInt32(9),
                    read.GetString(10), read.GetInt32(11), read.GetDecimal(12), read.GetString(13), read.GetInt32(14), read.GetString(15),
                    read.GetString(16), read.GetInt32(17), read.GetString(18), read.GetString(19));
        }
        return resultat;
    }

    // Lot S5b : fiche modèle (SPCREmod) : en-tête MOD010 (premier indice, comme le CHAIN sur la clé partielle), éléments
    // MOD020 de n° < 31 et fiches outil (FOU001P, clé société + n° d'outil) ; null si le modèle n'existe pas
    public ModeleDevis? LireModele(int societe, int numero)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        var b = Bib;
        ModeleDevis? m;
        using (var read = Lire(cnx, $"""
                   SELECT RINDIC, trim(MCAT), trim(MSCAT), trim(MDES1), trim(MDES2), MLRFF, MHAFF, M3CFF, trim(MCODHT)
                   FROM {b}.MOD010 WHERE RSOC = ? AND RMODEL = ?
                   ORDER BY RINDIC FETCH FIRST 1 ROW ONLY
                   """, societe, numero))
        {
            if (!read.Read()) return null;
            m = new ModeleDevis(numero, read.GetString(0), read.GetString(1), read.GetString(2), read.GetString(3), read.GetString(4),
                read.GetDecimal(5), read.GetDecimal(6), read.GetDecimal(7), read.GetString(8), []);
        }
        var elements = new List<ElementModele>();
        using (var read = Lire(cnx, $"""
                   SELECT M2LIG, M2PAP, trim(M2DESI), trim(M2SORT), trim(M2SSOR), trim(M2COUL), M2GRAM, M2LRFP, M2HAFP,
                          M2CRO, M2CVO, M2CBAS, trim(M2CCR), trim(M2CCV), M2LRFF, M2HAFF, M23CFF, M2NOUT, M2PAGE, trim(M2SECT)
                   FROM {b}.MOD020 WHERE RSOC = ? AND RMODEL = ? AND M2LIG < 31
                   ORDER BY M2LIG
                   """, societe, numero))
            while (read.Read())
                elements.Add(new ElementModele(read.GetInt32(0), read.GetInt32(1), read.GetString(2), read.GetString(3), read.GetString(4),
                    read.GetString(5), read.GetInt32(6), read.GetInt32(7), read.GetInt32(8), read.GetInt32(9), read.GetInt32(10),
                    read.GetInt32(11), read.GetString(12), read.GetString(13), read.GetDecimal(14), read.GetDecimal(15), read.GetDecimal(16),
                    read.GetInt32(17), read.GetInt32(18), read.GetString(19)));
        for (var i = 0; i < elements.Count; i++)
        {
            if (elements[i].Outil <= 0) continue;
            using var read = Lire(cnx, $"""
                SELECT OPOLZE, OPODVL, OLZUTI, OPAS, trim(OMAC) FROM {b}.FOU001P WHERE RSOC = ? AND ONOUT = ? FETCH FIRST 1 ROW ONLY
                """, societe, elements[i].Outil);
            if (read.Read())
                elements[i] = elements[i] with
                {
                    FicheOutil = new OutilModele(read.GetInt32(0), read.GetInt32(1), read.GetInt32(2), read.GetDecimal(3), read.GetString(4)),
                };
        }
        return m with { Elements = elements };
    }

    // Étude d'imposition (ETU010E) : null si inconnue (contrôle 2500 de DEV100, lot S3b-2)
    public EtudeDevis? LireEtude(int societe, int etude)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"SELECT ETDOSS, ETSOLD FROM {Bib}.ETU010E WHERE RSOC = ? AND RETUDE = ?", societe, etude);
        return read.Read() ? new EtudeDevis(read.GetInt32(0), read.GetString(1)) : null;
    }

    // Recette du 13/11 : libellés des ateliers (AA00081, table « AT ») pour le détail du prix de revient du récap
    public Dictionary<string, string> LireAteliers(int societe)
    {
        var ateliers = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"SELECT trim(RARG), trim(TLIB1) FROM {Bib}.AA00081 WHERE RSOC = ? AND RTABLE = 'AT' AND TTAG <> '*'", societe);
        while (read.Read()) ateliers.TryAdd(read.GetString(0), read.GetString(1));
        return ateliers;
    }

    // Recette du 13/11 : études du client ou du prospect (ETU010E), les plus récentes d'abord, 500 au plus
    public List<EtudeTrouvee> LireEtudes(int societe, int general, int client, int prospect)
    {
        var liste = new List<EtudeTrouvee>();
        if (client == 0 && prospect == 0) return liste;
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = client != 0
            ? Lire(cnx, $"""
                SELECT RETUDE, ETDATC, trim(ETDES1), ETDOSS, ETSOLD FROM {Bib}.ETU010E
                WHERE RSOC = ? AND RGEN = ? AND RCLI = ? ORDER BY RETUDE DESC FETCH FIRST 500 ROWS ONLY
                """, societe, general, client)
            : Lire(cnx, $"""
                SELECT RETUDE, ETDATC, trim(ETDES1), ETDOSS, ETSOLD FROM {Bib}.ETU010E
                WHERE RSOC = ? AND RPROSP = ? ORDER BY RETUDE DESC FETCH FIRST 500 ROWS ONLY
                """, societe, prospect);
        while (read.Read())
        {
            var date = read.GetInt32(1);
            liste.Add(new EtudeTrouvee(read.GetInt32(0),
                DateTime.TryParseExact(date.ToString("00000000", CultureInfo.InvariantCulture), "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d) ? d : null,
                read.GetString(2), read.GetInt32(3), read.GetString(4).Trim() == "O"));
        }
        return liste;
    }

    // Interlocuteurs du client ou du prospect (PRT051L3 : CNTAG différent de '*', par n° d'ordre), lot S3b-2.
    // Nom affiché comme DEV100 : civilité + nom.
    private List<ContactClient> LireContacts(OdbcConnection cnx, int societe, CleDevis cle, Devis devis)
    {
        var liste = new List<ContactClient>();
        if (cle.TypeCout == "T" || devis.ClientId == 0 && devis.ProspectId == 0) return liste;
        var prospect = devis.ClientId == 0;
        using var read = Lire(cnx, $"""
            SELECT CNLIG, trim(CNCIV), trim(CNNOM), CNOFFRED FROM {Bib}.PRT051F
            WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND RPROSP = ? AND CNTAG <> '*'
            ORDER BY CNLIG
            """, societe, prospect ? 0 : devis.CollectifClient, prospect ? 0 : devis.ClientId, prospect ? devis.ProspectId : 0);
        while (read.Read())
        {
            var nom = read.GetString(1) != "" ? $"{read.GetString(1)} {read.GetString(2)}" : read.GetString(2);
            liste.Add(new ContactClient(read.GetInt32(0), nom, read.GetString(3).Trim() == "O"));
        }
        return liste;
    }

    // ---------- En-tête D5000F ----------
    // Colonnes 0 à 93 : celles de Devis2017, dans le même ordre ; 94 à 107 : montants calculés par DEV100 ;
    // 108 à 111 : DEOPT1 à DEOPT4 ; 112 à 124 : taux du pied enregistrés par DEV100 (lot S2c) ;
    // 125 à 127 : DECAGD, DECADD, DENAEO ; 128 à 133 : fiche client (CREPRE, CTXCO, CINAT, CDOPT4) et prospect (DREPR, DINAT) (lot S3b-2).
    private string RequeteEntete(string? source = null)
    {
        var b = Bib;
        return $"""
            SELECT A.RGEN, A.RCLI, A.RPROSP,
                   CAST(digits(DEDATJ) CONCAT '/' CONCAT digits(DEDATM) CONCAT '/' CONCAT digits(DEDATA) AS char(10) CCSID 1147) AS DATEDEV,
                   A.DECAT, trim(A.DEDES1), trim(A.DEDES2), A.DELRFF, A.DEHAFF, A.DE3CFF,
                   A.DETXGA, B.CMODIR, B.CNOM, B.CTELEP, C.DMODIR, C.DRS, C.DTELEP, trim(d.tlib1), d.ttypdt, DEEMBP, DEQTED,
                   CRIST, CESCOM, CNBJOU, CJOULE, DEUNIT, DEPVR, DEPVRM, defrac, demois, defatl, descat, trim(e.tlib1), decont,
                   DEREPR, Inom, deopt1, deopt2, deopt3, deopt4, denorm, derfim, detrs, mnom, cast(deddem as char(8)), dencar,
                   delrfa, dehafa, trim(detxt), dencah, deinat, deetud, deport, delieu, declal,
                   decodh, denrca, delipc, depli, deppli, decagl, decadl, defrdo, deoffr, deqtbm,
                   detxrp, denmho, dedosp, dedsds, dedsda, dedscs, dedsca, dechef, dechep, deobsp,
                   deopt5, deopt6, deopt7, deopt8, deopt9, deop10, deop11, deop12, deop13, deop14, deop15, deop16, deop17, deop18, deop19, defac,
                   DEDTPA, DEDTPM, DEDTPJ,
                   DEPRA, DEMFG, DEMCO, DEMES, DEMRI, DEMCR, DEMFF, DEMFS, DEMFA, DEMFMA, DEPR, DEPVM, DEPVC, DEPOIP,
                   deopt1, deopt2, deopt3, deopt4,
                   DETCO, DETFG, DETRIS, DETMGM, DETMGC, DETMCR, DETFMA, DETFAD, DETFST, DETFFI, DETESC, DETXHO, DEMTHO,
                   DECAGD, DECADD, DENAEO, B.CREPRE, B.CTXCO, trim(B.CINAT), trim(B.CDOPT4), C.DREPR, trim(C.DINAT)
            FROM {source ?? $"{b}.d5000f"} a
            LEFT OUTER JOIN {b}.aa0003 b ON a.rsoc = b.rsoc AND a.rgen = b.rgen AND a.rcli = b.rcli
            LEFT OUTER JOIN {b}.ax00f c ON a.rsoc = c.rsoc AND a.rprosp = c.rprosp
            LEFT OUTER JOIN {b}.aa0009 d ON a.rsoc = d.rsoc AND a.decat = d.rcat
            LEFT OUTER JOIN {b}.ae0003 e ON a.rsoc = e.rsoc AND a.decat = e.rcat AND a.descat = e.rscat
            LEFT OUTER JOIN {b}.b000f f ON a.rsoc = f.rsoc AND a.derepr = f.rrepr
            LEFT OUTER JOIN {b}.b200f g ON a.rsoc = g.rsoc AND a.detrs = g.rtrans
            LEFT OUTER JOIN {b}.d50002 h ON a.rsoc = h.rsoc AND a.rcout = h.rcout AND a.rdev = h.rdev AND a.rvers = h.rvers AND a.rhypo = h.rhypo
            WHERE {CleDevisSql}
            """;
    }

    private static void LireEntete(LecteurDb2 read, Devis devis, CleDevis cle, ReferentielDevis r)
    {
        devis.Id = cle.Numero;
        devis.Version = cle.Version;
        devis.Hypothese = cle.Hypothese;
        devis.Designation = read.GetString(5);
        devis.Designation2 = read.GetString(6);
        devis.CollectifClient = read.GetInt32(0);
        devis.ClientId = read.GetInt32(1);
        devis.ProspectId = read.GetInt32(2);

        devis.Categorie = new CategorieProduit { Id = read.GetString(4), Designation = read.GetString(17), produit = read.GetString(18).Trim() };
        devis.souscategorie = new SousCategorieProduit { Id = read.GetString(31), Designation = read.GetString(32), categorie = devis.Categorie };
        if (devis.Categorie.produit != "")
            devis.typeProduit = r.GetTypeProduit(devis.Categorie.produit, devis.Categorie.Id);
        devis.representant = new Representant(read.GetInt32(34), read.GetString(35));
        devis.InitialeAgentTech = read.GetString(50);
        devis.etude = read.GetInt32(51);
        devis.typePort = read.GetString(52);
        devis.nombreLieuxLivraison = read.GetInt32(53);
        devis.enlevementAlivrer = read.GetString(54);
        devis.contact = new Contact(read.GetString(33));
        devis.ContactNom = read.GetString(33);

        if (devis.ProspectId > 0)
        {
            devis.tiers = new Prospect
            {
                Id = devis.ProspectId, MotDirecteur = read.GetString(14), RaisonSociale = read.GetString(15), Telephone = read.GetString(16),
                TauxEscompte = 0, TauxRistourne = 0,
                Reglement = new ConditionsReglement { NombreDeJours = 0, JourEcheance = 0, FinDeMois = false, JourArrete = 0 },
            };
        }
        if (devis.ClientId > 0)
        {
            devis.tiers = new Client
            {
                Id = devis.ClientId, Collectif = devis.CollectifClient, MotDirecteur = read.GetString(11), RaisonSociale = read.GetString(12),
                Telephone = read.GetString(13), TauxEscompte = read.GetDecimal(22), TauxRistourne = read.GetDecimal(21),
                Reglement = new ConditionsReglement { NombreDeJours = read.GetInt32(23), JourEcheance = read.GetInt32(24), FinDeMois = false, JourArrete = 0 },
            };
        }

        if (DateTime.TryParseExact(read.GetString(3), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var creation))
            devis.DateCreation = creation;
        var dateDemande = read.GetString(44).Trim();
        if (DateTime.TryParseExact(dateDemande, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var demande))
            devis.DateDemande = demande;

        devis.NombreCarbones = read.GetInt32(45);
        devis.NombreCahiers = read.GetInt32(49);
        devis.formatFini = new FormatFini(read.GetDecimal(7), read.GetDecimal(8), read.GetDecimal(9));
        devis.formatOuvert = new FormatFini(read.GetDecimal(46), read.GetDecimal(47));
        devis.GacheVariable = read.GetInt32(10);
        devis.EmballagePar = read.GetInt32(19);
        devis.Quantite = read.GetInt32(20);
        devis.uniteVente = r.GetUniteVente(read.GetString(25).Trim());
        devis.PVRemisEnUV = read.GetDecimal(26);
        devis.PVRemisMillePlus = read.GetDecimal(27);
        devis.FractionLivraisons = read.GetInt32(28);
        devis.EspacementMois = read.GetInt32(29);
        devis.ModeFacturation = read.GetString(30);
        devis.transporteur = new Transporteur { Id = read.GetInt32(42), RaisonSociale = read.GetString(43) };

        devis.quantiteJuste = read.GetString(36).Trim() == "O";
        devis.productionStockee = read.GetString(37).Trim() == "O";
        devis.sensEnroulement = read.GetString(38);
        devis.enseigne = read.GetString(39);
        devis.norme = new Norme { code = read.GetString(40), nom = read.GetString(40) };
        devis.refImprime = read.GetString(41);
        devis.texteTechnique = read.GetString(48);

        devis.CodeHauteur = read.GetString(55);
        devis.NbCahierAssembler = read.GetInt32(56);
        devis.LiasseParCarnet = read.GetInt32(57);
        devis.NbPli = read.GetDecimal(58);
        devis.TypePli = read.GetString(59);
        devis.CarollGauche = read.GetInt32(60);
        devis.CarollDroite = read.GetInt32(61);
        devis.FraisDossier = read.GetString(62);
        devis.OffreAEditer = read.GetString(63);
        devis.QteSupOuMille = read.GetString(64);
        devis.TauxCommRep = read.GetDecimal(65);
        devis.NomHonoraire = read.GetString(66);
        devis.DossierPrecedent = read.GetInt32(67);
        devis.DelaiDemandeSemaines = read.GetInt32(68);
        devis.DelaiDemandeJours = read.GetInt32(69);
        devis.DelaiConfirmeSemaines = read.GetInt32(70);
        devis.DelaiConfirmeJours = read.GetInt32(71);
        devis.CheminFaconnage = read.GetString(72);
        devis.CheminPrepresse = read.GetString(73);
        devis.ObservationPrix = read.GetString(74);
        devis.Option1 = read.GetString(108);
        devis.Option2 = read.GetString(109);
        devis.Option3 = read.GetString(110);
        devis.Option4 = read.GetString(111);
        devis.Option5 = read.GetString(75);
        devis.Option6 = read.GetString(76);
        devis.Option7 = read.GetString(77);
        devis.Option8 = read.GetString(78);
        devis.Option9 = read.GetString(79);
        devis.Option10 = read.GetString(80);
        devis.Option11 = read.GetString(81);
        devis.Option12 = read.GetString(82);
        devis.Option13 = read.GetString(83);
        devis.Option14 = read.GetString(84);
        devis.Option15 = read.GetString(85);
        devis.Option16 = read.GetString(86);
        devis.Option17 = read.GetString(87);
        devis.Option18 = read.GetString(88);
        devis.Option19 = read.GetString(89);
        devis.DestinationFacturation = read.GetString(90);
        devis.CarollGaucheDT = read.GetString(125);
        devis.CarollDroiteDT = read.GetString(126);
        devis.AdresseOffre = read.GetInt32(127);

        // Date de proposition des prix (DEDTPA / DEDTPM / DEDTPJ)
        int a = read.GetInt32(91), m = read.GetInt32(92), j = read.GetInt32(93);
        if (a is > 0 and <= 9999 && m is >= 1 and <= 12 && j >= 1 && j <= DateTime.DaysInMonth(a, m))
            devis.DateProposition = new DateTime(a, m, j);
    }

    // ---------- Éléments D60001 (+ outils D6001C) ----------
    // Colonnes 0 à 43 : celles de Devis2017 ; 44 à 46 : DDNTR, DDNML, DDPDSP (valeurs DEV100) ;
    // 47 à 72 : colonnes jamais relues par Devis2017 ; 73 à 75 : zones des précalculs DEV100 (lot S2a) ;
    // 76 à 78 : zones de CALNTR / SPPROP (lot S2b) ; 79 : DDHSTK (valorisation du papier, lot S2c) ;
    // 80, 81 : DDDA, DDCO (papier, lot S3c-1) ; 82 à 85 : DDTYBA, DDBOFL, DDPRPI, DDFIPR (imposition, lot S3c-7).
    private string RequeteElements(string? source = null)
    {
        var b = Bib;
        return $"""
            SELECT A.RELMT, DDDESI, trim(DDSORT), trim(DDSSOR), DDFOUB, DDGRAM, trim(DDCOUL),
                   DDPROV, DDPAPI, DDLRFP, DDHAFP, DDCRO, DDCVO, DDCBAS, trim(DDSECT),
                   DDPOSE, DDLRFT, DDHAFT, DDIDEM, DDPAGE, DDLRFO, DDHAFO, DDLRFF,
                   DDHAFF, DD3CFF, DDEPAIS, DDUNEPAI, DDQTEE, DDNBFT, DDGACV, DDNTR,
                   DDNTRG, DDPA, DDCON, DDUA, DDPROV, DDSENS, DDNOUT, DDNOU1, DDNOU2, DDLRFA, DDHAFA, DDPOSL, DDPOSH,
                   DDNTR, DDNML, DDPDSP,
                   DDBCK, DDPLI, DDDOUG, DDFOND, DDLOUH, DDFRN, DDCOMM,
                   DDOPT1, DDOPT2, DDOPT3, DDOPT4, DDOPT5, DDOPT6, DDOPT7, DDOPT8, DDOPT9,
                   DDOP10, DDOP11, DDOP12, DDOP13, DDOP14, DDOP15, DDOP16, DDOP17, DDOP18, DDOP19,
                   DDPQDF, DDCLDF, DDVIR, DDTFON, DDFFXX, DDNTRM, DDHSTK, DDDA, DDCO, DDTYBA, DDBOFL, DDPRPI, DDFIPR, DDTDG
            FROM {source ?? $"{b}.d60001"} a
            LEFT OUTER JOIN {b}.d6001C b ON a.rsoc = b.rsoc AND a.rcout = b.rcout AND a.rdev = b.rdev AND a.rvers = b.rvers
                 AND a.rhypo = b.rhypo AND a.relmt = b.relmt
            WHERE {CleDevisSql} AND a.relmt NOT IN (31, 32)
            ORDER BY a.relmt
            """;
    }

    private static ElementDevis LireElement(LecteurDb2 read, Devis devis, ReferentielDevis r)
    {
        var element = new ElementDevis(devis);
        element.Id = read.GetInt32(0);
        element.Designation = read.GetString(1);
        element.CouleursRecto = read.GetInt32(11);
        element.CouleursVerso = read.GetInt32(12);
        element.CouleursBascule = read.GetInt32(13);
        element.ElementsIdentiques = read.GetInt32(18);
        element.Pages = read.GetInt32(19);
        element.Poses = read.GetInt32(15);

        element.support = new SupportDevis();
        element.support.Format = new FormatBase(read.GetDecimal(9), read.GetDecimal(10), FormatBase.UNITEMM);
        var codeSorte = read.GetString(2).Trim();
        var codeSousSorte = read.GetString(3).Trim();
        element.SansPapier = codeSorte == "*";
        if (!element.SansPapier && codeSorte != "")
            element.support.sousSorte = r.GetSousSorte(codeSorte, codeSousSorte);
        element.support.grammage = read.GetInt32(5);
        element.support.coloris = read.GetString(6);
        element.support.epaisseur = new Epaisseur { Longueur = read.GetDecimal(25), Unite = read.GetString(26) };
        element.CodePapier = read.GetInt32(8);
        element.support.NonCode = element.CodePapier == 999999;
        element.support.PrixAchat = read.GetDecimal(32);
        element.support.UniteAchat = read.GetString(34);
        element.support.ConditionnePar = read.GetInt32(33);
        element.support.Provenance = read.GetString(35);

        element.typeElement = read.GetString(36);   // DDSENS = type d'élément métier (CL, IN, JA…), pas le sens de fibre
        element.codeOutil = read.GetInt32(37);
        element.codeOutil1 = read.GetInt32(38);
        element.codeOutil2 = read.GetInt32(39);

        element.formatDeveloppe = new FormatBase(read.GetDecimal(40), read.GetDecimal(41), FormatBase.UNITEMM);
        element.FeuilleOuBobine = read.GetString(4).Trim();
        element.NbPoseLargeur = read.GetInt32(42);
        element.NbPoseHauteur = read.GetInt32(43);

        element.formatTirage = new FormatBase(read.GetDecimal(16), read.GetDecimal(17), FormatBase.UNITEMM);
        element.formatOuvert = new FormatBase(read.GetDecimal(20), read.GetDecimal(21), FormatBase.UNITEMM);
        element.formatFini = new FormatFini(read.GetDecimal(22), read.GetDecimal(23), read.GetDecimal(24));

        // Lot S5a : machine non saisie (élément vierge ; DEV100 ne contrôle pas une machine à blanc) : aucune machine
        element.machineImpression = read.GetString(14).Trim() == "" ? null! : r.GetMachineImpression(read.GetString(14));
        element.SansImpression = read.GetString(14) == "***";

        element.Quantite = read.GetInt32(27);
        element.NbFeuilles = read.GetInt32(28);
        element.GacheVariable = read.GetInt32(29);
        element.ToursGacheFixe = read.GetInt32(31);

        element.ImpressionAConstituer = false;
        element.ImpressionAValoriser = false;
        if (!element.SansImpression && element.machineImpression is not null)
            element.rubriqueImpression = ImpressionDevis.RubriqueImpression(r, element, element.machineImpression);

        // CORRECTION : colonnes présentes dans le modèle Devis2017 mais jamais relues
        element.BlancCoulCarbone = read.GetString(47);
        element.Coloris = read.GetString(6);
        element.Provenance = read.GetString(7);
        element.FormatPapier = new FormatBase(read.GetDecimal(9), read.GetDecimal(10), FormatBase.UNITEMM);
        element.TypePli = read.GetString(48);
        element.Depassant = read.GetString(49);
        element.FondPerdu = read.GetString(50);
        element.SensPoses = read.GetString(51);
        element.Fournisseur = read.GetInt32(52);
        element.UniteAchat = read.GetString(34);
        element.PrixAchat = read.GetDecimal(32);
        element.Commentaire = read.GetString(53);
        element.Epaisseur = read.GetInt32(25);
        element.Grammage = read.GetInt32(5);
        element.Sorte = codeSorte;
        element.SousSorte = codeSousSorte;
        element.Option1 = read.GetString(54);
        element.Option2 = read.GetString(55);
        element.Option3 = read.GetString(56);
        element.Option4 = read.GetString(57);
        element.Option5 = read.GetString(58);
        element.Option6 = read.GetString(59);
        element.Option7 = read.GetString(60);
        element.Option8 = read.GetString(61);
        element.Option9 = read.GetString(62);
        element.Option10 = read.GetString(63);
        element.Option11 = read.GetString(64);
        element.Option12 = read.GetString(65);
        element.Option13 = read.GetString(66);
        element.Option14 = read.GetString(67);
        element.Option15 = read.GetString(68);
        element.Option16 = read.GetString(69);
        element.Option17 = read.GetString(70);
        element.Option18 = read.GetString(71);
        element.Option19 = read.GetString(72);

        // AJOUT lot S2a : zones lues par les précalculs NPQ / NLA / F01 / F02 (PRECALC de DEV100)
        element.PlaquesDifferentes = read.GetInt32(73);
        element.CouleursDifferentes = read.GetInt32(74);
        element.VersoIdentique = read.GetString(75).Trim();
        element.RectoVersoIdentique = element.VersoIdentique == "O";
        // AJOUT lot S2b : zones lues par CALNTR / SPPROP de DEV100
        element.TailleFondPerdu = read.GetDecimal(76);
        element.FraisFixesMultiplies = read.GetString(77).Trim();
        element.PapierStocke = read.GetString(79).Trim();   // AJOUT lot S2c
        element.DateAchat = read.GetInt32(80);              // AJOUT lot S3c-1
        element.Conditionnement = read.GetString(81).Trim();
        element.TypeBascule = read.GetString(82).Trim();    // AJOUT lot S3c-7
        element.BordFeuille = read.GetInt32(83);
        element.PrisePince = read.GetInt32(84);
        element.FinPression = read.GetInt32(85);
        element.TailleDepassant = read.GetDecimal(86);     // AJOUT lot S3c-9
        return element;
    }

    // ---------- Étapes, rubriques choisies et lignes de fabrication D60002 (+ étapes D60001P) ----------
    // Colonnes 0 à 36 : celles de Devis2017 ; 37 : DDVALO (valeur DEV100) ; 38 : DDCOEF (coefficient matière, lot S2b).
    // Revue du 09/11 : lignes d'une rubrique par n° (DDLIG) : les réponses de la rubrique sont celles de sa première ligne,
    // comme DEV100 (TRUP / TVP à la lecture de D60002F1) ; sans ce tri, la ligne qui les fournissait était quelconque.
    private void ChargerRubriquesChoisies(OdbcConnection cnx, int societe, CleDevis cle, ElementDevis element, ReferentielDevis r,
        List<string> anomalies, List<ValeursEnregistreesLigne> enregistrees)
    {
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT DDLIG, DDTYPL, DDREF, DDREGL, DDNBR, DDTPS, DDCADH, DDQTED,
                   DDDIV, DDCOMF, DDPXFP, DDPXF, DDQP, DDPRMA, DDPRMO, DDBASE, DDRSQT,
                   DDRSMP, DDRUBF, DDRES1, DDRES2, DDRES3, DDRES4, DDRES5, DDPGAV,
                   DDNSEQ, DDPERF, DDPERV, trim(substr(DDTREP, 1, 1)), trim(substr(DDTREP, 2, 1)), trim(substr(DDTREP, 3, 1)),
                   trim(substr(DDTREP, 4, 1)), trim(substr(DDTREP, 5, 1)), DDAP, DDSEQ,
                   CASE WHEN b.dpord IS NULL THEN 0 ELSE b.dpord END AS dpord,
                   CASE WHEN dpopep IS NULL THEN '9999' ELSE trim(dpopep) END AS dpopep,
                   DDVALO, DDCOEF, COALESCE(DDMDIF, ' '), trim(DDLBRF)
            FROM {b}.d60002 a
            LEFT OUTER JOIN {b}.d60001p b ON a.rsoc = b.rsoc AND a.rdev = b.rdev AND a.rcout = b.rcout AND a.rvers = b.rvers
                 AND a.rhypo = b.rhypo AND a.relmt = b.relmt AND ddordp = dpord
            WHERE {CleDevisSql} AND a.relmt = ?
            ORDER BY a.relmt, dpord, ddrubf, ddlig
            """, [.. Cle(societe, cle), element.Id]);

        var ordre = 0;
        var rubc = new RubriqueChoisie();
        var fin = !read.Read();
        while (!fin)
        {
            var etape = new EtapeProcess(element);
            etape.Etape = read.GetString(36);
            ordre += 10;                       // Devis2017 renumérote les étapes de 10 en 10
            etape.Ordre = ordre;
            var savOrd = read.GetInt32(35);
            var savRub = 0;
            RubriqueChoisie? rubLibre = null;   // lignes hors rubrique de l'étape (lot S2b)

            while (!fin && read.GetInt32(35) == savOrd)
            {
                var tmpRub = read.GetInt32(18);
                if (tmpRub != savRub)
                {
                    rubc = new RubriqueChoisie(etape);
                    rubc.rubrique = r.GetRubrique(tmpRub);
                    rubc.Reponses[0] = read.GetDecimal(19);
                    rubc.Reponses[1] = read.GetDecimal(20);
                    rubc.Reponses[2] = read.GetDecimal(21);
                    rubc.Reponses[3] = read.GetDecimal(22);
                    rubc.Reponses[4] = read.GetDecimal(23);
                    rubc.SequenceGache = read.GetInt32(25);
                    rubc.TauxGacheVariable = read.GetDecimal(24);

                    // Lien machine (cadence, gâche) : celui de la machine d'impression de l'élément, sinon le lien non lié
                    if (tmpRub != 0)
                    {
                        if (rubc.rubrique is null)
                        {
                            anomalies.Add($"Élément {element.Id} : rubrique {tmpRub} introuvable dans le paramétrage");
                        }
                        else
                        {
                            rubc.lienMachineUtilise =
                                Seul(rubc.rubrique.LiensMachine.Where(x => x.LieMachine && x.machine == element.machineImpression))
                                ?? Seul(rubc.rubrique.LiensMachine.Where(x => !x.LieMachine));
                            if (rubc.lienMachineUtilise != null)
                            {
                                rubc.ReductionCadence = rubc.lienMachineUtilise.ReductionCadence;
                                rubc.typeReductionCadence = rubc.lienMachineUtilise.TypeReductionCadence;
                                rubc.LieMachine = rubc.lienMachineUtilise.LieMachine;
                            }
                            else
                            {
                                anomalies.Add($"Élément {element.Id} : rubrique {tmpRub} sans lien machine utilisable");
                            }
                        }
                        etape.RubriquesChoisies.Add(rubc);
                    }
                    savRub = tmpRub;
                }

                while (!fin && read.GetInt32(35) == savOrd && read.GetInt32(18) == savRub)
                {
                    enregistrees.Add(new ValeursEnregistreesLigne(element.Id, read.GetInt32(0), read.GetString(1), read.GetString(2),
                        read.GetDecimal(16), read.GetDecimal(17), read.GetDecimal(37), read.GetDecimal(13), read.GetDecimal(14),
                        read.GetDecimal(15), read.GetDecimal(4), read.GetDecimal(5), read.GetDecimal(6), read.GetDecimal(7), read.GetDecimal(8)));

                    var ligne = LigneFabricationFactory.CreateLigneFabrication(element, read.GetString(1));
                    if (ligne != null)
                    {
                        ligne.NumeroLigne = read.GetInt32(0);
                        ligne.Forcee = read.GetString(39) == "*";   // DDMDIF : ligne modifiée à la main (revue du 09/11)
                        // AJOUT lot S2b : gâche progressive de la ligne (SPGAcetape de DEV100), lue par SPPROP
                        ligne.GacheProgressive = read.GetDecimal(24);
                        ligne.GacheFixeApresEtape = read.GetDecimal(26);
                        ligne.GacheEtape = read.GetDecimal(27);
                        ligne.BaseCalcul = read.GetDecimal(15);
                        ligne.BaseCalculMP = 0.0M;
                        ligne.Nombre = read.GetDecimal(4);
                        ligne.TempsUnitaire = read.GetDecimal(5);
                        ligne.Cadence = read.GetDecimal(6);
                        ligne.Quantite = read.GetDecimal(7);
                        ligne.Diviseur = read.GetDecimal(8);
                        ligne.Commentaire = read.GetString(9);
                        ligne.Resultat = read.GetDecimal(16);
                        ligne.ResultatMP = read.GetDecimal(17) / 100;   // DDRSMP = TNRSM2 × 100
                        ligne.regle = r.GetRegle(read.GetString(3));
                        if (ligne.regle == null)
                        {
                            anomalies.Add($"Élément {element.Id}, ligne {ligne.NumeroLigne} : règle de calcul « {read.GetString(3).Trim()} » introuvable (ligne ignorée)");
                        }
                        else
                        {
                            ligne.ReponseNombre = Reponse(read.GetString(28));
                            ligne.ReponseTemps = Reponse(read.GetString(29));
                            ligne.ReponseCadence = Reponse(read.GetString(30));
                            ligne.ReponseQuantite = Reponse(read.GetString(31));
                            ligne.ReponseDiviseur = Reponse(read.GetString(32));

                            switch (ligne)
                            {
                                case LigneFabricationOperation o:
                                    o.operationMachine = r.GetOperationMachine(read.GetString(2));
                                    break;
                                case LigneFabricationMatiere m:
                                    // Recette du 18/11 : matière non codée (999999) : libellé de la ligne (DDLBRF), pas d'anomalie
                                    m.matiere = read.GetString(2).Trim() == "999999" ? null : r.GetMatiereDesLignes(read.GetString(2).Trim());
                                    if (m.matiere is null) m.Libelle = read.GetString(40);
                                    m.PrixAchat = read.GetDecimal(10);
                                    // CORRECTION (lot S2b) : coefficient enregistré dans la ligne (DDCOEF), comme le prix (DDPXFP)
                                    m.Coefficient = read.GetDecimal(38) > 0 ? read.GetDecimal(38) : m.matiere == null ? 1 : m.matiere.Coefficient;
                                    break;
                                case LigneFabricationSousTraitance s:
                                    // Lot sous-traitance : non codée (opération 999) : fournisseur + libellé de la ligne (DDLBRF)
                                    s.operationSousTraitance = SousTraitanceDevis.EstNonCodee(read.GetString(2))
                                        && int.TryParse(read.GetString(2)[..3], out var frnNonCodee)
                                        ? SousTraitanceDevis.OperationNonCodee(r, frnNonCodee, read.GetString(40))
                                        : r.GetOperationSousTraitance(read.GetString(2));
                                    s.PrixFixe = read.GetDecimal(10);
                                    s.PrixProp = read.GetDecimal(11);
                                    s.QuantiteProp = read.GetDecimal(12);
                                    break;
                            }

                            ligne.Sequence = read.GetInt32(34);
                            if (ligne.regle.DependantQuantite || ligne.regle.DependantFormat)
                                element.PropertyChanged += ligne.ElementDevis_PropertyChanged;

                            // Lignes d'impression : rubrique 0 et DDAP = « I »
                            if (tmpRub == 0 && read.GetString(33) == "I") element.LignesImpression.Add(ligne);
                            else
                            {
                                // CORRECTION (lot S2b) : une ligne hors rubrique (rubrique 0, hors impression) était ajoutée à une
                                // rubrique jamais rattachée à l'étape, donc perdue (ex. sous-traitance non codée saisie à la main)
                                if (tmpRub == 0)
                                {
                                    if (rubLibre is null) { rubLibre = new RubriqueChoisie(etape); etape.RubriquesChoisies.Add(rubLibre); }
                                    rubLibre.LignesFabrication.Add(ligne);
                                }
                                else rubc.LignesFabrication.Add(ligne);
                            }
                        }
                    }
                    fin = !read.Read();
                }
            }
            element.EtapesProcess.Add(etape);
        }
        foreach (var choisie in RubriquesDevis.Choisies(element)) RubriquesDevis.RetrouverReponsesMatiere(choisie);
    }

    // Port du devis : somme des montants de port des lignes de livraison (D50001.DEMTP1 = V(29) de DEV100), lot S2c
    private decimal LirePort(OdbcConnection cnx, int societe, CleDevis cle)
    {
        using var read = Lire(cnx, $"SELECT COALESCE(SUM(DEMTP1), 0) FROM {Bib}.D50001 a WHERE {CleDevisSql}", Cle(societe, cle));
        return read.Read() ? read.GetDecimal(0) : 0;
    }

    // Livraisons D50001 (lots S3b-1) : adresse, critères et montants du port, avec le n° d'enregistrement relatif pour les
    // réécrire (la clé RSOC … RHYPO + DEPRIO n'est pas unique)
    private List<LivraisonDevis> LireLivraisons(OdbcConnection cnx, int societe, CleDevis cle)
    {
        var liste = new List<LivraisonDevis>();
        using var read = Lire(cnx, $"""
            SELECT RRN(a), DEPRIO, DEQTEL, trim(DEDEP), DEBART, DETRSA, trim(DEFJ), trim(DERS), trim(DERUE1), trim(DERUE2),
                   trim(DEPOST), trim(DEVILL), trim(DECOMM), trim(DECOM2), trim(DECOM3), trim(DEUNPX), DEMTP1, DEMTPM, DEPDSL, DEPDPP
            FROM {Bib}.D50001 a WHERE {CleDevisSql}
            ORDER BY DEPRIO, RRN(a)
            """, Cle(societe, cle));
        while (read.Read())
            liste.Add(new LivraisonDevis
            {
                Rrn = read.GetInt64(0), Priorite = read.GetInt32(1), Quantite = read.GetDecimal(2), Departement = read.GetString(3),
                Bareme = read.GetInt32(4), Transporteur = read.GetInt32(5), FormeJuridique = read.GetString(6),
                RaisonSociale = read.GetString(7), Rue1 = read.GetString(8), Rue2 = read.GetString(9), CodePostal = read.GetString(10),
                Ville = read.GetString(11), Observation1 = read.GetString(12), Observation2 = read.GetString(13),
                Observation3 = read.GetString(14), UnitePrix = read.GetString(15), MontantPort = read.GetDecimal(16),
                MontantPortMillePlus = read.GetDecimal(17), PoidsALivrer = read.GetDecimal(18), PoidsPayantPour = read.GetDecimal(19),
            });
        return liste;
    }

    // Adresses de livraison possibles (lot S3b-1c) : facturation et carnet du client (AA0003, A500L1), routeur (PRT090L1),
    // ou adresse du prospect (AX00F). Devis type : aucune.
    private AdressesClient LireAdresses(OdbcConnection cnx, int societe, CleDevis cle, Devis devis)
    {
        var b = Bib;
        if (cle.TypeCout != "T" && devis.ClientId == 0 && devis.ProspectId != 0)
        {
            using var rp = Lire(cnx, $"""
                SELECT trim(DFJ), trim(DRS), trim(DRUE1), trim(DRUE2), trim(DPOSTA), trim(DVILLE), trim(DBAR), trim(DDEPT)
                FROM {b}.AX00F WHERE RSOC = ? AND RPROSP = ?
                """, societe, devis.ProspectId);
            if (!rp.Read()) return AdressesClient.Vide with { Prospect = true };
            int.TryParse(rp.GetString(6), out var bareme);
            return AdressesClient.Vide with
            {
                Prospect = true,
                Facturation = new AdresseLivraison(0, rp.GetString(0), rp.GetString(1), rp.GetString(2), rp.GetString(3),
                    rp.GetString(4), rp.GetString(5), bareme, rp.GetString(7)),
            };
        }
        if (devis.ClientId == 0) return AdressesClient.Vide;

        AdresseLivraison facturation;
        int defaut, routeur;
        using (var rc = Lire(cnx, $"""
                   SELECT trim(CFJ), trim(CNOM), trim(CRUE1), trim(CRUE2), trim(CPOSTA), trim(CVILLE), CODBAR, trim(CDEPT),
                          trim(CCOMTR), trim(CCOMT2), trim(CCOMT3), CDNAL, CNROUT
                   FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?
                   """, societe, devis.CollectifClient, devis.ClientId))
        {
            if (!rc.Read()) return AdressesClient.Vide;
            var cp = rc.GetString(4);
            var dept = rc.GetString(7) != "" ? rc.GetString(7) : (cp.Length >= 2 ? cp[..2] : cp);   // MOVEL CPOSTA dans 2 car.
            facturation = new AdresseLivraison(0, rc.GetString(0), rc.GetString(1), rc.GetString(2), rc.GetString(3), cp,
                rc.GetString(5), rc.GetInt32(6) != 0 ? rc.GetInt32(6) : 1, dept, rc.GetString(8), rc.GetString(9), rc.GetString(10));
            defaut = rc.GetInt32(11);
            routeur = rc.GetInt32(12);
        }

        var carnet = new List<AdresseLivraison>();
        using (var ra = Lire(cnx, $"""
                   SELECT ALNLIG, trim(ALFJ), trim(ALRS), trim(ALRUE1), trim(ALRUE2), trim(ALPOST), trim(ALVILL), ALBART, trim(ALDEP),
                          trim(ALCOMM), trim(ALCOM2), trim(ALCOM3)
                   FROM {b}.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND ALTAG = ' '
                   ORDER BY ALNLIG
                   """, societe, devis.CollectifClient, devis.ClientId))
            while (ra.Read())
                carnet.Add(new AdresseLivraison(ra.GetInt32(0), ra.GetString(1), ra.GetString(2), ra.GetString(3), ra.GetString(4),
                    ra.GetString(5), ra.GetString(6), ra.GetInt32(7), ra.GetString(8), ra.GetString(9), ra.GetString(10), ra.GetString(11)));

        AdresseLivraison? adresseRouteur = null;
        if (routeur > 0)
        {
            using var rr = Lire(cnx, $"""
                SELECT trim(RTFJ), trim(RTRS), trim(RTRUE1), trim(RTRUE2), trim(RTPOST), trim(RTVILL), RTBART, trim(RTDEP), trim(RTCOMM)
                FROM {b}.PRT090F WHERE RSOC = ? AND RRTR = ? AND RTTAG = ' '
                """, societe, routeur);
            if (rr.Read())
                adresseRouteur = new AdresseLivraison(0, rr.GetString(0), rr.GetString(1), rr.GetString(2), rr.GetString(3),
                    rr.GetString(4), rr.GetString(5), rr.GetInt32(6) != 0 ? rr.GetInt32(6) : 1, rr.GetString(7), rr.GetString(8));
        }
        return new AdressesClient(false, facturation, defaut, routeur, adresseRouteur, carnet);
    }

    // Perte de fin de bobine (AA0002.TPPERB) : type de produit + catégorie, à défaut catégorie à blanc (précalcul NCB)
    private decimal LirePerteBobine(OdbcConnection cnx, int societe, Devis devis)
    {
        var typeProduit = devis.Categorie?.produit ?? "";
        if (typeProduit == "") return 0;
        var b = Bib;
        using var read = Lire(cnx, $"""
            SELECT TPPERB FROM {b}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT = ?
            UNION ALL
            SELECT TPPERB FROM {b}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT = ' '
            """, societe, typeProduit, devis.Categorie!.Id, societe, typeProduit);
        while (read.Read())
        {
            var p = read.GetDecimal(0);
            if (p > 0) return p;
        }
        return 0;
    }

    // Réponse 1 à 5 utilisée par une boîte de la ligne (DDTREP), 0 si aucune
    private static int Reponse(string valeur) => int.TryParse(valeur, out var n) ? n : 0;

    private static T? Seul<T>(IEnumerable<T> source) where T : class
    {
        var deux = source.Take(2).ToList();
        return deux.Count == 1 ? deux[0] : null;
    }

    // ---------- Frais annexes D50005 : par devis et version, sans hypothèse (lot S3c-3) ----------
    private List<LigneFrais> LireFraisAnnexes(OdbcConnection cnx, int societe, CleDevis cle)
    {
        using var read = Lire(cnx, $"""
            SELECT trim(F15ART), trim(F15DES), F15QTE, F15PRU, F15PMA, F15PVT FROM {Bib}.D50005
            WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? ORDER BY F15LIG
            """, societe, cle.TypeCout, cle.Numero, cle.Version);
        var liste = new List<LigneFrais>();
        while (read.Read())
            liste.Add(new LigneFrais
            {
                Article = read.GetString(0), Designation = read.GetString(1), Quantite = read.GetInt32(2),
                PrixUnitaire = read.GetDecimal(3), Marge = read.GetDecimal(4), PrixVente = read.GetDecimal(5),
            });
        return liste;
    }

    // ---------- Lot S5d : coefficients prix (D50009, par version) et marges par poste (D50003, par hypothèse) ----------
    private CoefficientsPrix? LireCoefficientsPrix(OdbcConnection cnx, int societe, CleDevis cle)
    {
        using var read = Lire(cnx, $"""
            SELECT DPBASE, DPCOE1, DPCOE2, DPCOE3, DPCOE4, DPCOE5, DPCOE6, DPCOE7, DPCOE8, DPCOE9, DPCO10 FROM {Bib}.D50009
            WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?
            """, societe, cle.TypeCout, cle.Numero, cle.Version);
        return read.Read() ? Coefficients(read) : null;
    }

    private static CoefficientsPrix Coefficients(LecteurDb2 read) =>
        new(read.GetString(0), [.. Enumerable.Range(1, CoefficientsPrix.Nombre).Select(read.GetDecimal)]);

    // DEV042 : coefficients de la catégorie, sinon de la catégorie « ** » (F5 de la fenêtre F14, création) ; vide si absents
    public CoefficientsPrix LireCoefficientsCategorie(int societe, string categorie)
    {
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        foreach (var cat in new[] { (categorie ?? "").Trim().ToUpperInvariant(), "**" }.Where(x => x != "").Distinct())
        {
            try
            {
                using var read = Lire(cnx, $"""
                    SELECT CMBASE, CMCOE1, CMCOE2, CMCOE3, CMCOE4, CMCOE5, CMCOE6, CMCOE7, CMCOE8, CMCOE9, CMCO10 FROM {Bib}.DEV042
                    WHERE RSOC = ? AND RCAT = ?
                    """, societe, cat);
                if (read.Read()) return Coefficients(read);
            }
            catch (OdbcException) { return CoefficientsPrix.Vide; }   // DEV042 absente (comme CreationDevisDb2)
        }
        return CoefficientsPrix.Vide;
    }

    private Dictionary<string, decimal> LireMargesPostes(OdbcConnection cnx, int societe, CleDevis cle)
    {
        var marges = new Dictionary<string, decimal>();
        using var read = Lire(cnx, $"""
            SELECT DCREF, DCCOF1 FROM {Bib}.D50003 WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?
            """, societe, cle.TypeCout, cle.Numero, cle.Version, cle.Hypothese);
        while (read.Read())
            if (read.GetString(0).Trim() != "") marges.TryAdd(MargesPostes.Code(read.GetString(0)), read.GetDecimal(1));
        return marges;
    }

    // Recette du 13/11 : cahier des charges du client (A550R) : chapitres CLICCE, titre CCCHAP, lignes CLICCD non vides
    public List<ChapitreCahierDesCharges> LireCahierDesCharges(int societe, int general, int client)
    {
        // Une seule requête : chapitres et leurs lignes non vides (un chapitre sans ligne n'est pas affiché, comme A550R)
        var chapitres = new List<(string Code, string Titre, List<string> Lignes)>();
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"""
            SELECT e.CCACOD, COALESCE(c.TCCLIB, ''),
                   e.CCADEV, COALESCE(c.TCADEV, ''), e.CCADOS, COALESCE(c.TCADOS, ''), e.CCABL, COALESCE(c.TCABL, ''),
                   e.CCAFAC, COALESCE(c.TCAFAC, ''), e.CCAAU4, COALESCE(c.TCAAU4, ''), d.CCLIB
            FROM {Bib}.CLICCE e
            LEFT JOIN {Bib}.CCCHAP c ON c.RSOC = e.RSOC AND c.TCCHAP = e.CCACOD
            JOIN {Bib}.CLICCD d ON d.RSOC = e.RSOC AND d.RGEN = e.RGEN AND d.RCLI = e.RCLI AND d.CCACOD = e.CCACOD AND d.CCLIB <> ' '
            WHERE e.RSOC = ? AND e.RGEN = ? AND e.RCLI = ?
            ORDER BY e.CCACOD, d.CCNLIG
            """, societe, general, client);
        while (read.Read())
        {
            string I(int i) => CahierDesCharges.Indicateur(read.GetString(i), read.GetString(i + 1));
            if (!CahierDesCharges.Affiche(I(2), I(4), I(6), I(8), I(10))) continue;
            var code = read.GetString(0).Trim();
            if (chapitres.Count == 0 || chapitres[^1].Code != code)
            {
                var titre = read.GetString(1).Trim();
                chapitres.Add((code, titre == "" ? code : titre, []));
            }
            chapitres[^1].Lignes.Add(read.GetString(12).TrimEnd());
        }
        return [.. chapitres.Select(c => new ChapitreCahierDesCharges(c.Code, c.Titre, c.Lignes))];
    }

    // Désignations des articles SPF010 (contrôle Spctl19 des frais annexes), lot S3c-3
    public Dictionary<string, string> LireArticles(int societe, IEnumerable<string> codes)
    {
        var resultat = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        foreach (var article in codes.Distinct())
        {
            using var read = Lire(cnx, $"SELECT trim(ADES) FROM {Bib}.SPF010 WHERE RSOC = ? AND AARTIC = ? FETCH FIRST 1 ROW ONLY", societe, article);
            if (read.Read()) resultat[article] = read.GetString(0);
        }
        return resultat;
    }

    // Recherche des articles (F4 des frais annexes : SPF010R de DEV100, appelé avec stocké = 'N'), lots S3c-5 et S5e.
    // Sélection SPSEL : article non stocké (ASTK = 'N'), jamais AREMPL = 'C'. Critères combinés (cf. CriteresArticleFrais) :
    // famille / sous-famille exactes, article et référence imprimée « commence par », client (AGEN, ACLI), n° de produit,
    // mots de la désignation dans ADES ou l'un des 19 descriptifs (SPRQS), format fini exact. 201 lignes au plus.
    public List<ArticleFrais> RechercherArticles(int societe, CriteresArticleFrais criteres)
    {
        var c = RechercheArticlesFrais.Normaliser(criteres);
        var conditions = new List<string>();
        var valeurs = new List<object?> { societe };
        void Ajouter(string condition, object valeur) { conditions.Add(condition); valeurs.Add(valeur); }
        if (c.Famille != "") Ajouter("a.AFAM = ?", c.Famille);
        if (c.SousFamille != "") Ajouter("a.ASFAM = ?", c.SousFamille);
        if (c.Article != "") Ajouter(@"a.AARTIC LIKE ? ESCAPE '\'", RechercheArticlesFrais.Echapper(c.Article) + "%");
        if (c.CompteGeneral > 0) Ajouter("a.AGEN = ?", c.CompteGeneral);
        if (c.CompteClient > 0) Ajouter("a.ACLI = ?", c.CompteClient);
        if (c.ReferenceImprime != "") Ajouter(@"a.ARFIMP LIKE ? ESCAPE '\'", RechercheArticlesFrais.Echapper(c.ReferenceImprime) + "%");
        if (c.Modele > 0) Ajouter("a.AMODEL = ?", c.Modele);
        foreach (var motif in RechercheArticlesFrais.Motifs(c.Designation))
        {
            conditions.Add("(" + string.Join(" OR ", RechercheArticlesFrais.ZonesDesignation.Select(z => $@"LOWER(a.{z}) LIKE ? ESCAPE '\'")) + ")");
            valeurs.AddRange(RechercheArticlesFrais.ZonesDesignation.Select(_ => (object?)motif));
        }
        if (c.Largeur > 0) Ajouter("a.ALRFF = ?", c.Largeur);
        if (c.Hauteur > 0) Ajouter("a.AHAFF = ?", c.Hauteur);
        if (c.TroisiemeCote > 0) Ajouter("a.A3COTE = ?", c.TroisiemeCote);
        var tri = RechercheArticlesFrais.Tri(c) switch
        {
            TriArticlesFrais.Famille => "a.AFAM, a.ASFAM, a.AARTIC, a.AINDIC",
            TriArticlesFrais.Client => "a.AGEN, a.ACLI, a.AARTIC, a.AINDIC",
            TriArticlesFrais.ReferenceImprime => "a.ARFIMP, a.AARTIC, a.AINDIC",
            TriArticlesFrais.Designation => "a.ADES, a.AARTIC, a.AINDIC",
            TriArticlesFrais.Modele => "a.AMODEL, a.AARTIC, a.AINDIC",
            _ => "a.AARTIC, a.AINDIC",
        };
        using var cnx = BaseDb2.Connexion(config);
        cnx.Ouvrir();
        using var read = Lire(cnx, $"""
            SELECT trim(a.AARTIC), trim(a.ADES), a.APRVT, trim(a.AINDIC), trim(a.AFAM), trim(a.ASFAM), a.AGEN, a.ACLI,
                   trim(COALESCE(c.CMODIR, '')), a.AMODEL, trim(a.ARFIMP), a.AREMPL
            FROM {Bib}.SPF010 a
            LEFT OUTER JOIN {Bib}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.AGEN AND c.RCLI = a.ACLI
            WHERE a.RSOC = ? AND a.ASTK = 'N' AND a.AREMPL <> 'C'{string.Concat(conditions.Select(x => " AND " + x))}
            ORDER BY {tri}
            FETCH FIRST 201 ROWS ONLY
            """, [.. valeurs]);
        var liste = new List<ArticleFrais>();
        while (read.Read())
            liste.Add(new ArticleFrais(read.GetString(0), read.GetString(1), read.GetDecimal(2), read.GetString(3), read.GetString(4),
                read.GetString(5), read.GetInt32(6), read.GetInt32(7), read.GetString(8), read.GetInt32(9), read.GetString(10),
                read.GetString(11).Trim() == "O"));
        return liste;
    }

    // ---------- Texte technique du devis (D50002, 6 lignes de 40, écran 2 de DEV100) ; ligne absente : texte vide ----------
    private TexteTechnique LireTexteTechnique(OdbcConnection cnx, int societe, CleDevis cle)
    {
        var t = new TexteTechnique();
        using var read = Lire(cnx, $"""
            SELECT trim(DETXT1), trim(DETXT2), trim(DETXT3), trim(DETXT4), trim(DETXT5), trim(DETXT6)
            FROM {Bib}.D50002 a WHERE {CleDevisSql}
            """, Cle(societe, cle));
        if (read.Read())
            (t.Ligne1, t.Ligne2, t.Ligne3, t.Ligne4, t.Ligne5, t.Ligne6) =
                (read.GetString(0), read.GetString(1), read.GetString(2), read.GetString(3), read.GetString(4), read.GetString(5));
        return t;
    }

    // ---------- Texte libre : devis (D50004) ou élément (D60004) ----------
    private List<LigneTexteLibre> LireTexteLibre(OdbcConnection cnx, int societe, CleDevis cle, int? element)
    {
        var b = Bib;
        using var read = element is null
            ? Lire(cnx, $"""
                SELECT F14LIG, trim(F14TXT), F14DB FROM {b}.D50004 a WHERE {CleDevisSql} ORDER BY F14LIG
                """, Cle(societe, cle))
            : Lire(cnx, $"""
                SELECT F24LIG, trim(F24TXT), F24DB FROM {b}.D60004 a WHERE {CleDevisSql} AND a.RELMT = ? ORDER BY F24LIG
                """, [.. Cle(societe, cle), element.Value]);
        var lignes = new List<LigneTexteLibre>();
        while (read.Read())
            lignes.Add(new LigneTexteLibre(read.GetInt32(0), read.GetString(1), read.GetString(2).Trim() == "O"));
        return lignes;
    }

    private static LecteurDb2 Lire(OdbcConnection cnx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return new LecteurDb2(cmd, cmd.ExecuteReader());
    }
}
