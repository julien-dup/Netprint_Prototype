using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Socle.Donnees;
using CleDevis = NetPrint.Modules.Ventes.Contrats.CleDevis;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Enregistrement d'un devis modifié par la saisie (lot S4a).
//
// DEV100 (sous-programme SPSOR) supprime puis réécrit toutes les sous-tables du devis depuis sa mémoire. Ici, décision
// de Julien (02/11/2026) : UPDATE ciblé des seules colonnes que la saisie peut modifier et des résultats du calcul,
// dans D5000F, D60001 et D60002, ligne par ligne. Le reste du devis n'est pas touché ; aucune ligne n'est ajoutée ni
// supprimée.
//
// Accès concurrents :
//   - verrou applicatif PRTLCK (PLFIC = 'D5000F', PLCLE = SSSSCDDDDDVH, PLPROF = profil), convention de la doc
//     Devis2017 §6 : posé à l'ouverture de la saisie, libéré à l'enregistrement ou à l'abandon ;
//   - DEV100 (5250) ne lit pas PRTLCK : contrôle optimiste par une empreinte des colonnes concernées, relevée avant le
//     chargement et recalculée dans la transaction ; si elle a changé, rien n'est écrit.
// Transaction : D5000F, D60001 et D60002 sont déjà écrites en transaction par la décomposition (journalisées).
// =====================================================================

internal sealed record EcriturePied(
    decimal Pra, decimal FraisGeneraux, decimal Commission, decimal Escompte, decimal Ristourne, decimal MajorationReglement,
    decimal FraisFinanciers, decimal FraisStockage, decimal FraisAdministratifs, decimal FraisManutention,
    decimal PrixRevient, decimal PvMini, decimal PvConseille, decimal PoidsPapier);

internal sealed record EcritureElement(
    int Element, int Quantite, int Identiques, int Poses, int Pages, int CouleursRecto, int CouleursVerso, int CouleursBascule,
    string VersoIdentique, int PlaquesDifferentes, int CouleursDifferentes,
    decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini, decimal LargeurTirage, decimal HauteurTirage, decimal GacheVariable,
    decimal Tours, decimal ToursGacheFixe, decimal ToursMillePlus, decimal Metrage, decimal PoidsPapier);

// Reponses : null pour une ligne d'impression ou hors rubrique (DDRES1 à DDRES5 inchangés).
// TauxMachine null : ligne autre qu'une opération (DDPRMA, DDPRMO inchangés).
// Resultat null : ligne non calculée par le moteur (seules ses boîtes sont écrites).
internal sealed record EcritureLigne(
    int Element, int Ligne, decimal Nombre, decimal Temps, decimal Cadence, decimal Quantite, decimal Diviseur,
    decimal[]? Reponses, decimal? TauxMachine, decimal? TauxMainOeuvre,
    decimal? Base, decimal? Resultat, decimal? ResultatMp, decimal? Valeur);

// Livraison D50001 (lots S3b-1) : port recalculé, adresse et critères saisis ; Rrn = n° d'enregistrement relatif dans le
// devis source, 0 = livraison ajoutée par la saisie
internal sealed record EcritureLivraison(long Rrn, int Transporteur, string UnitePrix, decimal MontantPort, decimal MontantPortMillePlus,
    decimal PoidsALivrer, decimal PoidsPayantPour)
{
    public int Priorite { get; init; }
    public decimal Quantite { get; init; }
    public string Departement { get; init; } = "";
    public int Bareme { get; init; }
    public string FormeJuridique { get; init; } = "";
    public string RaisonSociale { get; init; } = "";
    public string Rue1 { get; init; } = "";
    public string Rue2 { get; init; } = "";
    public string CodePostal { get; init; } = "";
    public string Ville { get; init; } = "";
    public string Observation1 { get; init; } = "";
    public string Observation2 { get; init; } = "";
    public string Observation3 { get; init; } = "";

    // Colonnes D50001 écrites, avec leur valeur (blanc pour une zone caractère vide)
    public IReadOnlyList<(string Colonne, object? Valeur)> Colonnes() =>
    [
        ("DEPRIO", Priorite), ("DEQTEL", Quantite), ("DEDEP", Blanc(Departement)), ("DEBART", Bareme), ("DETRSA", Transporteur),
        ("DEFJ", Blanc(FormeJuridique)), ("DERS", Blanc(RaisonSociale)), ("DERUE1", Blanc(Rue1)), ("DERUE2", Blanc(Rue2)),
        ("DEPOST", Blanc(CodePostal)), ("DEVILL", Blanc(Ville)), ("DECOMM", Blanc(Observation1)), ("DECOM2", Blanc(Observation2)),
        ("DECOM3", Blanc(Observation3)), ("DEUNPX", Blanc(UnitePrix)), ("DEMTP1", MontantPort), ("DEMTPM", MontantPortMillePlus),
        ("DEPDSL", PoidsALivrer), ("DEPDPP", PoidsPayantPour),
    ];

    private static string Blanc(string v) => v.Trim() == "" ? " " : v.Trim();
}

