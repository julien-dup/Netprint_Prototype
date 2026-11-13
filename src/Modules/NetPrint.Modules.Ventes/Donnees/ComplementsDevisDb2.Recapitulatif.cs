using System.Data.Odbc;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Lectures du récapitulatif PDF du devis (reprise de DEV100P2, sans appel à l'IBM i), lot R1 :
// en-tête (D5000F, client AA0003 ou prospect AX00F, contact PRT051F, adresse A500F, catégorie, type de produit,
// représentant, étude, texte technique D50002), outils (D6001C), textes libres (D50004, D60004), éléments (D60001,
// libellés des sortes AA00081 « SP » / AE0004, natures « NT ») et matières (D60002 type M, C000F).
// Comme DEV100P2 : montants enregistrés relus, seul le papier est recalculé (RecapitulatifDevis.Papier).
// =====================================================================
internal sealed partial class ComplementsDevisDb2
{
    public async Task<RecapBrut?> LireRecapitulatifAsync(int societe, CleDevis cle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        object[] Cle() => [societe, cle.Numero, cle.Version, cle.Hypothese, cle.TypeCout];
        const string OuDevis = "RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? AND RCOUT = ?";

        // ---------- D5000F ----------
        RecapEnteteBrut e;
        await using (var cmd = Commande(cnx, $"""
            SELECT RGEN, RCLI, RPROSP, DEDATJ, DEDATM, DEDATA, DEQTED, DEDES1, DEDES2, DECODH,
                   DELRFF, DEHAFF, DE3CFF, DELRFA, DEHAFA, DEPROF, DEINAT, DENORM, DECAT, DESCAT,
                   DEDOSP, DERFIM, DEMODP, DEEMBP, DENCAH, DENCAR, DEETUD, DECONT, DETXRP, DENMHO,
                   DETXHO, DEMTHO, DETRIS, DEREPR, DETESC, DENAEO, DETXGA
            FROM {b}.D5000F WHERE {OuDevis}
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            e = new RecapEnteteBrut(rd.Entier(0), rd.Entier(1), rd.Entier(2), rd.Entier(3), rd.Entier(4), rd.Entier(5),
                rd.Nombre(6), rd.Texte(7), rd.Texte(8), rd.Texte(9), rd.Nombre(10), rd.Nombre(11), rd.Nombre(12), rd.Nombre(13),
                rd.Nombre(14), rd.Texte(15), rd.Texte(16), rd.Texte(17), rd.Texte(18), rd.Texte(19), rd.Entier(20), rd.Texte(21),
                rd.Entier(22), rd.Entier(23), rd.Entier(24), rd.Entier(25), rd.Entier(26), rd.Texte(27), rd.Nombre(28),
                rd.Texte(29), rd.Nombre(30), rd.Nombre(31), rd.Nombre(32), rd.Entier(33), rd.Nombre(34), rd.Entier(35),
                rd.Nombre(36));
        }

        // ---------- Société (AA0007), catégorie (AA0009), sous-catégorie (AE0003), représentant (B000F), étude ----------
        var libelleSociete = await ValeurAsync(cnx, $"SELECT SRS FROM {b}.AA0007 WHERE RSOC = ?", ct, societe);
        string libelleCategorie = "", typeProduit = "";
        await using (var cmd = Commande(cnx, $"SELECT TLIB1, TTYPDT FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ?", societe, e.Categorie))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct)) (libelleCategorie, typeProduit) = (rd.Texte(0), rd.Texte(1));
        var libelleSousCategorie = await ValeurAsync(cnx,
            $"SELECT TLIB1 FROM {b}.AE0003 WHERE RSOC = ? AND RCAT = ? AND RSCAT = ?", ct, societe, e.Categorie, e.SousCategorie);
        var representant = await ValeurAsync(cnx, $"SELECT INOM FROM {b}.B000F WHERE RSOC = ? AND RREPR = ?", ct, societe, e.Representant);
        var etude = e.Etude == 0 ? ""
            : await ValeurAsync(cnx, $"SELECT ETDES1 FROM {b}.ETU010E WHERE RSOC = ? AND RETUDE = ?", ct, societe, e.Etude);

        // ---------- Type de produit (AA0002) : catégorie du devis, sinon catégorie à blanc (SPPROD) ----------
        RecapTypeProduitBrut? tp = null;
        foreach (var cat in new[] { e.Categorie, " " })
        {
            await using var cmd = Commande(cnx, $"""
                SELECT TPLBNC, ONNCAR, TPEPAI, TPOPT1, TPMACU, TPMILL, TPPERB
                FROM {b}.AA0002 WHERE RSOC = ? AND RTYPD = ? AND RCAT = ?
                """, societe, typeProduit == "" ? " " : typeProduit, cat);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (await rd.ReadAsync(ct))
            {
                tp = new RecapTypeProduitBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Entier(4), rd.Texte(5), rd.Nombre(6));
                break;
            }
        }

        // ---------- Client ou prospect ----------
        RecapTiersBrut? tiers = null;
        await using (var cmd = e.Prospect == 0
            ? Commande(cnx, $"""
                SELECT CFJ, CNOM, CRUE1, CRUE2, CPOSTA, CVILLE, CTELEP, CTELEC, CEMAIL, CMODE, CNBJOU, CJOULE, CARRET
                FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?
                """, societe, e.CompteGeneral, e.Client)
            : Commande(cnx, $"""
                SELECT DFJ, DRS, DRUE1, DRUE2, DPOSTA, DVILLE, DTELEP, DTELEC, DEMAIL, DMODE, DNBJOU, DJOULE, DARRET
                FROM {b}.AX00F WHERE RSOC = ? AND RPROSP = ?
                """, societe, e.Prospect))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct))
                tiers = new RecapTiersBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5),
                    rd.Texte(6), rd.Texte(7), rd.Texte(8), rd.Texte(9), rd.Entier(10), rd.Entier(11), rd.Entier(12));

        // ---------- Contact (SPCLI) : DECONT en entier, sinon ce qui suit le premier blanc (civilité) ----------
        RecapContactBrut? contact = null;
        var noms = new List<string> { e.Contact };
        var blanc = e.Contact.IndexOf(' ');
        if (blanc > 0 && blanc < e.Contact.Length - 1) noms.Add(e.Contact[(blanc + 1)..].Trim());
        foreach (var nom in noms.Where(n => n != ""))
        {
            await using var cmd = Commande(cnx, $"""
                SELECT CNTELP, CNTELX, CNEMAI, CNPORT FROM {b}.PRT051F
                WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND RPROSP = ? AND CNNOM = ? ORDER BY CNLIG FETCH FIRST 1 ROW ONLY
                """, societe, e.CompteGeneral, e.Client, e.Prospect, nom);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (await rd.ReadAsync(ct))
            {
                contact = new RecapContactBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3));
                break;
            }
        }

        // ---------- Adresse de l'en-tête (D5000F.DENAEO, client seulement) : téléphone et fax ----------
        (string Tel, string Fax)? adresse = null;
        if (e.Prospect == 0 && e.Adresse > 0)
        {
            await using var cmd = Commande(cnx, $"""
                SELECT ALTELP, ALTELC FROM {b}.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND ALNLIG = ?
                """, societe, e.CompteGeneral, e.Client, e.Adresse);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (await rd.ReadAsync(ct)) adresse = (rd.Texte(0), rd.Texte(1));
        }

        // ---------- Texte technique (D50002) ----------
        var texteTechnique = new List<string>();
        await using (var cmd = Commande(cnx, $"SELECT DETXT1, DETXT2, DETXT3, DETXT4, DETXT5, DETXT6 FROM {b}.D50002 WHERE {OuDevis}", Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct))
                for (var i = 0; i < 6; i++) texteTechnique.Add(rd.Texte(i));

        // ---------- Outils (D6001C) ----------
        var outils = new List<RecapOutilsBrut>();
        await using (var cmd = Commande(cnx, $"SELECT RELMT, DDNOUT, DDNOU1, DDNOU2 FROM {b}.D6001C WHERE {OuDevis} ORDER BY RELMT", Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                outils.Add(new RecapOutilsBrut(rd.Entier(0), rd.Entier(1), rd.Entier(2), rd.Entier(3)));

        // ---------- Textes libres : en-tête (D50004, élément 0) et éléments (D60004) ----------
        var textes = new List<RecapTexteBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT 0, F14LIG, F14TXT, F14DB FROM {b}.D50004 WHERE {OuDevis}
            UNION ALL
            SELECT RELMT, F24LIG, F24TXT, F24DB FROM {b}.D60004 WHERE {OuDevis} AND RELMT BETWEEN 1 AND 30
            ORDER BY 1, 2
            """, [.. Cle(), .. Cle()]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                textes.Add(new RecapTexteBrut(rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3) == "O"));

        // ---------- Éléments (D60001, RELMT < 31) et libellés des sortes ----------
        var elements = new List<RecapElementBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT a.RELMT, a.DDSORT, a.DDSSOR, a.DDGRAM, a.DDCOUL, a.DDPROV, a.DDLRFP, a.DDHAFP, a.DDLRFT, a.DDHAFT,
                   a.DDLRFF, a.DDHAFF, a.DDPOSE, a.DDIDEM, a.DDEPAIS, a.DDUNEPAI, a.DDPAGE, a.DDCRO, a.DDCVO, a.DDCBAS,
                   a.DDPQDF, a.DDCLDF, a.DDNTRG, a.DDGACV, a.DDNTR, a.DDNTRM, a.DDNML, a.DDNBFT, a.DDFOUB, a.DDCON,
                   a.DDHSTK, a.DDPAPI, a.DDUA, a.DDPA, a.DDLRFO, a.DDHAFO, a.DDPLI, a.DDTFON, a.DDDOUG, a.DDTDG,
                   a.DDQTEE, s.TLIB1, ss.TLIB1, ss.TNATSU, n.TLIB1
            FROM {b}.D60001 a
            LEFT OUTER JOIN {b}.AA00081 s ON s.RSOC = a.RSOC AND s.RTABLE = 'SP' AND s.RARG = a.DDSORT
            LEFT OUTER JOIN {b}.AE0004 ss ON ss.RSOC = a.RSOC AND ss.RSORTE = a.DDSORT AND ss.RSSORT = a.DDSSOR
            LEFT OUTER JOIN {b}.AA00081 n ON n.RSOC = a.RSOC AND n.RTABLE = 'NT' AND n.RARG = DIGITS(ss.TNATSU)
            WHERE a.RSOC = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ? AND a.RCOUT = ? AND a.RELMT < 31
            ORDER BY a.RELMT
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
            {
                elements.Add(new RecapElementBrut(
                    rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), rd.Texte(4), rd.Texte(5), rd.Nombre(6), rd.Nombre(7),
                    rd.Nombre(8), rd.Nombre(9), rd.Nombre(10), rd.Nombre(11), rd.Entier(12), rd.Entier(13), rd.Entier(14),
                    rd.Texte(15), rd.Entier(16), rd.Entier(17), rd.Entier(18), rd.Entier(19), rd.Entier(20), rd.Entier(21),
                    rd.Nombre(22), rd.Nombre(23), rd.Nombre(24), rd.Nombre(25), rd.Nombre(26), rd.Nombre(27), rd.Texte(28),
                    rd.Nombre(29), rd.Texte(30), rd.Entier(31), rd.Texte(32), rd.Nombre(33), rd.Nombre(34), rd.Nombre(35),
                    rd.Texte(36), rd.Nombre(37), rd.Texte(38), rd.Nombre(39), rd.Nombre(40),
                    rd.Texte(41), rd.Texte(42), rd.Entier(43), rd.Texte(44)));
            }

        // ---------- Matières (D60002 type M, ordre de D60002L3), libellé C000F ----------
        var matieres = new List<RecapMatiereBrut>();
        await using (var cmd = Commande(cnx, $"""
            SELECT a.DDATEL, a.DDREF, a.DDLBRF, a.DDRSQT, a.DDVALO, a.DDRSMP, a.DDPXFP, c.GNOM, c.GTOT
            FROM {b}.D60002 a
            LEFT OUTER JOIN {b}.C000F c ON c.RSOC = a.RSOC AND DIGITS(c.RMATIE) = a.DDREF
            WHERE a.RSOC = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ? AND a.RCOUT = ?
              AND a.DDTYPL = 'M' AND a.DDRSQT <> 0
            ORDER BY a.DDATEL, a.DDREF, a.DDREGL, a.DDTPS, a.DDCADH, a.DDDIV
            """, Cle()))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                matieres.Add(new RecapMatiereBrut(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Nombre(3), rd.Nombre(4),
                    rd.Nombre(5), rd.Nombre(6), rd.Texte(7), rd.Texte(8)));

        return new RecapBrut(e, libelleSociete, libelleCategorie, typeProduit, libelleSousCategorie, representant, etude, tp,
            tiers, contact, adresse, texteTechnique, outils, textes, elements, matieres);
    }

    private static async Task<string> ValeurAsync(OdbcConnection cnx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, sql, valeurs);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? rd.Texte(0) : "";
    }
}

