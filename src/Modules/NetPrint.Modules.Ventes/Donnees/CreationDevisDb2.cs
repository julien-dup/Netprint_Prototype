using System.Globalization;
using System.Collections.Concurrent;
using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetPrint.Socle.Donnees;
using CleDevis = NetPrint.Modules.Ventes.Contrats.CleDevis;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Nouvelle version et copie d'un devis (lot S4b), d'après DEV100 (SPCHVE, SPCHCO / FCHCO, SPSOR).
//
// Création à l'ENREGISTREMENT de la saisie, comme DEV100 (n° provisoire pendant la saisie, écriture dans SPSOR) : la
// recopie, puis l'écriture des valeurs saisies (EnregistrementDevisDb2.AppliquerAsync), dans la même transaction, si le
// devis source n'a pas changé depuis l'ouverture (empreinte). Abandon de la saisie = rien n'est créé.
//
// DEV100 recharge le devis en mémoire puis le réécrit sous la nouvelle clé. Ici, les lignes de chaque table sont
// recopiées par INSERT … SELECT, la liste des colonnes étant lue dans QSYS2.SYSCOLUMNS : aucune colonne n'est perdue,
// même celles que le prototype ne charge pas. Seule l'hypothèse ouverte est recopiée, et devient l'hypothèse 1 ;
// une table sans RHYPO (niveau version) est recopiée pour toute la version.
//
// Nouvelle version (SPCHVE) : n° de version = dernière version + 1 (9 au plus) ; refusée si le devis est en commande
//   (DETAG = '*', DEV100 sauf forçage) ; remis à zéro : DETAG, date du devis (aujourd'hui), PV remis (DEPVR, DEPVRM),
//   date de prix (DEDTPA / M / J) ; DEPROF = profil (création).
// Copie vers le même client ou prospect (SPCHCO, décision de Julien) : n° pris dans AA00082 (table 'ND', 'DT' pour un
//   devis type, comme getnum de AXISRV), version 0, hypothèse 1 ; en plus des remises à zéro de la version, FCHCO
//   efface les honoraires (DENMHO, DETXHO, DEMTHO) et le dossier (DEDOSP, DECLEP). Livraisons (D50001) non recopiées
//   (DEV100 les reconstruit) : ce sont celles saisies dans l'onglet Livraison (lot S3b-1b). Prospect : AX00F.DNBDEV + 1.
//   Lot S5i : destination (même tiers, autre client, prospect, devis type) : RCOUT de toutes les tables, RGEN / RCLI /
//   RPROSP et monnaie (CMON, sinon SMON) de D5000F ; représentant, interlocuteur, conditions de livraison et taux du
//   pied viennent de la saisie (fiche du destinataire, type de produit).
// Non recopiés (rattachés au n° de devis, pas à la version) : échec D50006, documents D50008, tags D50010.
// Nouvelle hypothèse (SPCHHY, lot S3b-3) : même version, n° = dernière hypothèse + 1, refusée si l'hypothèse 9 existe ou si le
//   devis est en commande ; mêmes remises à zéro que la nouvelle version ; seules les tables avec RHYPO sont recopiées
//   (D50005 et D50009, de niveau version, existent déjà).
//
// Transaction si toutes les tables sont journalisées ; sinon, en cas d'échec, les lignes déjà écrites sous la
// nouvelle clé sont supprimées (la clé vient d'être réservée par l'insertion dans D5000F, faite en premier).
// =====================================================================
// Renouvellement (SPRNVL, lot S5b) : nouveau n° (AA00082), version 0, hypothèse 1, comme la copie ; livraisons recopiées
//   comme une nouvelle version (SPRNVL ne les efface pas) ; remises à zéro de la version, plus : dossier, clé et modèle
//   précédents (DEDOSP, DECLEP, DEMODP) = le dossier de commande du devis renouvelé (AB001) ; monnaie (E1MON à blanc,
//   reprise par l'écran 0) : celle du client (CMON), sinon de la société (SMON). Les honoraires sont gardés. Le
//   représentant, sa commission et le fabricant viennent de la fiche du client (saisie, EnteteDevis.DefautsCopie).
internal enum TypeCreation { Version, Hypothese, Copie, Renouvellement }

