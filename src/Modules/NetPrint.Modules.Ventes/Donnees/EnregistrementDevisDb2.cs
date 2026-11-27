using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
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
// supprimée, sauf (lot S3c-1) pour un élément dont la machine d'impression a changé : ses lignes D60002 sont supprimées
// puis réécrites comme SPSOR (lignes gardées : toutes leurs colonnes d'origine ; lignes recréées : colonnes du détail).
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
    decimal PrixRevient, decimal PvMini, decimal PvConseille, decimal PoidsPapier,
    PiedMillePlus? MillePlus = null);          // lot S5j : colonnes mille plus de D5000F (null : non écrites)

internal sealed record EcritureElement(
    int Element, int Quantite, int Identiques, int Poses, int Pages, int CouleursRecto, int CouleursVerso, int CouleursBascule,
    string VersoIdentique, int PlaquesDifferentes, int CouleursDifferentes,
    decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini, decimal LargeurTirage, decimal HauteurTirage, decimal GacheVariable,
    decimal Tours, decimal ToursGacheFixe, decimal ToursMillePlus, decimal Metrage, decimal PoidsPapier)
{
    public EtatPapier? Papier { get; init; }   // lot S3c-1 : zones papier, écrites si le papier a changé
    public string? Machine { get; init; }      // lot S3c-1 : DDSECT, écrite si la machine a changé
    public string? Designation { get; init; }  // lot S3c-3 : DDDESI, écrite si saisie ou pour une copie
    public EcritureImposition? Imposition { get; init; }   // lot S3c-7 : zones de l'imposition, écrites si changées
    public string? Provenance { get; init; }   // recette du 18/11 : DDPROV, écrite si changée
    // Recette du 27/11 : outils D6001C (DDNOUT, DDNOU1, DDNOU2), écrits s'ils ont changé (ligne créée si absente)
    public (int Outil, int Supplementaire1, int Supplementaire2)? Outils { get; init; }
}

// Lot S3c-7 : zones de l'imposition (DDPOSL, DDPOSH, DDLOUH, DDTYBA, DDNBFT, DDLRFO, DDHAFO, DDBOFL, DDPRPI, DDFIPR) ;
// lot S3c-9 : type de pli, fond perdu, dépassant / grecquage (DDPLI, DDFOND, DDTFON, DDDOUG, DDTDG)
internal sealed record EcritureImposition(int PosesLargeur, int PosesHauteur, string Sens, string TypeBascule, int NbFeuilles,
    decimal LargeurOuvert, decimal HauteurOuvert, int BordFeuille, int PrisePince, int FinPression,
    string TypePli, string FondPerdu, decimal TailleFondPerdu, string Depassant, decimal TailleDepassant);

// Lot S3c-3 : élément copié (Element = n° en mémoire, Source = n° de l'élément enregistré recopié)
// Lot S5a : Source 0 = élément vierge : ligne D60001 créée avec les colonnes Vierge (SPAVDF), le reste à blanc ou à zéro
internal sealed record ElementCopie(int Element, int Source)
{
    public IReadOnlyDictionary<string, object> Vierge { get; init; } = new Dictionary<string, object>();
}

// Lot S3c-3 : texte libre réécrit (Element 0 = devis, D50004 ; sinon D60004), lignes numérotées 1 à n
internal sealed record EcritureTexte(int Element, IReadOnlyList<NetPrint.Modules.Ventes.Moteur.Modele.LigneTexteLibre> Lignes);

// Ligne D60002 réécrite (lot S3c-1, machine changée) : Ancienne = DDLIG d'origine (0 = ligne recréée), Ligne = nouveau DDLIG
internal sealed record EcritureLigneComplete(
    int Ancienne, int Ligne, string Type, string Reference, string Regle,
    decimal Nombre, decimal Temps, decimal Cadence, decimal Quantite, decimal Diviseur,
    decimal[]? Reponses, decimal? TauxMachine, decimal? TauxMainOeuvre,
    decimal? Base, decimal? Resultat, decimal? ResultatMp, decimal? Valeur)
{
    public int Rubrique { get; init; }
    public string Ap { get; init; } = "";             // DDAP : I = impression, P = rubrique
    public int RubriqueLigne { get; init; }           // DDRULI
    public int Sequence { get; init; }
    public string? Commentaire { get; init; }   // DDCOMF ; null = celui de la ligne d'origine
    public string TypeReponses { get; init; } = "";   // DDTREP
    public string Libelle { get; init; } = "";        // DDLBRF
    public string Atelier { get; init; } = "";        // DDATEL
    public string TypePrix { get; init; } = "";       // DDTYPX
    public decimal PrixBase { get; init; }            // DDPXFP
    public decimal PrixProportionnel { get; init; }   // DDPXF
    public decimal QuantiteProportionnelle { get; init; }   // DDQP
    public decimal Coefficient { get; init; }         // DDCOEF
    public bool PrixModifies { get; init; }           // recette du 18/11 : ligne gardée dont prix et libellé sont réécrits
    public int? SequenceGache { get; init; }          // DDNSEQ (impression : LINSEQ)
    public decimal? GacheProgressive { get; init; }   // DDPGAV (impression : LIPGAV)
    public bool Forcee { get; init; }                 // DDMDIF = '*' : ligne modifiée à la main (TNMDIF de DEV100)
}

internal sealed record ReecritureLignes(int Element, IReadOnlyList<EcritureLigneComplete> Lignes);

// Reponses : null pour une ligne d'impression ou hors rubrique (DDRES1 à DDRES5 inchangés).
// TauxMachine null : ligne autre qu'une opération (DDPRMA, DDPRMO inchangés).
// Resultat null : ligne non calculée par le moteur (seules ses boîtes sont écrites).
internal sealed record EcritureLigne(
    int Element, int Ligne, decimal Nombre, decimal Temps, decimal Cadence, decimal Quantite, decimal Diviseur,
    decimal[]? Reponses, decimal? TauxMachine, decimal? TauxMainOeuvre,
    decimal? Base, decimal? Resultat, decimal? ResultatMp, decimal? Valeur)
{
    public string? Commentaire { get; init; }   // DDCOMF, null = inchangé (recette du 13/11)
    // DDMDIF = '*' (TNMDIF de DEV100) : ligne modifiée à la main ; à la réouverture, ses tableaux ne remplacent plus les
    // valeurs saisies (recette du 26/11). Jamais remis à blanc, comme DEV100
    public bool Forcee { get; init; }
}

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
    string TypeAdresse, int Fractions, int Espacement, string Facturation, bool ProductionStockee);