// ---------- Lectures brutes du récapitulatif ----------
internal sealed record RecapBrut(
    RecapEnteteBrut Entete, string LibelleSociete, string LibelleCategorie, string TypeProduit, string LibelleSousCategorie,
    string Representant, string Etude, RecapTypeProduitBrut? TypeProduitParametres, RecapTiersBrut? Tiers,
    RecapContactBrut? Contact, (string Tel, string Fax)? Adresse, List<string> TexteTechnique, List<RecapOutilsBrut> Outils,
    List<RecapTexteBrut> Textes, List<RecapElementBrut> Elements, List<RecapMatiereBrut> Matieres);

internal sealed record RecapEnteteBrut(
    int CompteGeneral, int Client, int Prospect, int Jour, int Mois, int Annee, decimal Quantite, string Designation1,
    string Designation2, string CodeHauteur, decimal LargeurFinie, decimal HauteurFinie, decimal TroisiemeCote,
    decimal LargeurOuverte, decimal HauteurOuverte, string Profil, string Fabricant, string Norme, string Categorie,
    string SousCategorie, int DossierPrecedent, string RefImprime, int Modele, int Emballage, int NombreCahiers,
    int NombreCartes, int Etude, string Contact, decimal TauxCommission, string NomHonoraires, decimal TauxHonoraires,
    decimal MontantHonoraires, decimal Ristourne, int Representant, decimal Escompte, int Adresse, decimal TauxGache);

