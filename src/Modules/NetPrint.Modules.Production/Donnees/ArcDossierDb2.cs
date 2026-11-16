using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Canevas;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// ARC d'un dossier de fabrication simple (ARC100, lot P8a) :
//   - lecture : texte enregistré (ARC100F en-tête : destinataire, expéditeur, objet ; ARC105F lignes : TANLIG, TATXT, TADB, TACHAP),
//     corps de l'ARC du dossier précédent (R3), données de génération (dossier et tables liées comme le texte libre :
//     PropositionTexteLibreDb2 ; adresse d'envoi A500F (CCNAEA) ; canevas ARC010F / ARC015F des chapitres 1 à 5 et A ; mentions
//     de norme NOR010F à la date du dossier), société (AA0007 : SRS, SEMAIL), copie au représentant par défaut (AA000Y.PGPRTR) ;
//   - écritures, chacune en une transaction : ARC100F + ARC105F (Enregistrer) ; AB001 quantité / unité / prix (F14).
// ARC100F et ARC105F sont journalisés pour cela (db/db2/20261115-0100_journalisation_arc.sql).
// =====================================================================
internal sealed record ArcStocke(bool Existe, IReadOnlyList<LigneArc> Lignes, string Destinataire, string Expediteur, string Objet);

internal sealed record ArcDossierDonnees(DonneesArc Generation, ArcStocke Stocke, IReadOnlyList<LigneArc> CorpsPrecedent, string RaisonSociale,
    string EmailSociete, bool CopieRepresentantParDefaut);

// Texte enregistré et ce qu'il faut pour l'éditer (en-tête du PDF, journal des envois)
public sealed record TexteArcEnregistre(int Numero, string Cle, string Designation1, string Designation2, string Enseigne, int CompteGeneral,
    int CompteClient, string NomClient, string ReferenceCommande, DateOnly? DateCommande, bool CommandeSimple, bool Existe,
    IReadOnlyList<LigneArc> Lignes)
{
    public string Dossier => Cle == "" ? $"{Numero:00000}" : $"{Numero:00000}/{Cle}";
}