// Zones de l'écran 1 de DEV100 (D5000F) et taux de commission du pied DETCO, lot S3b-2
internal sealed record EcritureEnteteDevis(EtatEntete Valeurs, decimal TauxCommissionPied);

internal sealed record EcritureDevis(EcriturePied Pied, IReadOnlyList<EcritureElement> Elements, IReadOnlyList<EcritureLigne> Lignes,
    IReadOnlyList<EcritureLivraison>? Livraisons = null)
{
    public EcritureEnteteLivraison? Entete { get; init; }
    public EcritureEnteteDevis? EnteteDevis { get; init; }
    public EcritureRecap? Recap { get; init; }               // unité de vente, prix remis, date, observation (lot S3b-3)
    public IReadOnlyList<long> LivraisonsSupprimees { get; init; } = [];
    public IReadOnlyList<ReecritureLignes> LignesReecrites { get; init; } = [];   // lot S3c-1
    // Éléments dont les étapes et rubriques (D60001P, D60001R) sont régénérées depuis les lignes (SaveEtape), lot S3c-2
    public IReadOnlyList<int> EtapesRegenerees { get; init; } = [];
    // Lot S3c-3 : éléments copiés et supprimés, textes libres, frais annexes (null : inchangés), renumérotation
    public IReadOnlyList<ElementCopie> Copies { get; init; } = [];
    public IReadOnlyList<int> ElementsSupprimes { get; init; } = [];
    public IReadOnlyList<EcritureTexte> Textes { get; init; } = [];
    // Recette du 27/11 : texte technique du devis (D50002, DETXT1 à DETXT6) ; null : inchangé
    public IReadOnlyList<string>? TexteTechnique { get; init; }
    public IReadOnlyList<LigneFrais>? Frais { get; init; }
    // Lot S5d : coefficients prix (D50009, par version) et marges par poste (D50003) ; null : inchangés
    public CoefficientsPrix? CoefficientsPrix { get; init; }
    public IReadOnlyDictionary<string, decimal>? Marges { get; init; }
    public IReadOnlyList<(int Ancien, int Nouveau)> Numerotation { get; init; } = [];
    // Lot S5a : nouveau devis : tous les taux du pied (SPRECA) ; null : seul DETCO est écrit (2 ter)
    public NetPrint.Modules.Ventes.Moteur.TauxPiedEnregistres? TauxPied { get; init; }
}

internal enum IssueEnregistrement { Enregistre, ModifieAilleurs, VerrouPerdu, LigneIntrouvable }