// Conditions de livraison et quantité du devis (D5000F), lot S3b-1b
internal sealed record EcritureEnteteLivraison(int Quantite, string Enlevement, string TypePort, int Transporteur, int Lieux,
    string TypeAdresse, int Fractions, int Espacement, string Facturation);

// Zones de l'écran 1 de DEV100 (D5000F) et taux de commission du pied DETCO, lot S3b-2
internal sealed record EcritureEnteteDevis(EtatEntete Valeurs, decimal TauxCommissionPied);

internal sealed record EcritureDevis(EcriturePied Pied, IReadOnlyList<EcritureElement> Elements, IReadOnlyList<EcritureLigne> Lignes,
    IReadOnlyList<EcritureLivraison>? Livraisons = null)
{
    public EcritureEnteteLivraison? Entete { get; init; }
    public EcritureEnteteDevis? EnteteDevis { get; init; }
    public EcritureRecap? Recap { get; init; }               // unité de vente, prix remis, date, observation (lot S3b-3)
    public IReadOnlyList<long> LivraisonsSupprimees { get; init; } = [];
}

internal enum IssueEnregistrement { Enregistre, ModifieAilleurs, VerrouPerdu, LigneIntrouvable }

internal sealed class EnregistrementDevisDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string FichierVerrou = "D5000F";
    private const string CleDevisSql = "RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?";

    private static object[] Cle(int societe, CleDevis cle) => [societe, cle.TypeCout, cle.Numero, cle.Version, cle.Hypothese];

    // PLCLE : société (4), type de coût (1), n° (5), version (1), hypothèse (1)
    public static string CleVerrou(int societe, CleDevis cle) =>
        string.Create(CultureInfo.InvariantCulture, $"{societe:0000}{cle.TypeCout}{cle.Numero:00000}{cle.Version:0}{cle.Hypothese:0}");

    // ---------- Verrou PRTLCK ----------

    // null si le verrou est posé (ou déjà détenu par ce profil), sinon le profil qui le détient
    public async Task<string?> PoserVerrouAsync(int societe, CleDevis cle, string profil, CancellationToken ct = default)
    {
        profil = profil.Trim().ToUpperInvariant();
        var plcle = CleVerrou(societe, cle);
        await using var cnx = await OuvrirAsync(ct);
        var detenteur = await DetenteurAsync(cnx, null, plcle, ct);
        if (detenteur == profil) return null;           // réouverture, ou session précédente interrompue
        if (detenteur is not null) return detenteur;
        try
        {
            await using var cmd = Commande(cnx, null,
                $"INSERT INTO {Bib}.PRTLCK (PLFIC, PLCLE, PLPROF) VALUES (?, ?, ?)", FichierVerrou, plcle, profil);
            await cmd.ExecuteNonQueryAsync(ct);
            return null;
        }
        catch (OdbcException)
        {
            // Clé unique : un autre poste vient de poser le verrou
            return await DetenteurAsync(cnx, null, plcle, ct) ?? "inconnu";
        }
    }

    // Ne libère que son propre verrou
    public async Task LibererVerrouAsync(int societe, CleDevis cle, string profil, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, null, $"DELETE FROM {Bib}.PRTLCK WHERE PLFIC = ? AND PLCLE = ? AND PLPROF = ?",
            FichierVerrou, CleVerrou(societe, cle), profil.Trim().ToUpperInvariant());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<string?> DetenteurAsync(OdbcConnection cnx, OdbcTransaction? tx, string plcle, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, $"SELECT PLPROF FROM {Bib}.PRTLCK WHERE PLFIC = ? AND PLCLE = ?", FichierVerrou, plcle);
        var v = await cmd.ExecuteScalarAsync(ct);
        return v is null or DBNull ? null : Convert.ToString(v)!.Trim().ToUpperInvariant();
    }

    // ---------- État du devis (lot S4b) ----------

    // EnCommande : DETAG = '*' (DEV100 refuse alors modification et nouvelle version) ; Livraisons : lignes de D50001
    public async Task<(bool EnCommande, int Livraisons)> LireEtatAsync(int societe, CleDevis cle, CancellationToken ct = default)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, null, $"""
            SELECT a.DETAG, (SELECT COUNT(*) FROM {b}.D50001 l WHERE l.RSOC = a.RSOC AND l.RCOUT = a.RCOUT AND l.RDEV = a.RDEV
                                AND l.RVERS = a.RVERS AND l.RHYPO = a.RHYPO)
            FROM {b}.D5000F a WHERE a.RSOC = ? AND a.RCOUT = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ?
            """, Cle(societe, cle));
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.Texte(0) == "*", rd.Entier(1)) : (false, 0);
    }

    // ---------- Empreinte (contrôle optimiste) ----------

    public async Task<string> LireEmpreinteAsync(int societe, CleDevis cle, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await EmpreinteAsync(cnx, null, societe, cle, ct);
    }

    private const string ColonnesEntete =
        "DEQTED, DEPRA, DEMFG, DEMCO, DEMES, DEMRI, DEMCR, DEMFF, DEMFS, DEMFA, DEMFMA, DEPR, DEPVM, DEPVC, DEPOIP, DEPVR, " +
        "DEUNIT, DEPVRM, DEDTPA, DEDTPM, DEDTPJ, DEOBSP, " +
        "DECLAL, DEPORT, DETRS, DELIEU, DEFAC, DEFRAC, DEMOIS, DEFATL, " +
        "DEDES1, DEDES2, DEDDEM, DEOPT1, DEOPT3, DEETUD, DECONT, DENORM, DERFIM, DENAEO, DEREPR, DETXRP, DETCO, DEINAT, " +
        "DELRFF, DEHAFF, DE3CFF, DECODH, DELRFA, DEHAFA, DENCAH, DENCAR, DELIPC, DEPPLI, DEPLI, DECAGL, DECAGD, DECADL, DECADD, DETXGA";
    private const string ColonnesElement =
        "RELMT, DDQTEE, DDIDEM, DDPOSE, DDPAGE, DDCRO, DDCVO, DDCBAS, DDVIR, DDPQDF, DDCLDF, DDLRFF, DDHAFF, DD3CFF, DDLRFT, DDHAFT, " +
        "DDGACV, DDNTR, DDNTRG, DDNTRM, DDNML, DDPDSP";
    private const string ColonnesLivraison =
        "RRN(a), DEPRIO, DEBART, DEDEP, DETRSA, DEQTEL, DEPDSL, DEUNPX, DEMTP1, DEMTPM, DEPDPP";
    private const string ColonnesLigne =
        "RELMT, DDLIG, DDNBR, DDTPS, DDCADH, DDQTED, DDDIV, DDRES1, DDRES2, DDRES3, DDRES4, DDRES5, DDPRMA, DDPRMO, " +
        "DDBASE, DDRSQT, DDRSMP, DDVALO";

    // SHA-256 des colonnes que l'enregistrement lit ou écrit, dans un ordre stable
    internal async Task<string> EmpreinteAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, CleDevis cle, CancellationToken ct)
    {
        var b = Bib;
        var texte = new StringBuilder();
        foreach (var sql in new[]
                 {
                     $"SELECT {ColonnesEntete} FROM {b}.D5000F WHERE {CleDevisSql}",
                     $"SELECT {ColonnesElement} FROM {b}.D60001 WHERE {CleDevisSql} ORDER BY RELMT",
                     $"SELECT {ColonnesLigne} FROM {b}.D60002 WHERE {CleDevisSql} ORDER BY RELMT, DDLIG",
                     $"SELECT {ColonnesLivraison} FROM {b}.D50001 a WHERE {CleDevisSql} ORDER BY RRN(a)",
                 })
        {
            await using var cmd = Commande(cnx, tx, sql, Cle(societe, cle));
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                for (var i = 0; i < rd.FieldCount; i++)
                    texte.Append(Convert.ToString(rd.IsDBNull(i) ? "" : rd.GetValue(i), CultureInfo.InvariantCulture)?.Trim()).Append('|');
                texte.Append('\n');
            }
            texte.Append("##\n");
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texte.ToString())));
    }

    // ---------- Enregistrement ----------

    public async Task<IssueEnregistrement> EnregistrerAsync(int societe, CleDevis cle, string profil, string empreinte,
        EcritureDevis ecriture, CancellationToken ct = default)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        using var tx = cnx.BeginTransaction(IsolationLevel.ReadCommitted);

        // 1. Verrou toujours détenu, et devis inchangé depuis l'ouverture de la saisie
        if (await DetenteurAsync(cnx, tx, CleVerrou(societe, cle), ct) != profil.Trim().ToUpperInvariant())
        {
            tx.Rollback();
            return IssueEnregistrement.VerrouPerdu;
        }
        if (await EmpreinteAsync(cnx, tx, societe, cle, ct) != empreinte)
        {
            tx.Rollback();
            return IssueEnregistrement.ModifieAilleurs;
        }

        // 2 à 4. Écriture des colonnes modifiées et des résultats
        if (!await AppliquerAsync(cnx, tx, societe, cle, ecriture, ct))
        {
            tx.Rollback();
            return IssueEnregistrement.LigneIntrouvable;
        }

        tx.Commit();

        // 5. Saisie terminée : libération du verrou (hors transaction, PRTLCK n'est pas forcément journalisé)
        await using (var cmd = Commande(cnx, null, $"DELETE FROM {b}.PRTLCK WHERE PLFIC = ? AND PLCLE = ? AND PLPROF = ?",
                         FichierVerrou, CleVerrou(societe, cle), profil.Trim().ToUpperInvariant()))
            await cmd.ExecuteNonQueryAsync(ct);
        return IssueEnregistrement.Enregistre;
    }

    // UPDATE ciblé des colonnes modifiables et des résultats du calcul (lots S4a et S4b : aussi sur une nouvelle version ou
    // une copie, juste après la recopie des lignes, dans la même transaction). false si une ligne attendue est absente.
    // livraisonsParRrn : false pour une nouvelle version (ses livraisons sont écrites à la recopie, CreationDevisDb2)
    internal async Task<bool> AppliquerAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, CleDevis cle,
        EcritureDevis ecriture, CancellationToken ct, bool livraisonsParRrn = true)
    {
        var b = Bib;
        var devis = Cle(societe, cle);
        // 2. En-tête : montants du pied et poids papier (DEQTED n'est pas modifiable : livraisons)
        var p = ecriture.Pied;
        if (!await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DEPRA = ?, DEMFG = ?, DEMCO = ?, DEMES = ?, DEMRI = ?, DEMCR = ?, DEMFF = ?, DEMFS = ?,
                       DEMFA = ?, DEMFMA = ?, DEPR = ?, DEPVM = ?, DEPVC = ?, DEPOIP = ?
                WHERE {CleDevisSql}
                """,
                [p.Pra, p.FraisGeneraux, p.Commission, p.Escompte, p.Ristourne, p.MajorationReglement, p.FraisFinanciers,
                 p.FraisStockage, p.FraisAdministratifs, p.FraisManutention, p.PrixRevient, p.PvMini, p.PvConseille, p.PoidsPapier,
                 .. devis], ct))
            return false;

        // 2 bis. Quantité et conditions de livraison (lot S3b-1b)
        if (ecriture.Entete is { } en && !await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DEQTED = ?, DECLAL = ?, DEPORT = ?, DETRS = ?, DELIEU = ?, DEFAC = ?, DEFRAC = ?, DEMOIS = ?, DEFATL = ?
                WHERE {CleDevisSql}
                """,
                [en.Quantite, Blanc(en.Enlevement), Blanc(en.TypePort), en.Transporteur, en.Lieux, Blanc(en.TypeAdresse), en.Fractions,
                 en.Espacement, Blanc(en.Facturation), .. devis], ct))
            return false;

        // 2 ter. Zones de l'en-tête (écran 1 de DEV100) et taux de commission du pied (lot S3b-2)
        if (ecriture.EnteteDevis is { } ed)
        {
            var v = ed.Valeurs;
            if (!await ExecuterAsync(cnx, tx, $"""
                    UPDATE {b}.D5000F SET DEDES1 = ?, DEDES2 = ?, DEDDEM = ?, DEOPT1 = ?, DEOPT3 = ?, DEETUD = ?, DECONT = ?, DENORM = ?,
                           DERFIM = ?, DENAEO = ?, DEREPR = ?, DETXRP = ?, DETCO = ?, DEINAT = ?, DELRFF = ?, DEHAFF = ?, DE3CFF = ?,
                           DECODH = ?, DELRFA = ?, DEHAFA = ?, DENCAH = ?, DENCAR = ?, DELIPC = ?, DEPPLI = ?, DEPLI = ?,
                           DECAGL = ?, DECAGD = ?, DECADL = ?, DECADD = ?, DETXGA = ?
                    WHERE {CleDevisSql}
                    """,
                    [Zone(v.Designation1, 40), Zone(v.Designation2, 40), v.DateDemande, Zone(v.QuantiteJuste, 1), Zone(v.SensEnroulement, 1),
                     v.Etude, Zone(v.Contact, 39), Zone(v.Norme, 4), Zone(v.RefImprime, 15), v.AdresseOffre, v.Representant,
                     v.TauxCommission, ed.TauxCommissionPied, Zone(v.Fabricant, 3), v.LargeurFini, v.HauteurFini, v.Cote3,
                     Zone(v.CodeHauteur, 1), v.LargeurOuvert, v.HauteurOuvert, v.Cahiers, v.Carbones, v.LiassesParCarnet,
                     Zone(v.TypePli, 1), v.NbPli, v.CarollGauche, Zone(v.CarollGaucheOn, 1), v.CarollDroite, Zone(v.CarollDroiteOn, 1),
                     v.Gache, .. devis], ct))
                return false;
        }

        // 2 quater. Récap : unité de vente, prix remis par unité et mille plus, date et observation du prix (lot S3b-3)
        if (ecriture.Recap is { } rc && !await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DEUNIT = ?, DEPVR = ?, DEPVRM = ?, DEDTPA = ?, DEDTPM = ?, DEDTPJ = ?, DEOBSP = ?
                WHERE {CleDevisSql}
                """,
                [Zone(rc.Unite, 2), rc.PvRemis, rc.PvRemisMillePlus, rc.DatePrix / 10000, rc.DatePrix / 100 % 100, rc.DatePrix % 100,
                 Zone(rc.Observation, 40), .. devis], ct))
            return false;

        // 3. Éléments : données saisies et quantités calculées (CALNTR)
        foreach (var e in ecriture.Elements)
            if (!await ExecuterAsync(cnx, tx, $"""
                    UPDATE {b}.D60001 SET DDQTEE = ?, DDIDEM = ?, DDPOSE = ?, DDPAGE = ?, DDCRO = ?, DDCVO = ?, DDCBAS = ?, DDVIR = ?,
                           DDPQDF = ?, DDCLDF = ?, DDLRFF = ?, DDHAFF = ?, DD3CFF = ?, DDLRFT = ?, DDHAFT = ?, DDGACV = ?,
                           DDNTR = ?, DDNTRG = ?, DDNTRM = ?, DDNML = ?, DDPDSP = ?
                    WHERE {CleDevisSql} AND RELMT = ?
                    """,
                    [e.Quantite, e.Identiques, e.Poses, e.Pages, e.CouleursRecto, e.CouleursVerso, e.CouleursBascule,
                     e.VersoIdentique == "" ? " " : e.VersoIdentique, e.PlaquesDifferentes, e.CouleursDifferentes,
                     e.LargeurFini, e.HauteurFini, e.Cote3Fini, e.LargeurTirage, e.HauteurTirage, e.GacheVariable,
                     e.Tours, e.ToursGacheFixe, e.ToursMillePlus, e.Metrage, e.PoidsPapier, .. devis, e.Element], ct))
                return false;

        // 4. Lignes : boîtes, réponses, taux et résultats
        foreach (var l in ecriture.Lignes)
        {
            var colonnes = new List<string> { "DDNBR = ?", "DDTPS = ?", "DDCADH = ?", "DDQTED = ?", "DDDIV = ?" };
            var valeurs = new List<object?> { l.Nombre, l.Temps, l.Cadence, l.Quantite, l.Diviseur };
            if (l.TauxMachine is not null)
            {
                colonnes.AddRange(["DDPRMA = ?", "DDPRMO = ?"]);
                valeurs.AddRange([l.TauxMachine, l.TauxMainOeuvre]);
            }
            if (l.Reponses is { } r)
            {
                colonnes.AddRange(["DDRES1 = ?", "DDRES2 = ?", "DDRES3 = ?", "DDRES4 = ?", "DDRES5 = ?"]);
                valeurs.AddRange([r[0], r[1], r[2], r[3], r[4]]);
            }
            if (l.Resultat is not null)
            {
                colonnes.AddRange(["DDBASE = ?", "DDRSQT = ?", "DDRSMP = ?", "DDVALO = ?"]);
                valeurs.AddRange([l.Base, l.Resultat, l.ResultatMp, l.Valeur]);
            }
            if (!await ExecuterAsync(cnx, tx,
                    $"UPDATE {b}.D60002 SET {string.Join(", ", colonnes)} WHERE {CleDevisSql} AND RELMT = ? AND DDLIG = ?",
                    [.. valeurs, .. devis, l.Element, l.Ligne], ct))
                return false;
        }

        // 5. Livraisons D50001 (enregistrement repéré par son n° relatif) : suppression, mise à jour, ajout
        if (livraisonsParRrn)
        {
            foreach (var rrn in ecriture.LivraisonsSupprimees)
                if (!await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.D50001 a WHERE {CleDevisSql} AND RRN(a) = ?", [.. devis, rrn], ct))
                    return false;
            foreach (var l in ecriture.Livraisons ?? [])
            {
                var cols = l.Colonnes();
                var ok = l.Rrn != 0
                    ? await ExecuterAsync(cnx, tx,
                        $"UPDATE {b}.D50001 a SET {string.Join(", ", cols.Select(c => $"{c.Colonne} = ?"))} WHERE {CleDevisSql} AND RRN(a) = ?",
                        [.. cols.Select(c => c.Valeur), .. devis, l.Rrn], ct)
                    : await ExecuterAsync(cnx, tx,
                        $"INSERT INTO {b}.D50001 (RSOC, RCOUT, RDEV, RVERS, RHYPO, {string.Join(", ", cols.Select(c => c.Colonne))}) VALUES (?, ?, ?, ?, ?, {string.Join(", ", cols.Select(_ => "?"))})",
                        [.. devis, .. cols.Select(c => c.Valeur)], ct);
                if (!ok) return false;
            }
        }
        return true;
    }

    private static string Blanc(string v) => v.Trim() == "" ? " " : v.Trim();

    // Zone alphanumérique de longueur fixe (texte saisi tronqué à la longueur de la colonne)
    private static string Zone(string v, int longueur) => Blanc(v.Length > longueur ? v[..longueur] : v);

    // true si exactement une ligne a été mise à jour
    private static async Task<bool> ExecuterAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, object?[] valeurs, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}