internal sealed record RecapTypeProduitBrut(
    string LibelleNombreCahiers, string AvecCartes, string AvecEpaisseur, string Options, int MajorationPoids,
    string MillePlus, decimal PerteBobine);

internal sealed record RecapTiersBrut(
    string FormeJuridique, string Nom, string Rue1, string Rue2, string CodePostal, string Ville, string Telephone,
    string Fax, string Email, string ModeReglement, int NombreJours, int JourLe, int Arrete);

internal sealed record RecapContactBrut(string Telephone, string Fax, string Email, string Portable);

internal sealed record RecapOutilsBrut(int Element, int Outil1, int Outil2, int Outil3);

internal sealed record RecapTexteBrut(int Element, int Ligne, string Texte, bool Gras);

internal sealed record RecapElementBrut(
    int Element, string Sorte, string SousSorte, int Grammage, string Couleur, string Provenance,
    decimal LargeurPapier, decimal HauteurPapier, decimal LargeurTirage, decimal HauteurTirage,
    decimal LargeurFinie, decimal HauteurFinie, int Poses, int NombreElements, int Epaisseur, string UniteEpaisseur,
    int Pages, int CouleursRecto, int CouleursVerso, int CouleursBascule, int PlaquesDifferentes, int ClichesDifferents,
    decimal GacheFixe, decimal GacheVariable, decimal Tours, decimal ToursMillePlus, decimal Metrage, decimal FeuillesParTour,
    string FeuilleOuBobine, decimal Conditionnement, string HorsStock, int CodePapier, string UniteAchat, decimal PrixAchat,
    decimal LargeurOuverte, decimal HauteurOuverte, string Pli, decimal TailleFondPerdu, string Depassant,
    decimal TailleDepassant, decimal QuantiteElement,
    string LibelleSorte, string LibelleSousSorte, int Nature, string LibelleNature);

internal sealed record RecapMatiereBrut(
    string Atelier, string Reference, string LibelleLigne, decimal Quantite, decimal Valeur, decimal ResultatMillePlus,
    decimal PrixUnitaire, string NomMatiere, string CodeSousTotal = "");