internal sealed class EnregistrementDevisDb2(IConfiguration config, ILogger<EnregistrementDevisDb2> journal)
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

    // Profil qui tient le verrou de saisie du devis (PRTLCK), null s'il est libre
    public async Task<string?> DetenteurVerrouAsync(int societe, CleDevis cle, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await DetenteurAsync(cnx, null, CleVerrou(societe, cle), ct);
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
        "DECLAL, DEPORT, DETRS, DELIEU, DEFAC, DEFRAC, DEMOIS, DEFATL, DEOPT2, " +
        "DEDES1, DEDES2, DEDDEM, DEOPT1, DEOPT3, DEETUD, DECONT, DENORM, DERFIM, DENAEO, DEREPR, DETXRP, DETCO, DEINAT, " +
        "DELRFF, DEHAFF, DE3CFF, DECODH, DELRFA, DEHAFA, DENCAH, DENCAR, DELIPC, DEPPLI, DEPLI, DECAGL, DECAGD, DECADL, DECADD, DETXGA, " +
        "DENRCA, DEEMBP, " +
        "DEOPT4, DEPRAM, DEPRM, DEPVMM, DEPVCM, DEMCOM, DEMFGM, DEMFFM, DEMFSM, DEMCRM, DEMFMM, DEMFAM, DEMRIM, DEMESM, " +
        "DETFG, DETRIS, DETMGM, DETMGC, DETMCR, DETFMA, DETFAD, DETFST, DETFFI, DETESC, DETXHO, DEMTHO";
    private const string ColonnesElement =
        "RELMT, DDQTEE, DDIDEM, DDPOSE, DDPAGE, DDCRO, DDCVO, DDCBAS, DDVIR, DDPQDF, DDCLDF, DDLRFF, DDHAFF, DD3CFF, DDLRFT, DDHAFT, " +
        "DDGACV, DDNTR, DDNTRG, DDNTRM, DDNML, DDPDSP, DDSECT, DDSORT, DDSSOR, DDGRAM, DDPAPI, DDPA, " +
        "DDPLI, DDFOND, DDTFON, DDDOUG, DDTDG, " +
        // Revue du 09/11 : toutes les colonnes que l'enregistrement peut écrire (papier, imposition, désignation)
        "DDBCK, DDFOUB, DDCOUL, DDLRFP, DDHAFP, DDEPAIS, DDUNEPAI, DDFRN, DDUA, DDDA, DDCO, DDCON, DDCOMM, DDHSTK, " +
        "DDPOSL, DDPOSH, DDLOUH, DDTYBA, DDNBFT, DDLRFO, DDHAFO, DDBOFL, DDPRPI, DDFIPR, DDDESI, DDPROV";
    private const string ColonnesLivraison =
        "RRN(a), DEPRIO, DEBART, DEDEP, DETRSA, DEQTEL, DEPDSL, DEUNPX, DEMTP1, DEMTPM, DEPDPP";
    private const string ColonnesLigne =
        "RELMT, DDLIG, DDNBR, DDTPS, DDCADH, DDQTED, DDDIV, DDRES1, DDRES2, DDRES3, DDRES4, DDRES5, DDPRMA, DDPRMO, " +
        "DDBASE, DDRSQT, DDRSMP, DDVALO";

    // SHA-256 des colonnes que l'enregistrement lit ou écrit, dans un ordre stable (une colonne de D5000F, D60001 ou D60002
    // écrite par AppliquerAsync doit y figurer : sinon une modification faite ailleurs entre-temps serait écrasée sans
    // message). Couleurs (D60003), outils (D6001C) et étapes (D60001P, D60001R), réécrits pour une copie, un changement de
    // machine ou de rubriques, y sont aussi (revue du 09/11) : toutes leurs colonnes, car les étapes sont supprimées puis
    // recréées (une zone écrite ailleurs serait perdue) ; triées sur leur clé unique DDS, donc dans un ordre stable
    internal async Task<string> EmpreinteAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, CleDevis cle, CancellationToken ct)
    {
        var b = Bib;
        var texte = new StringBuilder();
        object[] cleDevis = Cle(societe, cle);
        object[] version = [societe, cle.TypeCout, cle.Numero, cle.Version];
        // Lot S5c : textes libres (D50004 devis, D60004 éléments) et frais annexes (D50005, par version) dans l'empreinte
        foreach (var (sql, parametres) in new (string, object[])[]
                 {
                     ($"SELECT {ColonnesEntete} FROM {b}.D5000F WHERE {CleDevisSql}", cleDevis),
                     ($"SELECT {ColonnesElement} FROM {b}.D60001 WHERE {CleDevisSql} ORDER BY RELMT", cleDevis),
                     ($"SELECT {ColonnesLigne} FROM {b}.D60002 WHERE {CleDevisSql} ORDER BY RELMT, DDLIG", cleDevis),
                     ($"SELECT {ColonnesLivraison} FROM {b}.D50001 a WHERE {CleDevisSql} ORDER BY RRN(a)", cleDevis),
                     ($"SELECT F14LIG, F14TXT, F14DB FROM {b}.D50004 WHERE {CleDevisSql} ORDER BY F14LIG", cleDevis),
                     // Recette du 27/11 : texte technique (D50002), écrit par l'en-tête
                     ($"SELECT DETXT1, DETXT2, DETXT3, DETXT4, DETXT5, DETXT6 FROM {b}.D50002 WHERE {CleDevisSql}", cleDevis),
                     ($"SELECT RELMT, F24LIG, F24TXT, F24DB FROM {b}.D60004 WHERE {CleDevisSql} ORDER BY RELMT, F24LIG", cleDevis),
                     ($"SELECT F15LIG, F15ART, F15DES, F15QTE, F15PRU, F15PMA, F15PVT FROM {b}.D50005 WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? ORDER BY F15LIG", version),
                     // Lot S5d : coefficients prix et marges par poste
                     ($"SELECT DPBASE, DPCOE1, DPCOE2, DPCOE3, DPCOE4, DPCOE5, DPCOE6, DPCOE7, DPCOE8, DPCOE9, DPCO10 FROM {b}.D50009 WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?", version),
                     ($"SELECT DCREF, DCCOF1, DCCOF2 FROM {b}.D50003 WHERE {CleDevisSql} ORDER BY DCREF", cleDevis),
                     ($"SELECT * FROM {b}.D60003 WHERE {CleDevisSql} ORDER BY RELMT", cleDevis),
                     ($"SELECT * FROM {b}.D6001C WHERE {CleDevisSql} ORDER BY RELMT", cleDevis),
                     ($"SELECT * FROM {b}.D60001P WHERE {CleDevisSql} ORDER BY RELMT, DPORD", cleDevis),
                     ($"SELECT * FROM {b}.D60001R WHERE {CleDevisSql} ORDER BY RELMT, DPORD, DDRUBF", cleDevis),
                 })
        {
            await using var cmd = Commande(cnx, tx, sql, parametres);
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

        // 5. Saisie terminée : libération du verrou (hors transaction, PRTLCK n'est pas forcément journalisé). Le devis est
        // enregistré : une erreur ici ne doit pas le faire croire perdu. Le verrou resté en place est repris par le même
        // profil à sa prochaine saisie. L'erreur est gardée dans les journaux techniques.
        try
        {
            await using var cmd = Commande(cnx, null, $"DELETE FROM {b}.PRTLCK WHERE PLFIC = ? AND PLCLE = ? AND PLPROF = ?",
                FichierVerrou, CleVerrou(societe, cle), profil.Trim().ToUpperInvariant());
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (OdbcException ex)
        {
            journal.LogWarning(ex, "Devis {Cle} enregistré, mais verrou PRTLCK non libéré (profil {Profil})",
                CleVerrou(societe, cle), profil.Trim().ToUpperInvariant());
        }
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
        // 2 a. Lot S5j : colonnes mille plus (SPAlimVal puis DS FENT de DEV100) : DEPRAM VM(40), DEPRM VM(31), DEPVMM VM(35) et
        // DEPVCM VM(36) par unité de vente, DEMCOM VM(44), DEMFGM VM(30), majorations F5M…M, DEMFAM jamais alimenté (0)
        if (p.MillePlus is { } mp && !await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DEPRAM = ?, DEPRM = ?, DEPVMM = ?, DEPVCM = ?, DEMCOM = ?, DEMFGM = ?, DEMFFM = ?, DEMFSM = ?,
                       DEMCRM = ?, DEMFMM = ?, DEMFAM = ?, DEMRIM = ?, DEMESM = ?
                WHERE {CleDevisSql}
                """,
                [mp.Pra, mp.PrixRevient, mp.PvMiniUv, mp.PvConseilleUv, mp.FraisCommerciaux, mp.FraisGeneraux, mp.FraisFinanciers,
                 mp.FraisStockage, mp.MajorationReglement, mp.Manutention, 0m, mp.Ristourne, mp.Escompte, .. devis], ct))
            return false;

        // 2 bis. Quantité et conditions de livraison (lot S3b-1b)
        if (ecriture.Entete is { } en && !await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DEQTED = ?, DECLAL = ?, DEPORT = ?, DETRS = ?, DELIEU = ?, DEFAC = ?, DEFRAC = ?, DEMOIS = ?, DEFATL = ?, DEOPT2 = ?
                WHERE {CleDevisSql}
                """,
                [en.Quantite, Blanc(en.Enlevement), Blanc(en.TypePort), en.Transporteur, en.Lieux, Blanc(en.TypeAdresse), en.Fractions,
                 en.Espacement, Blanc(en.Facturation), en.ProductionStockee ? "O" : "N", .. devis], ct))
            return false;

        // 2 ter. Zones de l'en-tête (écran 1 de DEV100) et taux de commission du pied (lot S3b-2)
        if (ecriture.EnteteDevis is { } ed)
        {
            var v = ed.Valeurs;
            if (!await ExecuterAsync(cnx, tx, $"""
                    UPDATE {b}.D5000F SET DEDES1 = ?, DEDES2 = ?, DEDDEM = ?, DEOPT1 = ?, DEOPT3 = ?, DEETUD = ?, DECONT = ?, DENORM = ?,
                           DERFIM = ?, DENAEO = ?, DEREPR = ?, DETXRP = ?, DETCO = ?, DEINAT = ?, DELRFF = ?, DEHAFF = ?, DE3CFF = ?,
                           DECODH = ?, DELRFA = ?, DEHAFA = ?, DENCAH = ?, DENCAR = ?, DELIPC = ?, DEPPLI = ?, DEPLI = ?,
                           DECAGL = ?, DECAGD = ?, DECADL = ?, DECADD = ?, DETXGA = ?, DEOPT4 = ?, DENRCA = ?, DEEMBP = ?
                    WHERE {CleDevisSql}
                    """,
                    [Zone(v.Designation1, 40), Zone(v.Designation2, 40), v.DateDemande, Zone(v.QuantiteJuste, 1), Zone(v.SensEnroulement, 1),
                     v.Etude, Zone(v.Contact, 39), Zone(v.Norme, 4), Zone(v.RefImprime, 15), v.AdresseOffre, v.Representant,
                     v.TauxCommission, ed.TauxCommissionPied, Zone(v.Fabricant, 3), v.LargeurFini, v.HauteurFini, v.Cote3,
                     Zone(v.CodeHauteur, 1), v.LargeurOuvert, v.HauteurOuvert, v.Cahiers, v.Carbones, v.LiassesParCarnet,
                     Zone(v.TypePli, 1), v.NbPli, v.CarollGauche, Zone(v.CarollGaucheOn, 1), v.CarollDroite, Zone(v.CarollDroiteOn, 1),
                     v.Gache, Zone(v.Enseigne, 1), v.CahiersAssembler, v.EmballagePar, .. devis], ct))
                return false;
        }

        // 2 ter bis. Nouveau devis : taux du pied calculés par SPRECA (lot S5a)
        if (ecriture.TauxPied is { } tp && !await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DETCO = ?, DETFG = ?, DETRIS = ?, DETMGM = ?, DETMGC = ?, DETMCR = ?, DETFMA = ?, DETFAD = ?,
                       DETFST = ?, DETFFI = ?, DETESC = ?, DETXHO = ?, DEMTHO = ?
                WHERE {CleDevisSql}
                """,
                [tp.Commission, tp.FraisGeneraux, tp.Ristourne, tp.MargeMini, tp.MargeConseillee, tp.MajorationReglement, tp.Manutention,
                 tp.FraisAdministratifs, tp.FraisStockage, tp.FraisFinanciers, tp.Escompte, tp.TauxHonoraires, tp.MontantHonoraires, .. devis], ct))
            return false;

        // 2 quater. Récap : unité de vente, prix remis par unité et mille plus, date et observation du prix (lot S3b-3)
        if (ecriture.Recap is { } rc && !await ExecuterAsync(cnx, tx, $"""
                UPDATE {b}.D5000F SET DEUNIT = ?, DEPVR = ?, DEPVRM = ?, DEDTPA = ?, DEDTPM = ?, DEDTPJ = ?, DEOBSP = ?
                WHERE {CleDevisSql}
                """,
                [Zone(rc.Unite, 2), rc.PvRemis, rc.PvRemisMillePlus, rc.DatePrix / 10000, rc.DatePrix / 100 % 100, rc.DatePrix % 100,
                 Zone(rc.Observation, 40), .. devis], ct))
            return false;

        // 2 quinquies. Éléments copiés puis supprimés (lot S3c-3). Une copie reprend en base l'élément enregistré dont elle
        // vient (D60001, outils D6001C, couleurs D60003, lignes D60002) ; ses zones et ses lignes sont ensuite réécrites
        // depuis la mémoire (3, 3 bis, 4 bis), ses étapes régénérées (4 ter). Un élément supprimé l'est de toutes ses tables.
        foreach (var c in ecriture.Copies)
            if (!await CopierElementAsync(cnx, tx, devis, c, ct))
                return false;
        foreach (var el in ecriture.ElementsSupprimes)
            if (!await SupprimerElementAsync(cnx, tx, devis, el, ct))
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

        // 3 bis. Machine et papier (lot S3c-1)
        foreach (var e in ecriture.Elements)
        {
            if (e.Machine is { } machine && !await ExecuterAsync(cnx, tx,
                    $"UPDATE {b}.D60001 SET DDSECT = ? WHERE {CleDevisSql} AND RELMT = ?", [Zone(machine, 3), .. devis, e.Element], ct))
                return false;
            if (e.Papier is { } pa && !await ExecuterAsync(cnx, tx, $"""
                    UPDATE {b}.D60001 SET DDSORT = ?, DDSSOR = ?, DDBCK = ?, DDFOUB = ?, DDGRAM = ?, DDCOUL = ?, DDPAPI = ?, DDLRFP = ?,
                           DDHAFP = ?, DDEPAIS = ?, DDUNEPAI = ?, DDFRN = ?, DDUA = ?, DDDA = ?, DDPA = ?, DDCO = ?, DDCON = ?,
                           DDCOMM = ?, DDHSTK = ?
                    WHERE {CleDevisSql} AND RELMT = ?
                    """,
                    [Zone(pa.Sorte, 6), Zone(pa.SousSorte, 3), Zone(pa.Bck, 1), Zone(pa.FeuilleOuBobine, 1), pa.Grammage, Zone(pa.Coloris, 3),
                     pa.CodePapier, pa.Laize, pa.Hauteur, (int)pa.Epaisseur, Zone(pa.UniteEpaisseur, 3), pa.Fournisseur, Zone(pa.UniteAchat, 2),
                     pa.DateAchat, pa.PrixAchat, Zone(pa.Conditionnement, 1), pa.ConditionnementNumerique, Zone(pa.Commentaire, 25),
                     Zone(pa.Stocke, 1), .. devis, e.Element], ct))
                return false;
            // Lot S3c-7 : imposition
            if (e.Imposition is { } im && !await ExecuterAsync(cnx, tx, $"""
                    UPDATE {b}.D60001 SET DDPOSL = ?, DDPOSH = ?, DDLOUH = ?, DDTYBA = ?, DDNBFT = ?, DDLRFO = ?, DDHAFO = ?,
                           DDBOFL = ?, DDPRPI = ?, DDFIPR = ?, DDPLI = ?, DDFOND = ?, DDTFON = ?, DDDOUG = ?, DDTDG = ?
                    WHERE {CleDevisSql} AND RELMT = ?
                    """,
                    [im.PosesLargeur, im.PosesHauteur, Zone(im.Sens, 1), Zone(im.TypeBascule, 1), im.NbFeuilles, im.LargeurOuvert,
                     im.HauteurOuvert, im.BordFeuille, im.PrisePince, im.FinPression, Zone(im.TypePli, 6), Zone(im.FondPerdu, 1),
                     im.TailleFondPerdu, Zone(im.Depassant, 1), im.TailleDepassant, .. devis, e.Element], ct))
                return false;
            if (e.Provenance is { } provenance && !await ExecuterAsync(cnx, tx,
                    $"UPDATE {b}.D60001 SET DDPROV = ? WHERE {CleDevisSql} AND RELMT = ?", [Zone(provenance, 1), .. devis, e.Element], ct))
                return false;
            if (e.Designation is { } designation && !await ExecuterAsync(cnx, tx,
                    $"UPDATE {b}.D60001 SET DDDESI = ? WHERE {CleDevisSql} AND RELMT = ?", [Zone(designation, 25), .. devis, e.Element], ct))
                return false;
            if (e.Outils is { } outils
                && !await ExecuterAsync(cnx, tx, $"UPDATE {b}.D6001C SET DDNOUT = ?, DDNOU1 = ?, DDNOU2 = ? WHERE {CleDevisSql} AND RELMT = ?",
                    [outils.Outil, outils.Supplementaire1, outils.Supplementaire2, .. devis, e.Element], ct)
                && !await ExecuterAsync(cnx, tx,
                    $"INSERT INTO {b}.D6001C (RSOC, RCOUT, RDEV, RVERS, RHYPO, RELMT, DDNOUT, DDNOU1, DDNOU2) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)",
                    [.. devis, e.Element, outils.Outil, outils.Supplementaire1, outils.Supplementaire2], ct))
                return false;
        }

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
            if (l.Commentaire is { } commentaire)
            {
                colonnes.Add("DDCOMF = ?");
                valeurs.Add(Zone(commentaire, 10));
            }
            if (l.Forcee)
            {
                colonnes.Add("DDMDIF = ?");   // recette du 26/11 : ligne modifiée à la main (TNMDIF de DEV100)
                valeurs.Add("*");
            }
            if (l.Resultat is not null)
            {
                colonnes.AddRange(["DDBASE = ?", "DDRSQT = ?", "DDRSMP = ?", "DDVALO = ?"]);
                valeurs.AddRange([l.Base, l.Resultat, l.ResultatMp * 100, l.Valeur]);   // DDRSMP = TNRSM2 × 100 (même zone, 3 décimales au lieu de 5)
            }
            if (!await ExecuterAsync(cnx, tx,
                    $"UPDATE {b}.D60002 SET {string.Join(", ", colonnes)} WHERE {CleDevisSql} AND RELMT = ? AND DDLIG = ?",
                    [.. valeurs, .. devis, l.Element, l.Ligne], ct))
                return false;
        }

        // 4 bis. Éléments dont la machine a changé : lignes D60002 supprimées puis réécrites (lot S3c-1)
        foreach (var re in ecriture.LignesReecrites)
            if (!await ReecrireLignesAsync(cnx, tx, devis, re, ct))
                return false;

        // 4 ter. Étapes process et rubriques (D60001P, D60001R) régénérées depuis les lignes D60002 (SaveEtape), lot S3c-2
        foreach (var el in ecriture.EtapesRegenerees)
            await SauverEtapesAsync(cnx, tx, devis, el, ct);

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

        // 6. Texte libre du devis (D50004) et des éléments (D60004), frais annexes (D50005, par version), lot S3c-3
        foreach (var t in ecriture.Textes)
            await EcrireTexteAsync(cnx, tx, devis, t, ct);
        // Recette du 27/11 : texte technique (D50002) : UPDATE, sinon WRITE (comme DEV100, DETXT inchangé ou à blanc)
        if (ecriture.TexteTechnique is { Count: 6 } tt)
        {
            object[] lignes = [.. tt.Select(l => (object)Zone(l, 40))];
            if (!await ExecuterAsync(cnx, tx, $"""
                    UPDATE {b}.D50002 SET DETXT1 = ?, DETXT2 = ?, DETXT3 = ?, DETXT4 = ?, DETXT5 = ?, DETXT6 = ? WHERE {CleDevisSql}
                    """, [.. lignes, .. devis], ct)
                && !await ExecuterAsync(cnx, tx, $"""
                    INSERT INTO {b}.D50002 (RSOC, RCOUT, RDEV, RVERS, RHYPO, DETXT1, DETXT2, DETXT3, DETXT4, DETXT5, DETXT6, DETXT)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ' ')
                    """, [.. devis, .. lignes], ct))
                return false;
        }
        if (ecriture.Frais is { } frais)
            await EcrireFraisAsync(cnx, tx, devis, frais, ct);
        // Lot S5d : coefficients prix (F14) et marges par poste (F17)
        if (ecriture.CoefficientsPrix is { } coefficients)
            await EcrireCoefficientsAsync(cnx, tx, devis, coefficients, ct);
        if (ecriture.Marges is { } marges)
            await EcrireMargesAsync(cnx, tx, devis, marges, ct);

        // 7. Éléments renumérotés de 1 à n (SPSOR), lot S3c-3
        if (ecriture.Numerotation.Count > 0)
            await RenumeroterAsync(cnx, tx, devis, ecriture.Numerotation, ct);
        return true;
    }

    // ---------- Éléments copiés, supprimés, renumérotés ; texte libre ; frais annexes (lot S3c-3) ----------

    // Tables d'un élément (clé : devis + RELMT)
    private static readonly string[] TablesElement = ["D60001", "D6001C", "D60003", "D60002", "D60004", "D60001P", "D60001R"];

    // Copie en base de l'élément enregistré Source sous le n° Element (INSERT … SELECT, toutes les colonnes)
    private async Task<bool> CopierElementAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, ElementCopie c, CancellationToken ct)
    {
        var b = Bib;
        if (c.Source == 0)
        {
            // Lot S5a : élément vierge : seule sa ligne D60001 (les lignes, étapes et textes sont écrits ensuite)
            // Lot S5b : outils (DDNOUT, DDNOU1, DDNOU2) d'un élément créé depuis un modèle : ligne D6001C
            var outils = c.Vierge.Where(x => x.Key.ToUpperInvariant() is "DDNOUT" or "DDNOU1" or "DDNOU2").ToList();
            var vierge = c.Vierge.Where(x => !outils.Contains(x)).ToList();
            var colonnes = vierge.Select(x => x.Key).ToList();
            var valeurs = vierge.Select(x => x.Value is string s ? Blanc(s) : x.Value).ToList();
            if (!await ExecuterAsync(cnx, tx,
                    $"INSERT INTO {b}.D60001 (RSOC, RCOUT, RDEV, RVERS, RHYPO, RELMT{string.Concat(colonnes.Select(x => ", " + x))}) VALUES (?, ?, ?, ?, ?, ?{string.Concat(colonnes.Select(_ => ", ?"))})",
                    [.. devis, c.Element, .. valeurs], ct))
                return false;
            if (outils.Count > 0)
                await ExecuterAsync(cnx, tx,
                    $"INSERT INTO {b}.D6001C (RSOC, RCOUT, RDEV, RVERS, RHYPO, RELMT{string.Concat(outils.Select(x => ", " + x.Key))}) VALUES (?, ?, ?, ?, ?, ?{string.Concat(outils.Select(_ => ", ?"))})",
                    [.. devis, c.Element, .. outils.Select(x => x.Value)], ct);
            return true;
        }
        foreach (var table in new[] { "D60001", "D6001C", "D60003", "D60002" })
        {
            var colonnes = new List<string>();
            await using (var cmd = Commande(cnx, tx, $"SELECT * FROM {b}.{table} WHERE 1 = 0"))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                for (var i = 0; i < rd.FieldCount; i++) colonnes.Add(rd.GetName(i).Trim().ToUpperInvariant());
            var liste = colonnes.Select(x => x == "RELMT" ? "CAST(? AS NUMERIC(2, 0))" : x);
            await using var ins = Commande(cnx, tx, $"""
                INSERT INTO {b}.{table} ({string.Join(", ", colonnes)})
                SELECT {string.Join(", ", liste)} FROM {b}.{table} WHERE {CleDevisSql} AND RELMT = ?
                """, [c.Element, .. devis, c.Source]);
            var n = await ins.ExecuteNonQueryAsync(ct);
            if (table == "D60001" && n != 1) return false;
        }
        return true;
    }

    private async Task<bool> SupprimerElementAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, int element, CancellationToken ct)
    {
        var b = Bib;
        foreach (var table in TablesElement)
        {
            await using var cmd = Commande(cnx, tx, $"DELETE FROM {b}.{table} WHERE {CleDevisSql} AND RELMT = ?", [.. devis, element]);
            var n = await cmd.ExecuteNonQueryAsync(ct);
            if (table == "D60001" && n != 1) return false;
        }
        return true;
    }

    // En deux temps (n° + 40, puis − 40) pour ne jamais heurter la clé ; pré-presse (31) et façonnage (32) non concernés
    private async Task RenumeroterAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis,
        IReadOnlyList<(int Ancien, int Nouveau)> numerotation, CancellationToken ct)
    {
        var b = Bib;
        foreach (var table in TablesElement)
        {
            foreach (var (ancien, nouveau) in numerotation)
            {
                await using var cmd = Commande(cnx, tx, $"UPDATE {b}.{table} SET RELMT = ? WHERE {CleDevisSql} AND RELMT = ?",
                    [nouveau + 40, .. devis, ancien]);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await using var fin = Commande(cnx, tx, $"UPDATE {b}.{table} SET RELMT = RELMT - 40 WHERE {CleDevisSql} AND RELMT BETWEEN 41 AND 70",
                [.. devis]);
            await fin.ExecuteNonQueryAsync(ct);
        }
    }

    // SPVAL42 (devis) ou sauvegarde du texte de l'élément (SPSOR) : suppression puis écriture des lignes
    private async Task EcrireTexteAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, EcritureTexte t, CancellationToken ct)
    {
        var b = Bib;
        var duDevis = t.Element == 0;
        var table = duDevis ? "D50004" : "D60004";
        var prefixe = duDevis ? "F14" : "F24";
        object[] cle = duDevis ? devis : [.. devis, t.Element];
        var colonnesCle = duDevis ? "RSOC, RCOUT, RDEV, RVERS, RHYPO" : "RSOC, RCOUT, RDEV, RVERS, RHYPO, RELMT";
        await using (var del = Commande(cnx, tx, $"DELETE FROM {b}.{table} WHERE {CleDevisSql}{(duDevis ? "" : " AND RELMT = ?")}", cle))
            await del.ExecuteNonQueryAsync(ct);
        var sql = $"INSERT INTO {b}.{table} ({colonnesCle}, {prefixe}LIG, {prefixe}TXT, {prefixe}DB) VALUES ({string.Join(", ", cle.Select(_ => "?"))}, ?, ?, ?)";
        foreach (var l in t.Lignes)
        {
            await using var ins = Commande(cnx, tx, sql, [.. cle, l.NumeroLigne, Texte(l.Texte, 74), l.Gras ? "O" : " "]);
            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    // Frais annexes (SPSOR) : lignes de la version supprimées puis réécrites, numérotées 1 à n
    private async Task EcrireFraisAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, IReadOnlyList<LigneFrais> frais,
        CancellationToken ct)
    {
        var b = Bib;
        object[] version = [devis[0], devis[1], devis[2], devis[3]];
        await using (var del = Commande(cnx, tx, $"DELETE FROM {b}.D50005 WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?", version))
            await del.ExecuteNonQueryAsync(ct);
        var n = 0;
        foreach (var f in frais.Where(x => !x.Vide))
        {
            await using var ins = Commande(cnx, tx, $"""
                INSERT INTO {b}.D50005 (RSOC, RCOUT, RDEV, RVERS, F15LIG, F15ART, F15DES, F15QTE, F15PRU, F15PMA, F15PVT)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """, [.. version, ++n, Zone(f.Article, 15), Zone(f.Designation, 40), f.Quantite, f.PrixUnitaire, f.Marge, f.PrixVente]);
            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    // Coefficients prix (SPSOR l. 18752) : mise à jour de la ligne D50009 de la version, écrite si elle n'existe pas
    private async Task EcrireCoefficientsAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, CoefficientsPrix c,
        CancellationToken ct)
    {
        var b = Bib;
        object[] version = [devis[0], devis[1], devis[2], devis[3]];
        object[] valeurs = [Zone(c.Base, 1), .. c.Coefs.Take(CoefficientsPrix.Nombre).Cast<object>()];
        int n;
        await using (var upd = Commande(cnx, tx, $"""
            UPDATE {b}.D50009 SET DPBASE = ?, DPCOE1 = ?, DPCOE2 = ?, DPCOE3 = ?, DPCOE4 = ?, DPCOE5 = ?, DPCOE6 = ?, DPCOE7 = ?,
                   DPCOE8 = ?, DPCOE9 = ?, DPCO10 = ?
            WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?
            """, [.. valeurs, .. version]))
            n = await upd.ExecuteNonQueryAsync(ct);
        if (n > 0) return;
        await using var ins = Commande(cnx, tx, $"""
            INSERT INTO {b}.D50009 (RSOC, RCOUT, RDEV, RVERS, DPBASE, DPCOE1, DPCOE2, DPCOE3, DPCOE4, DPCOE5, DPCOE6, DPCOE7, DPCOE8,
                                    DPCOE9, DPCO10)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """, [.. version, .. valeurs]);
        await ins.ExecuteNonQueryAsync(ct);
    }

    // Marges par poste (SPSOR l. 18520) : lignes D50003 du devis supprimées puis une ligne par poste (DCCOF2 à zéro)
    private async Task EcrireMargesAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, IReadOnlyDictionary<string, decimal> marges,
        CancellationToken ct)
    {
        var b = Bib;
        await using (var del = Commande(cnx, tx, $"DELETE FROM {b}.D50003 WHERE {CleDevisSql}", devis))
            await del.ExecuteNonQueryAsync(ct);
        foreach (var (poste, coef) in marges.Where(x => x.Key.Trim() != ""))
        {
            await using var ins = Commande(cnx, tx,
                $"INSERT INTO {b}.D50003 (RSOC, RCOUT, RDEV, RVERS, RHYPO, DCREF, DCCOF1, DCCOF2) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
                [.. devis, Zone(poste, 4), coef, 0m]);
            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    // Ligne de texte : blancs de tête gardés (mise en page), tronquée à la longueur de la colonne
    private static string Texte(string v, int longueur)
    {
        var t = (v ?? "").TrimEnd();
        if (t.Length > longueur) t = t[..longueur];
        return t == "" ? " " : t;
    }

    // Réécriture des lignes D60002 d'un élément (SPSOR de DEV100 : suppression puis écriture du tableau de l'élément).
    // Ligne gardée : toutes ses colonnes d'origine, avec les boîtes, réponses, taux et résultats du calcul ; ligne recréée
    // (détail de la nouvelle machine) : colonnes du détail, ordre de process et gâche de l'étape repris d'une ligne
    // d'origine de la même rubrique, décompositions à zéro (comme DSFAB remis à blanc). false si l'élément n'a pas de ligne.
    private async Task<bool> ReecrireLignesAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, ReecritureLignes re,
        CancellationToken ct)
    {
        var b = Bib;
        var colonnes = new List<(string Nom, bool Texte)>();
        var anciennes = new List<Dictionary<string, object?>>();
        await using (var cmd = Commande(cnx, tx, $"SELECT * FROM {b}.D60002 WHERE {CleDevisSql} AND RELMT = ? ORDER BY DDLIG", [.. devis, re.Element]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            for (var i = 0; i < rd.FieldCount; i++) colonnes.Add((rd.GetName(i).Trim().ToUpperInvariant(), rd.GetFieldType(i) == typeof(string)));
            while (await rd.ReadAsync(ct))
            {
                var ligne = new Dictionary<string, object?>(StringComparer.Ordinal);
                for (var i = 0; i < rd.FieldCount; i++) ligne[colonnes[i].Nom] = rd.IsDBNull(i) ? null : rd.GetValue(i);
                anciennes.Add(ligne);
            }
        }
        // Lot S3c-2 : un élément sans ligne (pré-presse ou façonnage vide) peut recevoir ses premières rubriques
        var parNumero = anciennes.ToDictionary(x => Convert.ToInt32(x["DDLIG"], CultureInfo.InvariantCulture));

        await using (var cmd = Commande(cnx, tx, $"DELETE FROM {b}.D60002 WHERE {CleDevisSql} AND RELMT = ?", [.. devis, re.Element]))
            if (await cmd.ExecuteNonQueryAsync(ct) != anciennes.Count) return false;

        var sql = $"INSERT INTO {b}.D60002 ({string.Join(", ", colonnes.Select(c => c.Nom))}) VALUES ({string.Join(", ", colonnes.Select(_ => "?"))})";
        // Lot S3c-2 : ordre de process DDORDP renuméroté comme SPSOR (de 10 en 10 à chaque changement de rubrique, 0 pour
        // l'impression et les lignes hors rubrique)
        var ordreProcess = 0;
        var rubriquePrecedente = 0;
        foreach (var l in re.Lignes)
        {
            Dictionary<string, object?> v;
            if (l.Ancienne > 0 && parNumero.TryGetValue(l.Ancienne, out var origine))
                v = new Dictionary<string, object?>(origine, StringComparer.Ordinal);
            else
            {
                v = colonnes.ToDictionary(c => c.Nom, c => c.Texte ? (object?)" " : 0m, StringComparer.Ordinal);
                // Clé du devis et de l'élément
                var cles = new[] { "RSOC", "RCOUT", "RDEV", "RVERS", "RHYPO" };
                for (var k = 0; k < cles.Length; k++) v[cles[k]] = devis[k];
                v["RELMT"] = re.Element;
                // Étape (ordre de process) et gâche de l'étape : d'une ligne d'origine de la même rubrique
                var modele = anciennes.FirstOrDefault(x => Convert.ToInt32(x["DDRUBF"], CultureInfo.InvariantCulture) == l.Rubrique
                                                            && Convert.ToString(x["DDAP"], CultureInfo.InvariantCulture)?.Trim() == l.Ap);
                if (modele is not null)
                    foreach (var c in new[] { "DDORDP", "DDPGAV", "DDNSEQ", "DDPERF", "DDPERV" }) v[c] = modele[c];
                v["DDTYPL"] = Zone(l.Type, 1);
                v["DDREF"] = Zone(l.Reference, 6);
                v["DDREGL"] = Zone(l.Regle, 2);
                v["DDCOMF"] = Zone(l.Commentaire, 10);
                v["DDAP"] = Zone(l.Ap, 1);
                v["DDPXFP"] = l.PrixBase;
                v["DDTYPX"] = Zone(l.TypePrix, 1);
                v["DDPXF"] = l.PrixProportionnel;
                v["DDQP"] = l.QuantiteProportionnelle;
                v["DDLBRF"] = Zone(l.Libelle, 30);
                v["DDSEQ"] = l.Sequence;
                v["DDCOEF"] = l.Coefficient;
                v["DDATEL"] = Zone(l.Atelier, 1);
                v["DDMDIF"] = " ";
                v["DDRULI"] = l.RubriqueLigne;
                v["DDRUBF"] = l.Rubrique;
                v["DDTREP"] = l.TypeReponses.Trim() == "" ? " " : l.TypeReponses;
                if (l.SequenceGache is { } sg) v["DDNSEQ"] = sg;
                if (l.GacheProgressive is { } gp) v["DDPGAV"] = gp;
            }
            v["DDLIG"] = l.Ligne;
            if (l.Ancienne > 0 && l.PrixModifies)
            {
                // Recette du 18/11 : prix et libellé modifiés par double clic (matière / sous-traitance)
                v["DDPXFP"] = l.PrixBase;
                v["DDPXF"] = l.PrixProportionnel;
                v["DDQP"] = l.QuantiteProportionnelle;
                v["DDLBRF"] = Zone(l.Libelle, 30);
            }
            if (l.Commentaire is { } commentaire) v["DDCOMF"] = Zone(commentaire, 10);   // recette du 13/11 : commentaire saisi (null : inchangé)
            if (l.Rubrique != rubriquePrecedente && l.Rubrique > 0)
            {
                rubriquePrecedente = l.Rubrique;
                ordreProcess += 10;
            }
            v["DDORDP"] = l.Rubrique > 0 && l.Ap != "I" ? ordreProcess : 0;
            if (l.Forcee) v["DDMDIF"] = "*";   // recette du 26/11 : ligne modifiée à la main (TNMDIF de DEV100)
            v["DDNBR"] = l.Nombre;
            v["DDTPS"] = l.Temps;
            v["DDCADH"] = l.Cadence;
            v["DDQTED"] = l.Quantite;
            v["DDDIV"] = l.Diviseur;
            if (l.Reponses is { } rp)
            {
                v["DDRES1"] = rp[0]; v["DDRES2"] = rp[1]; v["DDRES3"] = rp[2]; v["DDRES4"] = rp[3]; v["DDRES5"] = rp[4];
            }
            if (l.TauxMachine is not null)
            {
                v["DDPRMA"] = l.TauxMachine;
                v["DDPRMO"] = l.TauxMainOeuvre;
            }
            if (l.Resultat is not null)
            {
                v["DDBASE"] = l.Base;
                v["DDRSQT"] = l.Resultat;
                v["DDRSMP"] = l.ResultatMp * 100;   // DDRSMP = TNRSM2 × 100 (même zone, 3 décimales au lieu de 5)
                v["DDVALO"] = l.Valeur;
            }
            if (!await ExecuterAsync(cnx, tx, sql, [.. colonnes.Select(c => v.GetValueOrDefault(c.Nom))], ct)) return false;
        }
        return true;
    }

    private static string Blanc(string v) => v.Trim() == "" ? " " : v.Trim();

    // SaveEtape de DEV100 : étapes process (D60001P) et rubriques avec réponses (D60001R) de l'élément supprimées puis
    // recréées depuis ses lignes D60002 (rubriques dont l'opération process TROPEP est renseignée)
    private async Task SauverEtapesAsync(OdbcConnection cnx, OdbcTransaction? tx, object[] devis, int element, CancellationToken ct)
    {
        var b = Bib;
        const string cle = "a.RSOC = ? AND a.RCOUT = ? AND a.RDEV = ? AND a.RVERS = ? AND a.RHYPO = ? AND a.RELMT = ?";
        foreach (var sql in new[]
                 {
                     $"DELETE FROM {b}.D60001P a WHERE {cle}",
                     $"DELETE FROM {b}.D60001R a WHERE {cle}",
                     $"""
                     INSERT INTO {b}.D60001P (RSOC, RCOUT, RDEV, RVERS, RHYPO, RELMT, DPORD, DPOPEP, DPCOM, DPMACP)
                     SELECT DISTINCT a.RSOC, a.RCOUT, a.RDEV, a.RVERS, a.RHYPO, a.RELMT, a.DDORDP, b.TROPEP, ' ', ' '
                     FROM {b}.D60002 a JOIN {b}.E300F b ON a.RSOC = b.RSOC AND a.DDRUBF = b.RRUB
                     WHERE {cle} AND b.TROPEP <> ' ' AND a.DDRUBF > 0
                     """,
                     $"""
                     INSERT INTO {b}.D60001R (RSOC, RCOUT, RDEV, RVERS, RHYPO, RELMT, DPORD, DDRUBF, DDRES1, DDRES2, DDRES3, DDRES4, DDRES5)
                     SELECT DISTINCT a.RSOC, a.RCOUT, a.RDEV, a.RVERS, a.RHYPO, a.RELMT, a.DDORDP, a.DDRUBF,
                            a.DDRES1, a.DDRES2, a.DDRES3, a.DDRES4, a.DDRES5
                     FROM {b}.D60002 a JOIN {b}.E300F b ON a.RSOC = b.RSOC AND a.DDRUBF = b.RRUB
                     WHERE {cle} AND b.TROPEP <> ' ' AND a.DDRUBF > 0
                     """,
                 })
        {
            await using var cmd = Commande(cnx, tx, sql, [.. devis, element]);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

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
        await cnx.OuvrirAsync(ct);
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