internal sealed class ArcDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public static readonly string[] ChapitresLus = ["1", "2", "3", "4", "5", "A"];

    // null : dossier absent ou non accessible ; dossier d'un autre type : seul l'en-tête est lu
    public async Task<ArcDossierDonnees?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var b = Bib;
        if (await PropositionTexteLibreDb2.EnteteAsync(cnx, b, societe, numero, cle, representant, ct) is not { } entete) return null;
        var d = entete.Dossier;
        if (d.TypeDossier != "1")
            return new ArcDossierDonnees(new DonneesArc(d, [], [], [], new NormeTexte(false, [])), new ArcStocke(false, [], "", "", ""), [], "", "", false);

        var generation = await GenerationAsync(cnx, b, societe, numero, cle, d, entete.CompteGeneralFacture, ct);
        var stocke = await StockeAsync(cnx, null, b, societe, numero, cle, ct);

        // R3 : corps (chapitre 3) de l'ARC du dossier précédent
        var precedent = new List<LigneArc>();
        if (d.DossierPrecedent != 0)
            await using (var rd = await Db2Production.Lire(cnx, null, $"""
                SELECT t.TATXT, t.TADB, t.TACHAP FROM {b}.ARC105F t
                JOIN {b}.AB001 a ON a.RSOC = t.RSOC AND a.RDOSS = t.RDOSS AND a.CCDCLE = t.RDCLE
                WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)} AND t.TACHAP = '3'
                ORDER BY t.TANLIG
                """, ct, representant is null ? [societe, d.DossierPrecedent, d.ClePrecedente]
                        : [societe, d.DossierPrecedent, d.ClePrecedente, representant]))   // même périmètre que le dossier
                while (await rd.ReadAsync(ct)) precedent.Add(Ligne(rd));

        string raisonSociale = "", emailSociete = "";
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT SRS, SEMAIL FROM {b}.AA0007 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (raisonSociale, emailSociete) = (rd.Texte(0), rd.Texte(1));
        var copie = false;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT PGPRTR FROM {b}.AA000Y WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", ct, societe))
            if (await rd.ReadAsync(ct)) copie = rd.IsDBNull(0) ? false : Convert.ToString(rd.GetValue(0)) is { Length: >= 9 } p && p[8] == 'O';
        return new ArcDossierDonnees(generation, stocke, precedent, raisonSociale, emailSociete, copie);
    }

    // Données de génération seules (F13, F10, F14, texte du message) ; null : dossier absent ou non accessible
    public async Task<DonneesArc?> DonneesAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        if (await PropositionTexteLibreDb2.EnteteAsync(cnx, Bib, societe, numero, cle, representant, ct) is not { } entete) return null;
        return entete.Dossier.TypeDossier != "1"
            ? new DonneesArc(entete.Dossier, [], [], [], new NormeTexte(false, []))
            : await GenerationAsync(cnx, Bib, societe, numero, cle, entete.Dossier, entete.CompteGeneralFacture, ct);
    }

    internal static async Task<DonneesArc> GenerationAsync(OdbcConnection cnx, string b, int societe, int numero, string cle, DossierTexte d,
        int compteGeneralFacture, CancellationToken ct)
    {
        d = await PropositionTexteLibreDb2.ComplementsAsync(cnx, b, societe, numero, cle, d.CompteGeneral, compteGeneralFacture, d, ct);

        // R10 : adresse d'envoi de l'ARC (A500F) à la place de celle du client ; ses téléphones s'ils sont renseignés
        if (d.AdresseArc > 0)
            await using (var rd = await Db2Production.Lire(cnx, null, $"""
                SELECT ALFJ, ALRS, ALRUE1, ALRUE2, ALPOST, ALVILL, ALTELP, ALTELC,
                       (SELECT MIN(p.TLIB1) FROM {b}.AA00081 p WHERE p.RSOC = a.RSOC AND p.RTABLE = 'PY' AND p.RARG = a.ALPAY AND a.ALPAY <> ' ')
                FROM {b}.A500F a WHERE a.RSOC = ? AND a.RGEN = ? AND a.RCLI = ? AND a.ALNLIG = ?
                """, ct, societe, d.CompteGeneral, d.CompteClient, d.AdresseArc))
                if (await rd.ReadAsync(ct))
                    d = d with
                    {
                        Client = new AdresseTexte(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5)),
                        Telephone = rd.Texte(6) != "" ? rd.Texte(6) : d.Telephone, Fax = rd.Texte(7) != "" ? rd.Texte(7) : d.Fax,
                        LibellePays = rd.IsDBNull(8) ? d.LibellePays : rd.Texte(8),
                    };

        var tables = await PropositionTexteLibreDb2.TablesAsync(cnx, b, societe, ct);
        var elements = await PropositionTexteLibreDb2.ElementsAsync(cnx, b, societe, numero, cle, d.TypeProduit, tables, ct);

        var entetes = new List<EnteteCanevas>();
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT RTYPD, RCAT, RSCAT, ARTYPE, RCHAP, ARLANG FROM {b}.ARC010F
            WHERE RSOC = ? AND RCHAP IN ({string.Join(", ", ChapitresLus.Select(_ => "?"))}) AND ARLANG IN (' ', ?)
            """, ct, [societe, .. ChapitresLus, d.Langue]))
            while (await rd.ReadAsync(ct)) entetes.Add(new EnteteCanevas(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5)));
        var lignes = await CanevasTexteDb2.LireAsync(cnx, null, b, societe, ChapitresLus, d.Langue, ct);

        // R9 : mentions de norme valables à la date du dossier (enseigne du dossier, puis toutes enseignes)
        var mentions = new List<string>();
        if (d.Norme != "")
            await using (var rd = await Db2Production.Lire(cnx, null, $"""
                SELECT NOARC1, NOARC2, NOARC3, NOARC4 FROM {b}.NOR010F
                WHERE RSOC = ? AND NOENS IN (?, ' ') AND NOCOD = ? AND NODATED <= ?
                ORDER BY CASE WHEN NOENS = ? THEN 0 ELSE 1 END, NODATED DESC, NODATE DESC FETCH FIRST 1 ROW ONLY
                """, ct, societe, d.Enseigne, d.Norme, d.DateDossier is { } dd ? BaseDb2.AAAAMMJJ(dd) : 0, d.Enseigne))
                if (await rd.ReadAsync(ct)) mentions.AddRange(Enumerable.Range(0, 4).Select(i => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.TrimEnd()));
        return new DonneesArc(d, elements, entetes, lignes, new NormeTexte(d.Norme != "", mentions));
    }

    // Texte enregistré : en-tête ARC100F (présent ou non) et lignes ARC105F
    internal static async Task<ArcStocke> StockeAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var existe = false;
        string destinataire = "", expediteur = "", objet = "";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT TANMAI, TAFROM, TASUBJ FROM {b}.ARC100F WHERE RSOC = ? AND RDOSS = ? AND RDCLE = ?
            """, ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) (existe, destinataire, expediteur, objet) = (true, rd.Texte(0), rd.Texte(1), rd.Texte(2));
        var lignes = new List<LigneArc>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT TATXT, TADB, TACHAP FROM {b}.ARC105F WHERE RSOC = ? AND RDOSS = ? AND RDCLE = ? ORDER BY TANLIG
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct)) lignes.Add(Ligne(rd));
        return new ArcStocke(existe, lignes, destinataire, expediteur, objet);
    }

    // Seuls les blancs de fin sont retirés : le retrait en début de ligne fait partie de la mise en page
    private static LigneArc Ligne(System.Data.Common.DbDataReader rd) =>
        new(rd.IsDBNull(0) ? "" : Convert.ToString(rd.GetValue(0))?.TrimEnd() ?? "", rd.Texte(1) == "O", rd.Texte(2));

    public async Task<TexteArcEnregistre?> TexteEnregistreAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        TexteArcEnregistre texte;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCTYPC, a.CCDES1, a.CCDES2, a.CCENSE, a.RGEN, a.RCLI, COALESCE(c.CNOM, ''), a.CCREFC, a.CCDENA, a.CCDENM, a.CCDENJ
            FROM {Bib}.AB001 a LEFT OUTER JOIN {Bib}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.RGEN AND c.RCLI = a.RCLI
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            texte = new TexteArcEnregistre(numero, cle, rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Entier(4), rd.Entier(5), rd.Texte(6), rd.Texte(7),
                BaseDb2.Date(rd.Entier(8), rd.Entier(9), rd.Entier(10)), rd.Texte(0) == "1", false, []);
        }
        var stocke = await StockeAsync(cnx, null, Bib, societe, numero, cle, ct);
        return texte with { Existe = stocke.Existe, Lignes = stocke.Lignes };
    }

    // ------------------------------------------------------------------
    // R18 : enregistrement (ARC100F, ARC105F réécrit) en une transaction
    // ------------------------------------------------------------------
    public Task EnregistrerAsync(int societe, int numero, string cle, IReadOnlyList<LigneArc> lignes, EnvoiArc envoi, string empreinte,
        int? representant, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, numero, cle, lignes, envoi, empreinte, ct,
            representant), ct);

    // Dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        IReadOnlyList<LigneArc> lignes, EnvoiArc envoi, string empreinte, CancellationToken ct, int? representant = null)
    {
        await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "son ARC ne peut plus être modifié", ct);
        await ExigerFabricationSimpleAsync(cnx, tx, b, societe, numero, cle, ct);
        var stocke = await StockeAsync(cnx, tx, b, societe, numero, cle, ct);
        if (ArcDossierTexte.Empreinte(stocke.Existe, stocke.Lignes) != empreinte)
            throw new RegleMetierException("L'ARC a été modifié par un autre utilisateur depuis son ouverture : rechargez-le.");

        // ARC100F : la demande d'édition et d'envoi différés (TAEDIT / TAEMAI) n'est pas touchée en mise à jour (pas de file
        // différée dans le web) ; format PDF et pas de fax en création ; en mise à jour, format et fax gardés (chaîne RPG ARC103 / ARC106)
        var sql = stocke.Existe
            ? $"""
               UPDATE {b}.ARC100F SET TANMAI = ?, TAFROM = ?, TASUBJ = ?
               WHERE RSOC = ? AND RDOSS = ? AND RDCLE = ?
               """
            : $"""
               INSERT INTO {b}.ARC100F (TANMAI, TAFROM, TASUBJ, RSOC, RDOSS, RDCLE, TAEDIT, TAEFAX, TAEMAI, TANFAX, TAFMTM)
               VALUES (?, ?, ?, ?, ?, ?, 'N', ' ', 'N', ' ', '2')
               """;
        await using (var cmd = Db2Production.Commande(cnx, tx, sql, [envoi.Destinataire, envoi.Expediteur, envoi.Objet, societe, numero, cle]))
            await cmd.ExecuteNonQueryAsync(ct);

        await using (var cmd = Db2Production.Commande(cnx, tx, $"DELETE FROM {b}.ARC105F WHERE RSOC = ? AND RDOSS = ? AND RDCLE = ?",
                         [societe, numero, cle]))
            await cmd.ExecuteNonQueryAsync(ct);
        // Lignes insérées par paquets de 100 (un aller-retour par paquet, pendant que l'en-tête est verrouillé)
        foreach (var paquet in lignes.Select((l, i) => (Ligne: l, Rang: i + 1)).Chunk(100))
        {
            await using var cmd = Db2Production.Commande(cnx, tx, $"""
                INSERT INTO {b}.ARC105F (RSOC, RDOSS, RDCLE, TANLIG, TATXT, TADB, TACHAP)
                VALUES {string.Join(", ", paquet.Select(_ => "(?, ?, ?, ?, ?, ?, ?)"))}
                """, [.. paquet.SelectMany(p => new object?[] { societe, numero, cle, p.Rang, p.Ligne.Texte, p.Ligne.Gras ? "O" : "N", p.Ligne.Chapitre })]);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // ------------------------------------------------------------------
    // R13 (F14) : quantité, unité et prix d'AB001
    // ------------------------------------------------------------------
    public Task ConfirmerPrixAsync(int societe, int numero, string cle, PrixArc prix, string empreintePrix, int? representant, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => ConfirmerPrixDansAsync(cnx, tx, Bib, societe, numero, cle, prix, empreintePrix, ct,
            representant), ct);

    // Prix saisis dans la monnaie de la commande ; contre-valeurs (CCPAVE, CCPAQS) égales aux prix, comme l'en-tête du dossier
    // (SaisieEnteteDossierDb2) : plus de conversion euro / franc (anomalie 9)
    internal static async Task ConfirmerPrixDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        PrixArc prix, string empreintePrix, CancellationToken ct, int? representant = null)
    {
        await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "ses prix ne peuvent plus être confirmés", ct);
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT CCTYPC, CCQTEC, CCUNIT, CCPXVE, CCPAVE, CCPXQS, CCPAQS FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, ct, societe, numero, cle))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus.");
            if (rd.Texte(0) != "1") throw new RegleMetierException("La confirmation des prix ne concerne que les fabrications simples.");
            var actuel = new DossierTexte
            {
                Quantite = rd.Entier(1), Unite = rd.Texte(2), PrixSociete = rd.Nombre(3), PrixDevise = rd.Nombre(4), PrixMilleSociete = rd.Nombre(5),
                PrixMilleDevise = rd.Nombre(6),
            };
            if (ArcDossierTexte.EmpreintePrix(actuel) != empreintePrix)
                throw new RegleMetierException("La quantité ou les prix du dossier ont été modifiés depuis l'ouverture de l'ARC : rechargez-le.");
        }
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT COUNT(*) FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND RARG = ?
            """, ct, societe, prix.Unite))
            if (!await rd.ReadAsync(ct) || Convert.ToInt32(rd.GetValue(0)) == 0)
                throw new RegleMetierException($"L'unité de vente « {prix.Unite} » n'existe pas (table UV).");
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            UPDATE {b}.AB001 SET CCQTEC = ?, CCUNIT = ?, CCPXVE = ?, CCPAVE = ?, CCPXQS = ?, CCPAQS = ?
            WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, [prix.Quantite, prix.Unite, prix.PrixUnitaire, prix.PrixUnitaire, prix.PrixSuivant, prix.PrixSuivant, societe, numero, cle]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task ExigerFabricationSimpleAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        await using var rd = await Db2Production.Lire(cnx, tx, $"SELECT CCTYPC FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
            ct, societe, numero, cle);
        if (!await rd.ReadAsync(ct) || rd.Texte(0) != "1") throw new RegleMetierException("L'ARC ne concerne que les fabrications simples.");
    }
}