// Dossier de commande d'un devis (AB001 : RDOSS, CCDCLE, CCMODL), pour le renouvellement
internal sealed record DossierCommande(int Dossier, string Cle, int Modele);

internal sealed class CreationDevisDb2(IConfiguration config, EnregistrementDevisDb2 enregistrement, ILogger<CreationDevisDb2> journal)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // D5000F en premier : son insertion réserve la nouvelle clé (clé unique)
    private static readonly string[] Tables =
        ["D5000F", "D50002", "D50003", "D50004", "D50005", "D50007", "D50009",
         "D60001", "D60001P", "D60001R", "D6001C", "D60003", "D60002", "D60004", "D50001"];

    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> colonnes = new();
    private static readonly ConcurrentDictionary<string, string> types = new();     // « BIB.TABLE.COLONNE » → type SQL
    private static bool? journalisees;

    // Version qui sera créée (dernière + 1), affichée pendant la saisie ; null si les 9 versions existent
    public async Task<int?> ProchaineVersionAsync(int societe, CleDevis source, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        var version = await DerniereVersionAsync(cnx, societe, source) + 1;
        return version > 9 ? null : version;
    }

    // Hypothèse qui sera créée (dernière + 1) dans la version du devis source ; null si l'hypothèse 9 existe (SPCHHY)
    public async Task<int?> ProchaineHypotheseAsync(int societe, CleDevis source, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        var hypothese = await DerniereHypotheseAsync(cnx, societe, source) + 1;
        return hypothese > 9 ? null : hypothese;
    }

    private async Task<int> DerniereHypotheseAsync(OdbcConnection cnx, int societe, CleDevis source)
    {
        var max = await ScalaireAsync(cnx, null,
            $"SELECT MAX(RHYPO) FROM {Bib}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?",
            societe, source.TypeCout, source.Numero, source.Version);
        return max is null or DBNull ? 0 : Convert.ToInt32(max);
    }

    private async Task<int> DerniereVersionAsync(OdbcConnection cnx, int societe, CleDevis source)
    {
        var max = await ScalaireAsync(cnx, null,
            $"SELECT MAX(RVERS) FROM {Bib}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ?", societe, source.TypeCout, source.Numero);
        return max is null or DBNull ? 0 : Convert.ToInt32(max);
    }

    // Lot S5b : dossier de commande du devis (le plus récent s'il y en a plusieurs) ; null s'il n'est pas passé en commande
    public async Task<DossierCommande?> DossierAsync(int societe, CleDevis cle, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, null, $"""
            SELECT RDOSS, CCDCLE, CCMODL FROM {Bib}.AB001
            WHERE RSOC = ? AND CCDEV = ? AND CCVERS = ? AND CCHYP = ?
            ORDER BY RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, societe, cle.Numero, cle.Version, cle.Hypothese);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? new DossierCommande(rd.Entier(0), rd.Texte(1).Trim(), rd.Entier(2)) : null;
    }

    // Création à l'ENREGISTREMENT de la saisie (comme DEV100 : n° provisoire pendant la saisie, écriture dans SPSOR) :
    // recopie du devis source sous la nouvelle clé, puis écriture des valeurs saisies, dans la même transaction.
    // Le devis source doit être inchangé depuis l'ouverture (empreinte). La clé créée est renvoyée si tout est écrit.
    public async Task<(CleDevis? Cle, IssueEnregistrement Issue)> CreerAsync(int societe, CleDevis source, TypeCreation type,
        string profil, int prospect, string empreinteSource, EcritureDevis ecriture, CancellationToken ct = default,
        DossierCommande? dossier = null, Moteur.DestinationCopie? destination = null)
    {
        await using var cnx = await OuvrirAsync(ct);
        var copie = type == TypeCreation.Copie;
        var hypothese = type == TypeCreation.Hypothese;
        var renouvellement = type == TypeCreation.Renouvellement;
        Dictionary<string, object?>? autresRemises = null;
        if (renouvellement)
        {
            if (dossier is null) throw new InvalidOperationException($"Le devis {source.Libelle} n'est pas passé en commande : pas de renouvellement.");
            autresRemises = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DEDOSP"] = dossier.Dossier, ["DECLEP"] = dossier.Cle == "" ? " " : dossier.Cle, ["DEMODP"] = dossier.Modele,
                ["DEMON"] = await MonnaieAsync(cnx, societe, source),
            };
        }
        // Lot S5i : copie vers une destination : clés du tiers (RCOUT de toutes les tables, RGEN, RCLI, RPROSP de D5000F) et
        // monnaie (E1MON à blanc puis écran 0 : CMON du client, sinon SMON)
        var typeCout = source.TypeCout;
        if (copie && destination?.Normalisee() is { } dc)
        {
            typeCout = dc.TypeCout;
            autresRemises = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["RGEN"] = dc.General, ["RCLI"] = dc.Client, ["RPROSP"] = dc.Prospect,
                ["DEMON"] = await MonnaieTiersAsync(cnx, societe, dc.General, dc.Client),
            };
        }
        CleDevis cible;
        if (copie || renouvellement)
            cible = new CleDevis(await NumeroSuivantAsync(cnx, societe, typeCout, ct), 0, 1, typeCout);
        else if (hypothese)
        {
            var n = await DerniereHypotheseAsync(cnx, societe, source) + 1;
            if (n > 9) throw new InvalidOperationException("Les 9 hypothèses de cette version existent déjà.");
            cible = new CleDevis(source.Numero, source.Version, n, source.TypeCout);
        }
        else
        {
            var version = await DerniereVersionAsync(cnx, societe, source) + 1;
            if (version > 9) throw new InvalidOperationException("Les 9 versions de ce devis existent déjà.");
            cible = new CleDevis(source.Numero, version, 1, source.TypeCout);
        }
        var issue = await CopierAsync(cnx, societe, source, cible, profil, copie, hypothese, empreinteSource, ecriture, ct, autresRemises);
        if (issue != IssueEnregistrement.Enregistre) return (null, issue);
        if ((copie || renouvellement) && prospect != 0) await CompterDevisProspectAsync(cnx, societe, prospect, ct);
        return (cible, issue);
    }

    // Compteur de devis du prospect (AX00F.DNBDEV), après la validation du devis : une erreur ici (enregistrement AX00F
    // tenu par un autre poste…) ne doit pas faire croire que le devis n'est pas créé, ni pousser à le recréer.
    // Le compteur reste alors en retard d'une unité ; l'erreur est gardée dans les journaux techniques.
    private async Task CompterDevisProspectAsync(OdbcConnection cnx, int societe, int prospect, CancellationToken ct)
    {
        try
        {
            await ExecuterAsync(cnx, null, $"UPDATE {Bib}.AX00F SET DNBDEV = DNBDEV + 1 WHERE RSOC = ? AND RPROSP = ?", ct, societe, prospect);
        }
        catch (OdbcException ex)
        {
            journal.LogWarning(ex, "Devis créé, mais compteur de devis AX00F.DNBDEV du prospect {Prospect} (société {Societe}) non incrémenté",
                prospect, societe);
        }
    }

    // Lot S5a : nouveau devis (SPCRED, puis SPSOR) : n° de AA00082 (version 0, hypothèse 1), D5000F avec les valeurs de
    // l'écran 0 et par défaut (colonnes absentes : blanc ou zéro), D50002 (texte technique vide), D50009 (coefficients
    // DEV042 de la catégorie, sinon « ** »), puis les valeurs saisies et le calcul (AppliquerAsync, éléments vierges
    // compris), dans une transaction si les tables sont journalisées. Prospect : AX00F.DNBDEV + 1.
    public async Task<(CleDevis? Cle, IssueEnregistrement Issue)> CreerNouveauAsync(int societe, string typeCout,
        IReadOnlyDictionary<string, object> entete, int prospect, EcritureDevis ecriture, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        var b = Bib;
        var cible = new CleDevis(await NumeroSuivantAsync(cnx, societe, typeCout, ct), 0, 1, typeCout);
        var valeurs = new Dictionary<string, object>(entete, StringComparer.OrdinalIgnoreCase)
        {
            ["RSOC"] = societe, ["RCOUT"] = typeCout, ["RDEV"] = cible.Numero, ["RVERS"] = 0, ["RHYPO"] = 1,
        };
        var categorie = Convert.ToString(entete.GetValueOrDefault("DECAT"))?.Trim() is { Length: > 0 } c ? c : " ";
        foreach (var t in Tables) await ColonnesAsync(cnx, t, ct);      // avant la transaction (commande hors transaction refusée)
        var transaction = journalisees ?? await TablesJournaliseesAsync(cnx, ct);
        using var tx = transaction ? cnx.BeginTransaction(IsolationLevel.ReadCommitted) : null;
        var cleReservee = false;
        try
        {
            await ExecuterAsync(cnx, tx,
                $"INSERT INTO {b}.D5000F ({string.Join(", ", valeurs.Keys)}) VALUES ({string.Join(", ", valeurs.Keys.Select(_ => "?"))})",
                ct, [.. valeurs.Values.Select(v => v is string s && s == "" ? " " : v)]);
            cleReservee = true;
            await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.D50002 (RSOC, RCOUT, RDEV, RVERS, RHYPO) VALUES (?, ?, ?, ?, ?)", ct,
                societe, typeCout, cible.Numero, 0, 1);
            // Recette du 01/12 (devis 35539, société 8, SQL0803) : le nombre de lignes rendu par l'INSERT … SELECT n'est pas
            // fiable (0 alors que la ligne était écrite) : la catégorie « ** » puis la ligne à zéro étaient insérées en double.
            // On regarde donc si D50009 existe avant chaque essai, et on ne prend qu'une ligne de DEV042.
            async Task<bool> CoefficientsEcrits() => Convert.ToInt32(await ScalaireAsync(cnx, tx,
                $"SELECT COUNT(*) FROM {b}.D50009 WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = 0",
                societe, typeCout, cible.Numero), CultureInfo.InvariantCulture) > 0;
            foreach (var cat in new[] { categorie, "**" })
            {
                if (await CoefficientsEcrits()) break;
                try
                {
                    await ExecuterAsync(cnx, tx, $"""
                        INSERT INTO {b}.D50009 (RSOC, RCOUT, RDEV, RVERS, DPBASE, DPCOE1, DPCOE2, DPCOE3, DPCOE4, DPCOE5, DPCOE6,
                                                DPCOE7, DPCOE8, DPCOE9, DPCO10)
                        SELECT RSOC, {Marqueur("D50009", "RCOUT")}, {Marqueur("D50009", "RDEV")}, {Marqueur("D50009", "RVERS")}, CMBASE,
                               CMCOE1, CMCOE2, CMCOE3, CMCOE4, CMCOE5, CMCOE6, CMCOE7, CMCOE8, CMCOE9, CMCO10
                        FROM {b}.DEV042 WHERE RSOC = ? AND RCAT = ?
                        FETCH FIRST 1 ROW ONLY
                        """, ct, typeCout, cible.Numero, 0, societe, cat);
                }
                catch (OdbcException) { /* DEV042 absente : coefficients à zéro, comme une catégorie sans ligne */ }
            }
            if (!await CoefficientsEcrits())
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.D50009 (RSOC, RCOUT, RDEV, RVERS) VALUES (?, ?, ?, ?)", ct,
                    societe, typeCout, cible.Numero, 0);
            // Valeurs saisies et résultats du calcul, éléments vierges créés (D60001), lignes, livraisons, textes
            if (!await enregistrement.AppliquerAsync(cnx, tx, societe, cible, ecriture, ct))
                throw new InvalidOperationException("Une ligne du nouveau devis est introuvable : rien n'a été créé.");
            tx?.Commit();
        }
        catch
        {
            if (tx is not null) tx.Rollback();
            else if (cleReservee) await SupprimerAsync(cnx, societe, cible, false);
            throw;
        }
        if (prospect != 0) await CompterDevisProspectAsync(cnx, societe, prospect, ct);
        return (cible, IssueEnregistrement.Enregistre);
    }

    // Recette du 13/11 : n° provisoire affiché pendant la saisie d'un nouveau devis : le n° que la création prendrait
    // maintenant (TNUM + 1 de AA00082, n° déjà présents dans D5000F sautés), lu SANS le réserver : un autre poste peut le prendre.
    public async Task<int?> NumeroProvisoireAsync(int societe, string typeCout, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        // Une seule requête : premier n° libre parmi TNUM + 1 … TNUM + EssaisNumero (même plage que NumeroSuivantAsync)
        var n = await ScalaireAsync(cnx, null, $"""
            WITH N (X, FIN) AS (
                SELECT TNUM + 1, TNUM + {EssaisNumero} FROM {Bib}.AA00082 WHERE RSOC = ? AND RTABLE = ? AND RARG = ' '
                UNION ALL SELECT X + 1, FIN FROM N WHERE X < FIN)
            SELECT MIN(X) FROM N
            WHERE NOT EXISTS (SELECT 1 FROM {Bib}.D5000F D WHERE D.RSOC = ? AND D.RCOUT = ? AND D.RDEV = N.X)
            """, societe, TableNumerotation(typeCout), societe, typeCout);
        return n is null or DBNull ? null : Convert.ToInt32(n);
    }

    private const int EssaisNumero = 50;
    private static string TableNumerotation(string typeCout) => typeCout == "T" ? "DT" : "ND";

    // n° suivant de AA00082 (comme getnum « D » : TNUM + 1), réservé par mise à jour conditionnelle (pas de transaction
    // nécessaire) ; un n° déjà présent dans D5000F est sauté.
    private async Task<int> NumeroSuivantAsync(OdbcConnection cnx, int societe, string typeCout, CancellationToken ct)
    {
        var table = TableNumerotation(typeCout);
        for (var essai = 0; essai < EssaisNumero; essai++)
        {
            var actuel = await ScalaireAsync(cnx, null,
                $"SELECT TNUM FROM {Bib}.AA00082 WHERE RSOC = ? AND RTABLE = ? AND RARG = ' '", societe, table)
                ?? throw new InvalidOperationException($"Numérotation des devis (AA00082, table {table}) absente pour la société {societe}.");
            var n = Convert.ToInt32(actuel);
            if (await ExecuterAsync(cnx, null,
                    $"UPDATE {Bib}.AA00082 SET TNUM = ? WHERE RSOC = ? AND RTABLE = ? AND RARG = ' ' AND TNUM = ?", ct,
                    n + 1, societe, table, n) != 1)
                continue;                               // pris par un autre poste entre-temps
            var existe = await ScalaireAsync(cnx, null,
                $"SELECT 1 FROM {Bib}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? FETCH FIRST 1 ROW ONLY", societe, typeCout, n + 1);
            if (existe is null) return n + 1;
        }
        throw new InvalidOperationException("Impossible d'obtenir un n° de devis libre.");
    }

    // Lot S5i : monnaie d'une copie : CMON du client (même à blanc), sinon (prospect, devis type) SMON de la société
    private async Task<string> MonnaieTiersAsync(OdbcConnection cnx, int societe, int general, int client)
    {
        object? monnaie = null;
        if (client != 0)
            monnaie = await ScalaireAsync(cnx, null, $"SELECT CMON FROM {Bib}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", societe, general, client);
        if (monnaie is null or DBNull)
            monnaie = await ScalaireAsync(cnx, null, $"SELECT SMON FROM {Bib}.AA0007 WHERE RSOC = ?", societe);
        var m = Convert.ToString(monnaie)?.Trim() ?? "";
        return m == "" ? " " : m;
    }

    // Lot S5b : monnaie du renouvellement (écran 0 de DEV100, E1MON à blanc) : client → CMON, sinon SMON de la société
    private async Task<string> MonnaieAsync(OdbcConnection cnx, int societe, CleDevis source)
    {
        object? monnaie = null;
        await using (var cmd = Commande(cnx, null, $"""
                         SELECT c.CMON FROM {Bib}.D5000F d JOIN {Bib}.AA0003 c ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
                         WHERE d.RSOC = ? AND d.RCOUT = ? AND d.RDEV = ? AND d.RVERS = ? AND d.RHYPO = ? AND d.RCLI <> 0
                         """, societe, source.TypeCout, source.Numero, source.Version, source.Hypothese))
            monnaie = await cmd.ExecuteScalarAsync();
        if (monnaie is null or DBNull)
            monnaie = await ScalaireAsync(cnx, null, $"SELECT SMON FROM {Bib}.AA0007 WHERE RSOC = ?", societe);
        var m = Convert.ToString(monnaie)?.Trim() ?? "";
        return m == "" ? " " : m;
    }

    private async Task<IssueEnregistrement> CopierAsync(OdbcConnection cnx, int societe, CleDevis source, CleDevis cible,
        string profil, bool copie, bool hypothese, string empreinteSource, EcritureDevis ecriture, CancellationToken ct,
        IReadOnlyDictionary<string, object?>? autresRemises = null)
    {
        var b = Bib;
        if (await ScalaireAsync(cnx, null,
                $"SELECT 1 FROM {b}.D5000F WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?",
                societe, cible.TypeCout, cible.Numero, cible.Version, cible.Hypothese) is not null)
            throw new InvalidOperationException($"Le devis {cible.Libelle} existe déjà.");

        var aujourdhui = DateTime.Today;
        var remises = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DETAG"] = " ", ["DEDATA"] = aujourdhui.Year, ["DEDATM"] = aujourdhui.Month, ["DEDATJ"] = aujourdhui.Day,
            ["DEPVR"] = 0m, ["DEPVRM"] = 0m, ["DEDTPA"] = 0, ["DEDTPM"] = 0, ["DEDTPJ"] = 0,
            ["DEPROF"] = profil.Trim().ToUpperInvariant(),
        };
        if (copie)
        {
            remises["DENMHO"] = " "; remises["DETXHO"] = 0m; remises["DEMTHO"] = 0m;
            remises["DEDOSP"] = 0; remises["DECLEP"] = " ";
        }
        if (autresRemises is not null)
            foreach (var (colonne, valeur) in autresRemises) remises[colonne] = valeur;

        // Colonnes lues AVANT la transaction : une commande sans transaction est refusée par ODBC une fois celle-ci ouverte
        var colonnesTables = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var t in Tables) colonnesTables[t] = await ColonnesAsync(cnx, t, ct);

        var transaction = journalisees ?? await TablesJournaliseesAsync(cnx, ct);
        using var tx = transaction ? cnx.BeginTransaction(IsolationLevel.ReadCommitted) : null;
        var cleReservee = false;
        try
        {
            // Devis source inchangé depuis l'ouverture de la saisie (rien n'est encore écrit)
            if (await enregistrement.EmpreinteAsync(cnx, tx, societe, source, ct) != empreinteSource)
            {
                tx?.Rollback();
                return IssueEnregistrement.ModifieAilleurs;
            }

            foreach (var table in Tables)
            {
                var cols = colonnesTables[table];
                if (table == "D50001")
                {
                    // Livraisons : celles de la saisie (lots S3b-1) ; nouvelle version : recopie des lignes gardées (colonnes
                    // de décomposition comprises), zones saisies et port remplacés ; copie : lignes saisies seulement
                    await CopierLivraisonsAsync(cnx, tx, societe, source, cible, cols, ecriture, copie, ct);
                    continue;
                }
                if (!cols.Contains("RVERS")) continue;
                var parHypothese = cols.Contains("RHYPO");
                if (hypothese && !parHypothese) continue;      // table de la version : déjà présente
                var valeurs = new List<object?>();
                var select = string.Join(", ", cols.Select(c =>
                {
                    switch (c)
                    {
                        case "RCOUT": valeurs.Add(cible.TypeCout); return Marqueur(table, c);      // lot S5i
                        case "RDEV": valeurs.Add(cible.Numero); return Marqueur(table, c);
                        case "RVERS": valeurs.Add(cible.Version); return Marqueur(table, c);
                        case "RHYPO": valeurs.Add(cible.Hypothese); return Marqueur(table, c);
                    }
                    if (table == "D5000F" && remises.TryGetValue(c, out var v)) { valeurs.Add(v); return Marqueur(table, c); }
                    return c;
                }));
                valeurs.AddRange([societe, source.TypeCout, source.Numero, source.Version]);
                if (parHypothese) valeurs.Add(source.Hypothese);
                var n = await ExecuterAsync(cnx, tx, $"""
                    INSERT INTO {b}.{table} ({string.Join(", ", cols)})
                    SELECT {select} FROM {b}.{table}
                    WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?{(parHypothese ? " AND RHYPO = ?" : "")}
                    """, ct, [.. valeurs]);
                if (table == "D5000F")
                {
                    if (n != 1) throw new InvalidOperationException($"Le devis {source.Libelle} est introuvable.");
                    cleReservee = true;
                }
            }
            // Valeurs saisies et résultats du calcul, sur la nouvelle clé
            if (!await enregistrement.AppliquerAsync(cnx, tx, societe, cible, ecriture, ct, livraisonsParRrn: false))
                throw new InvalidOperationException("Une ligne recopiée est introuvable : rien n'a été créé.");

            tx?.Commit();
            return IssueEnregistrement.Enregistre;
        }
        catch
        {
            if (tx is not null) tx.Rollback();
            else if (cleReservee) await SupprimerAsync(cnx, societe, cible, hypothese);
            throw;
        }
    }

    // Livraisons D50001 d'une nouvelle version ou d'une copie (lots S3b-1)
    private async Task CopierLivraisonsAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, CleDevis source, CleDevis cible,
        IReadOnlyList<string> cols, EcritureDevis ecriture, bool copie, CancellationToken ct)
    {
        var b = Bib;
        object?[] cleSource = [societe, source.TypeCout, source.Numero, source.Version, source.Hypothese];
        var livraisons = ecriture.Livraisons ?? [];

        // Lignes gardées du devis source (nouvelle version) : recopiées avec les zones saisies et le port recalculé
        if (!copie)
            foreach (var l in livraisons.Where(x => x.Rrn != 0))
            {
                var remplacements = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["RDEV"] = cible.Numero, ["RVERS"] = cible.Version, ["RHYPO"] = cible.Hypothese,
                };
                foreach (var (colonne, valeur) in l.Colonnes()) remplacements[colonne] = valeur;
                var valeurs = new List<object?>();
                var select = string.Join(", ", cols.Select(c =>
                {
                    if (!remplacements.TryGetValue(c, out var v)) return c;
                    valeurs.Add(v);
                    return Marqueur("D50001", c);
                }));
                valeurs.AddRange(cleSource);
                valeurs.Add(l.Rrn);
                if (await ExecuterAsync(cnx, tx, $"""
                        INSERT INTO {b}.D50001 ({string.Join(", ", cols)})
                        SELECT {select} FROM {b}.D50001 a
                        WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? AND RRN(a) = ?
                        """, ct, [.. valeurs]) != 1)
                    throw new InvalidOperationException("Une livraison du devis source est introuvable : rien n'a été créé.");
            }

        // Lignes ajoutées par la saisie (toutes, pour une copie)
        foreach (var l in livraisons.Where(x => copie || x.Rrn == 0))
        {
            var c = l.Colonnes();
            await ExecuterAsync(cnx, tx,
                $"INSERT INTO {b}.D50001 (RSOC, RCOUT, RDEV, RVERS, RHYPO, {string.Join(", ", c.Select(x => x.Colonne))}) VALUES (?, ?, ?, ?, ?, {string.Join(", ", c.Select(_ => "?"))})",
                ct, [societe, cible.TypeCout, cible.Numero, cible.Version, cible.Hypothese, .. c.Select(x => x.Valeur)]);
        }
    }

    // Nettoyage sans transaction : suppression de tout ce qui a été écrit sous la nouvelle clé (D5000F en dernier)
    // hypothese : les tables de niveau version (sans RHYPO) appartiennent aussi aux autres hypothèses : non touchées
    private async Task SupprimerAsync(OdbcConnection cnx, int societe, CleDevis cle, bool hypothese)
    {
        foreach (var table in Enumerable.Reverse(Tables))
        {
            try
            {
                var cols = await ColonnesAsync(cnx, table, CancellationToken.None);
                if (!cols.Contains("RVERS")) continue;
                var parHypothese = cols.Contains("RHYPO");
                if (hypothese && !parHypothese) continue;
                object?[] valeurs = parHypothese
                    ? [societe, cle.TypeCout, cle.Numero, cle.Version, cle.Hypothese]
                    : [societe, cle.TypeCout, cle.Numero, cle.Version];
                await ExecuterAsync(cnx, null,
                    $"DELETE FROM {Bib}.{table} WHERE RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ?{(parHypothese ? " AND RHYPO = ?" : "")}",
                    CancellationToken.None, valeurs);
            }
            catch (Exception ex) when (ex is OdbcException or InvalidOperationException)
            {
                // On poursuit le nettoyage des autres tables (D5000F en dernier) ; les lignes restées dans celle-ci sont à
                // supprimer à la main
                journal.LogError(ex, "Nettoyage du devis {TypeCout} {Numero}/{Version}/{Hypothese} (société {Societe}) incomplet : table {Table}",
                    cle.TypeCout, cle.Numero, cle.Version, cle.Hypothese, societe, table);
            }
        }
    }

    // Marqueur typé : DB2 for i refuse un « ? » non typé dans la liste d'un SELECT (SQL0418)
    private string Marqueur(string table, string colonne) =>
        types.TryGetValue($"{Bib}.{table}.{colonne}", out var type) ? $"CAST(? AS {type})" : "?";

    // Colonnes d'une table, dans l'ordre, hors colonnes d'identité (générées par la base)
    private async Task<IReadOnlyList<string>> ColonnesAsync(OdbcConnection cnx, string table, CancellationToken ct)
    {
        var cle = $"{Bib}.{table}";
        if (colonnes.TryGetValue(cle, out var connues)) return connues;
        var liste = new List<string>();
        await using (var cmd = Commande(cnx, null, """
                         SELECT COLUMN_NAME, DATA_TYPE, LENGTH, COALESCE(NUMERIC_SCALE, 0) FROM QSYS2.SYSCOLUMNS
                         WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ? AND IS_IDENTITY = 'NO'
                         ORDER BY ORDINAL_POSITION
                         """, Bib.ToUpperInvariant(), table))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
            {
                var nom = rd.Texte(0).ToUpperInvariant();
                liste.Add(nom);
                var type = rd.Texte(1).ToUpperInvariant();
                types[$"{cle}.{nom}"] = type switch
                {
                    "DECIMAL" or "NUMERIC" => $"{type}({rd.Entier(2)}, {rd.Entier(3)})",
                    "CHAR" or "VARCHAR" or "GRAPHIC" or "VARGRAPHIC" or "BINARY" or "VARBINARY" => $"{type}({rd.Entier(2)})",
                    _ => type,
                };
            }
        if (liste.Count == 0) throw new InvalidOperationException($"Table {cle} introuvable dans QSYS2.SYSCOLUMNS.");
        colonnes[cle] = liste;
        return liste;
    }

    private async Task<bool> TablesJournaliseesAsync(OdbcConnection cnx, CancellationToken ct)
    {
        var parametres = string.Join(", ", Tables.Select(_ => "?"));
        try
        {
            await using var cmd = Commande(cnx, null, $"""
                SELECT COUNT(*) FROM TABLE(QSYS2.OBJECT_STATISTICS(?, '*FILE')) o
                WHERE o.OBJNAME IN ({parametres}) AND o.JOURNALED = 'YES'
                """, [Bib.ToUpperInvariant(), .. Tables]);
            // Gardée seulement si elle a pu être lue : une erreur passagère ne prive pas les créations suivantes de transaction
            journalisees = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == Tables.Length;
            return journalisees.Value;
        }
        catch (OdbcException ex)
        {
            // Journalisation inconnue : écriture sans transaction, avec nettoyage en cas d'échec
            journal.LogWarning(ex, "Journalisation des tables du devis illisible : écriture sans transaction");
            return false;
        }
    }

    private static async Task<object?> ScalaireAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        var v = await cmd.ExecuteScalarAsync();
        return v is DBNull ? null : v;
    }

    private static async Task<int> ExecuterAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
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
