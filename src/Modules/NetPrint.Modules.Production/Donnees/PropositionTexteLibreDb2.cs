using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Canevas;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Données de la proposition de texte libre (DOS596 SPCRE, lot P4f), en lecture seule : texte du devis D50004 ; si celui-ci est
// blanc, le dossier et ses tables liées (AA0009, AE0003, AA0007, AB0011, AA0003, PRT051F, AA00081 / AA00083, B000F, AI00F,
// EXP020, AB0020), les éléments (AB003, AB0031, AE0004, C800F, OFR020F) et les canevas du chapitre 9 (ARC010F / ARC015F, Noyau).
// L'en-tête, les compléments, les tables et les éléments servent aussi à l'ARC du dossier (ArcDossierDb2, lot P8a).
internal sealed class PropositionTexteLibreDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // null si le dossier n'existe pas ou n'est pas accessible
    public async Task<DonneesProposition?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return await LireAsync(cnx, Bib, societe, numero, cle, representant, ct);
    }

    internal static async Task<DonneesProposition?> LireAsync(OdbcConnection cnx, string b, int societe, int numero, string cle, int? representant,
        CancellationToken ct)
    {
        if (await EnteteAsync(cnx, b, societe, numero, cle, representant, ct) is not { } entete) return null;
        var (d, compteGeneralFacture, hypothese) = entete;
        var (devis, version) = (d.Devis, d.Version);

        // Texte libre du devis (coût « C », devis / version / hypothèse du dossier), blancs de tête gardés (mise en page)
        var texteDevis = new List<LigneTexte>();
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT F14TXT, F14DB FROM {b}.D50004 WHERE RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ? ORDER BY F14LIG
            """, ct, societe, devis, version, hypothese))
            while (await rd.ReadAsync(ct)) texteDevis.Add(new LigneTexte(Convert.ToString(rd.GetValue(0))?.TrimEnd() ?? "", rd.Texte(1) == "O"));
        if (PropositionTexteLibre.TexteDevisUtilisable(texteDevis)) return new DonneesProposition(texteDevis, d, [], [], []);

        d = await ComplementsAsync(cnx, b, societe, numero, cle, d.CompteGeneral, compteGeneralFacture, d, ct);
        var tables = await TablesAsync(cnx, b, societe, ct);
        var elements = await ElementsAsync(cnx, b, societe, numero, cle, d.TypeProduit, tables, ct);

        var entetes = new List<EnteteCanevas>();
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT RTYPD, RCAT, RSCAT, ARTYPE FROM {b}.ARC010F WHERE RSOC = ? AND RCHAP = ? AND ARLANG = ' '
            """, ct, societe, PropositionTexteLibre.Chapitre))
            while (await rd.ReadAsync(ct)) entetes.Add(new EnteteCanevas(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3)));
        var lignes = await CanevasTexteDb2.LireAsync(cnx, null, b, societe, [PropositionTexteLibre.Chapitre], "", ct);
        return new DonneesProposition(texteDevis, d, elements, entetes, lignes);
    }

    // En-tête du dossier (AB001) et ses libellés directs (catégorie, sous-catégorie, monnaie de la société, texte technique) ;
    // null si le dossier n'existe pas ou n'est pas accessible. Partagé avec l'ARC du dossier (ArcDossierDb2, lot P8a).
    internal static async Task<(DossierTexte Dossier, int CompteGeneralFacture, int Hypothese)?> EnteteAsync(OdbcConnection cnx, string b,
        int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.RGEN, a.RCLI, a.CGENF, a.CCLIF, a.CCAT, a.CCSCAT, a.CCDEV, a.CCVERS, a.CCHYP, a.CCMON, a.CCNINT,
                   a.CCDATA, a.CCDATM, a.CCDATJ, a.CCDENA, a.CCDENM, a.CCDENJ, a.CCBATA, a.CCBATM, a.CCBATJ,
                   a.CCDTLA, a.CCDTLM, a.CCDTLJ, a.CCDTSA, a.CCDTSS,
                   a.CCINAT, a.CCPROF, a.CCDES1, a.CCDES2, a.CCLRFF, a.CCHAFF, a.CCODHT, a.CCNCAH, a.CCNCAR, a.CCNEXL,
                   a.CCCAGL, a.CCCADL, a.CCCAGD, a.CCCADD, a.CCEMBP, a.CCREP, a.CCRFIM, a.CCREFC, a.CCMODL, a.CCINDC,
                   a.CCECAL, a.CCPORT, a.CCNBLV, a.CCNBFR, a.CCFACT, a.CCUNIT, a.CCPXVE, a.CCPAVE, a.CCPXQS, a.CCPAQS, a.CCQTEC,
                   t.TLIB1, t.TTYPDT, s.TLIB1, s.TLIB2, so.SMON,
                   x.CCTXT1, x.CCTXT2, x.CCTXT3, x.CCTXT4, x.CCTXT5, x.CCTXT6,
                   a.CCTYPC, a.CCTAGS, a.CCOPT5, a.CCLRFA, a.CCHAFA, a.CC3CFF, a.CCNORM, a.CCENSE, a.CCNAEA, a.CCDOSP, a.CCCLEP
            FROM {b}.AB001 a
            LEFT OUTER JOIN {b}.AA0009 t ON t.RSOC = a.RSOC AND t.RCAT = a.CCAT
            LEFT OUTER JOIN {b}.AE0003 s ON s.RSOC = a.RSOC AND s.RCAT = a.CCAT AND s.RSCAT = a.CCSCAT
            LEFT OUTER JOIN {b}.AA0007 so ON so.RSOC = a.RSOC
            LEFT OUTER JOIN {b}.AB0011 x ON x.RSOC = a.RSOC AND x.RDOSS = a.RDOSS AND x.CCDCLE = a.CCDCLE
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            var d = new DossierTexte
            {
                Numero = numero, Cle = cle, CompteGeneral = rd.Entier(0), CompteClient = rd.Entier(1), CompteClientFacture = rd.Entier(3),
                Categorie = rd.Texte(4), SousCategorie = rd.Texte(5), Devis = rd.Entier(6), Version = rd.Entier(7),
                MonnaieCommande = rd.Texte(9), Interlocuteur = rd.Texte(10),
                DateDossier = BaseDb2.Date(rd.Entier(11), rd.Entier(12), rd.Entier(13)),
                DateCommandeClient = BaseDb2.Date(rd.Entier(14), rd.Entier(15), rd.Entier(16)),
                DateBat = BaseDb2.Date(rd.Entier(17), rd.Entier(18), rd.Entier(19)),
                DateLivraison = BaseDb2.Date(rd.Entier(20), rd.Entier(21), rd.Entier(22)),
                AnneeSemaineLivraison = rd.Entier(23), SemaineLivraison = rd.Entier(24),
                InitialesFabricant = rd.Texte(25), Profil = rd.Texte(26), Designation1 = rd.Texte(27), Designation2 = rd.Texte(28),
                LargeurFormat = rd.Nombre(29), HauteurFormat = rd.Nombre(30), UniteHauteur = rd.Texte(31),
                Ncah = rd.Entier(32), Ncar = rd.Entier(33), ExemplairesLiasse = rd.Entier(34),
                CaroleGauche = rd.Entier(35), CaroleDroite = rd.Entier(36), CaroleGaucheDetachable = rd.Texte(37), CaroleDroiteDetachable = rd.Texte(38),
                Emballage = rd.Entier(39), Representant = rd.Entier(40), ReferenceImprime = rd.Texte(41), ReferenceCommande = rd.Texte(42),
                Modele = rd.Entier(43), Indice = rd.Texte(44), Enlevement = rd.Texte(45), Port = rd.Texte(46),
                NombreLivraisons = rd.Entier(47), NombreFractions = rd.Entier(48), TypeFacturation = rd.Texte(49), Unite = rd.Texte(50),
                PrixSociete = rd.Nombre(51), PrixDevise = rd.Nombre(52), PrixMilleSociete = rd.Nombre(53), PrixMilleDevise = rd.Nombre(54),
                Quantite = rd.Entier(55),
                LibelleCategorie = rd.Texte(56), TypeProduit = rd.Texte(57), LibelleSousCategorie1 = rd.Texte(58), LibelleSousCategorie2 = rd.Texte(59),
                MonnaieSociete = rd.Texte(60),
                TexteTechnique = [.. Enumerable.Range(61, 6).Select(i => rd.Texte(i))],
                TypeDossier = rd.Texte(67), Solde = rd.Texte(68) != "", Cartons = rd.Texte(69) == "O", LargeurAPlat = rd.Nombre(70),
                HauteurAPlat = rd.Nombre(71), TroisiemeCote = rd.Nombre(72), Norme = rd.Texte(73), Enseigne = rd.Texte(74),
                AdresseArc = rd.Entier(75), DossierPrecedent = rd.Entier(76), ClePrecedente = rd.Texte(77),
            };
            return (d, rd.Entier(2), rd.Entier(8));
        }
    }

    // Client, client facturé, contact, représentant, fabricant, profil, unité, première adresse de livraison, article à fabriquer
    internal static async Task<DossierTexte> ComplementsAsync(OdbcConnection cnx, string b, int societe, int numero, string cle, int compteGeneral,
        int compteGeneralFacture, DossierTexte d, CancellationToken ct)
    {
        // Client donneur d'ordre (AA0003) ; libellés du pays (PY) et du mode de règlement du client (RG)
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT c.CFJ, c.CNOM, c.CRUE1, c.CRUE2, c.CPOSTA, c.CVILLE, c.CTELEP, c.CTELEC, c.CNBJOU, c.CJOULE, c.CARRET,
                   COALESCE((SELECT MIN(p.TLIB1) FROM {b}.AA00081 p WHERE p.RSOC = c.RSOC AND p.RTABLE = 'PY' AND p.RARG = c.CPAYS), ''),
                   COALESCE((SELECT MIN(g.TLIB1) FROM {b}.AA00081 g WHERE g.RSOC = c.RSOC AND g.RTABLE = 'RG' AND g.RARG = c.CMODE), ''),
                   c.CDOP10, c.CEMAIL, c.CREFFO
            FROM {b}.AA0003 c WHERE c.RSOC = ? AND c.RGEN = ? AND c.RCLI = ?
            """, ct, societe, compteGeneral, d.CompteClient))
            if (await rd.ReadAsync(ct))
                d = d with
                {
                    Client = new AdresseTexte(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5)),
                    Telephone = rd.Texte(6), Fax = rd.Texte(7), JoursEcheance = rd.Entier(8), JourLe = rd.Entier(9), Arrete = rd.Entier(10),
                    LibellePays = rd.Texte(11), LibelleModeReglement = rd.Texte(12),
                    Langue = rd.Texte(13), EmailClient = rd.Texte(14), ReferenceFournisseurClient = rd.Texte(15),
                };

        // Client facturé (CGENF / CCLIF)
        if (d.CompteClientFacture != 0)
            await using (var rd = await Db2Production.Lire(cnx, null, $"""
                SELECT CFJ, CNOM, CRUE1, CRUE2, CPOSTA, CVILLE FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?
                """, ct, societe, compteGeneralFacture, d.CompteClientFacture))
                if (await rd.ReadAsync(ct))
                    d = d with { ClientFacture = new AdresseTexte(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5)) };

        // Contact du dossier (PRT051F, nom = CCNINT, sinon la partie après le premier blanc) : civilité, téléphone et fax à la place
        // de ceux du client s'ils sont renseignés (le RPG cherchait d'abord les 34 derniers caractères de CCNINT, MOVE à droite)
        if (d.Interlocuteur != "")
        {
            var noms = new List<string> { d.Interlocuteur };
            if (d.Interlocuteur.IndexOf(' ') is var blanc and > 0 && d.Interlocuteur[(blanc + 1)..].Trim() is { Length: > 0 } suite) noms.Add(suite);
            foreach (var nom in noms)
            {
                await using var rd = await Db2Production.Lire(cnx, null, $"""
                    SELECT n.CNCIV, n.CNTELP, n.CNTELX,
                           (SELECT MIN(t.TLIB1) FROM {b}.AA00081 t WHERE t.RSOC = n.RSOC AND t.RTABLE = 'CI' AND t.RARG = n.CNCIV), n.CNEMAI
                    FROM {b}.PRT051F n WHERE n.RSOC = ? AND n.RGEN = ? AND n.RCLI = ? AND n.RPROSP = 0 AND n.CNNOM = ?
                    ORDER BY n.CNLIG FETCH FIRST 1 ROW ONLY
                    """, ct, societe, compteGeneral, d.CompteClient, nom);
                if (!await rd.ReadAsync(ct)) continue;
                d = d with
                {
                    CodeCivilite = rd.Texte(0), LibelleCivilite = rd.IsDBNull(3) ? null : rd.Texte(3),
                    Telephone = rd.Texte(1) != "" ? rd.Texte(1) : d.Telephone, Fax = rd.Texte(2) != "" ? rd.Texte(2) : d.Fax,
                    EmailInterlocuteur = rd.Texte(4),
                };
                break;
            }
        }

        // Représentant (B000F), fabricant (AI00F par initiales) et profil
        if (d.Representant != 0)
            await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT INOM, INOMEX, IEMAIL, ITEL FROM {b}.B000F WHERE RSOC = ? AND RREPR = ?",
                             ct, societe, d.Representant))
                if (await rd.ReadAsync(ct))
                    d = d with { NomRepresentant = rd.Texte(0), NomExterneRepresentant = rd.Texte(1), EmailRepresentant = rd.Texte(2), TelephoneRepresentant = rd.Texte(3) };
        if (d.InitialesFabricant != "")
            await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT ACNOM FROM {b}.AI00F WHERE ACINI = ? FETCH FIRST 1 ROW ONLY", ct, d.InitialesFabricant))
                if (await rd.ReadAsync(ct)) d = d with { NomFabricant = rd.Texte(0) };
        if (d.Profil != "")
            await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT ACNOM FROM {b}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY", ct, d.Profil))
                if (await rd.ReadAsync(ct)) d = d with { NomProfil = rd.Texte(0) };

        // Unité de vente (AA00083 « UV » : libellé et diviseur)
        if (d.Unite != "")
            await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT TLIB1, TNUM FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND RARG = ?",
                             ct, societe, d.Unite))
                if (await rd.ReadAsync(ct)) d = d with { LibelleUnite = rd.Texte(0), DiviseurUnite = rd.IsDBNull(1) ? 0 : Convert.ToInt64(rd.GetValue(1)) };

        // Première adresse de livraison (département) et premier article à fabriquer
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT F4DEPT FROM {b}.EXP020 WHERE RSOC = ? AND RDOSS = ? AND F4DCLE = ? ORDER BY F4NLIG FETCH FIRST 1 ROW ONLY
            """, ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) d = d with { Departement = rd.Texte(0) };
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT LADOSC, LACLDC, LAART FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? ORDER BY LALIG FETCH FIRST 1 ROW ONLY
            """, ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) d = d with { CommandeArticle = rd.Entier(0), CleCommandeArticle = rd.Texte(1), ArticleAFabriquer = rd.Texte(2) };
        return d;
    }

    // Libellés des tables SP (sorte), KL (couleur du papier, libellé réduit), TO (sens), CQ (code couleur), CO (coloris)
    internal static async Task<Dictionary<(string Table, string Code), (string Libelle, string Reduit)>> TablesAsync(OdbcConnection cnx, string b,
        int societe, CancellationToken ct)
    {
        var tables = new Dictionary<(string, string), (string, string)>();
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT RTABLE, RARG, TLIB1, TLIBR FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE IN ('SP', 'KL', 'TO', 'CQ', 'CO')
            """, ct, societe);
        while (await rd.ReadAsync(ct)) tables.TryAdd((rd.Texte(0), rd.Texte(1)), (rd.Texte(2), rd.Texte(3)));
        return tables;
    }

    // Éléments (AB003) dans l'ordre de leur n°, coloris (AB0031) du même n°, sous-sorte (AE0004), machine (C800F), libellés du code
    // couleur (OFR020F du type de produit, sinon « * »)
    internal static async Task<List<ElementTexte>> ElementsAsync(OdbcConnection cnx, string b, int societe, int numero, string cle, string typeProduit,
        Dictionary<(string Table, string Code), (string Libelle, string Reduit)> tables, CancellationToken ct)
    {
        string Libelle(string table, string code) => code != "" && tables.TryGetValue((table, code), out var l) ? l.Libelle : "";
        var coloris = string.Join(", ", Enumerable.Range(1, 8).Select(i => $"c.F3COR{i}, c.F3LOR{i}"));
        var colorisVerso = string.Join(", ", Enumerable.Range(1, 8).Select(i => $"c.F3COV{i}, c.F3LOV{i}"));
        var elements = new List<ElementTexte>();
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT e.F3LIG, e.F3DESI, e.F3SENS, e.F3SORT, e.F3SSOR, e.F3FOUB, e.F3BCK, e.F3GRAM, e.F3COUL, e.F3CRO, e.F3CVO,
                   e.F3LRFP, e.F3HAFP, e.F3LRFO, e.F3HAFO, e.F3SECP, e.F3POSE, e.F3IDEM, e.F3PAGE, e.F3CCR, e.F3CCV, e.F3DOUG,
                   COALESCE(ss.TLIB1, ''), COALESCE(ss.TLIB12, ''), COALESCE(m.RSLB6, ''),
                   COALESCE(o.OLCLB1, o2.OLCLB1, ''), COALESCE(o.OLCLB2, o2.OLCLB2, ''),
                   c.F3LBR1, c.F3LBR2, c.F3LBV1, c.F3LBV2, {coloris}, {colorisVerso}, e.F3LRFA, e.F3HAFA
            FROM {b}.AB003 e
            LEFT OUTER JOIN {b}.AB0031 c ON c.RSOC = e.RSOC AND c.RDOSS = e.RDOSS AND c.F3DCLE = e.F3DCLE AND c.F3LIG = e.F3LIG
            LEFT OUTER JOIN {b}.AE0004 ss ON ss.RSOC = e.RSOC AND ss.RSORTE = e.F3SORT AND ss.RSSORT = e.F3SSOR
            LEFT OUTER JOIN {b}.C800F m ON m.RSOC = e.RSOC AND m.RSECT = e.F3SECP AND e.F3SECP <> ' '
            LEFT OUTER JOIN {b}.OFR020F o ON o.RSOC = e.RSOC AND o.RTYPD = ? AND o.RCRO = e.F3CRO AND o.RCCR = e.F3CCR
                AND o.RCVO = e.F3CVO AND o.RCCV = e.F3CCV
            LEFT OUTER JOIN {b}.OFR020F o2 ON o2.RSOC = e.RSOC AND o2.RTYPD = '*' AND o2.RCRO = e.F3CRO AND o2.RCCR = e.F3CCR
                AND o2.RCVO = e.F3CVO AND o2.RCCV = e.F3CCV
            WHERE e.RSOC = ? AND e.RDOSS = ? AND e.F3DCLE = ?
            ORDER BY e.F3LIG
            """, ct, typeProduit, societe, numero, cle);
        while (await rd.ReadAsync(ct))
        {
            List<ColorisTexte> Coloris(int debut) =>
                [.. Enumerable.Range(0, 8).Select(i => (Code: rd.Texte(debut + 2 * i), Observation: rd.Texte(debut + 2 * i + 1)))
                    .Select(x => new ColorisTexte(x.Code, Libelle("CO", x.Code), x.Observation))];
            var couleurPapier = rd.Texte(8);
            elements.Add(new ElementTexte
            {
                Ligne = rd.Entier(0), Designation = rd.Texte(1), Sens = rd.Texte(2), Sorte = rd.Texte(3), SousSorte = rd.Texte(4),
                Fourniture = rd.Texte(5), BlancCouleur = rd.Texte(6), Grammage = rd.Entier(7), CouleurPapier = couleurPapier,
                CouleursRecto = rd.Entier(9), CouleursVerso = rd.Entier(10), LargeurPapier = rd.Entier(11), HauteurPapier = rd.Entier(12),
                LargeurOuvert = rd.Nombre(13), HauteurOuvert = rd.Nombre(14), Machine = rd.Texte(15), Poses = rd.Entier(16),
                Identiques = rd.Entier(17), Pages = rd.Entier(18), CodeCouleurRecto = rd.Texte(19), CodeCouleurVerso = rd.Texte(20),
                Depassant = rd.Texte(21), LibelleSousSorte = rd.Texte(22), LibelleSousSorteReduit = rd.Texte(23), LibelleMachine = rd.Texte(24),
                TexteCouleur1 = rd.Texte(25), TexteCouleur2 = rd.Texte(26),
                LibreRecto1 = rd.Texte(27), LibreRecto2 = rd.Texte(28), LibreVerso1 = rd.Texte(29), LibreVerso2 = rd.Texte(30),
                ColorisRecto = Coloris(31), ColorisVerso = Coloris(47),
                LibelleSorte = Libelle("SP", rd.Texte(3)),
                LibelleCouleurPapier = couleurPapier != "" && tables.TryGetValue(("KL", couleurPapier), out var kl) ? kl.Reduit : "",
                LibelleSens = Libelle("TO", rd.Texte(2)),
                LibelleCodeCouleurRecto = Libelle("CQ", rd.Texte(19)), LibelleCodeCouleurVerso = Libelle("CQ", rd.Texte(20)),
                LargeurAPlat = rd.Nombre(63), HauteurAPlat = rd.Nombre(64),
            });
        }
        return [.. elements.DistinctBy(e => e.Ligne)];                          // une jointure en double ne répète pas un élément
    }
}
