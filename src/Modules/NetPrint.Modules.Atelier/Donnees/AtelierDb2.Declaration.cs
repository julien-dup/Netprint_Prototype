using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Atelier.Donnees;

// =====================================================================
// Déclaration de fabrication, commune aux versions (lot T1 de PPG, remontée au socle au lot SA2) : écritures de
// GRAGenereSortieFab (PPG) et genereSortieFab (StocksArticles), en UNE transaction (le PHP n'en a pas), sous le verrou PRTLCK « DOSSIER » de l'OF (vu par DOS600, le WinDev et les sorties de fabrication) :
//   - PROD_ENTITE : unités relues et verrouillées, toujours déclarées (statut 0), puis fabriquées (statut 1) : date, opérateur,
//     dépôt principal, emplacement de mise en stock, n° de sortie ;
//   - DOS010 : une sortie (n° = max + 1 lu dans la transaction), quantité = somme des unités, nombre d'unités ;
//   - A700F : entrée en stock « MS » / « E » au lot de l'OF, valorisée (SOP20), observation = 1re unité ;
//   - AB0020 : déjà fabriqué, soldé ; SPF010 : dernière fabrication (comme DOS600) ; AB001.CCQTEF (comme les sorties de
//     fabrication) ; SYN100 si l'OF est synchronisé (CCOP11).
// Après la validation (hors transaction, ne fait pas échouer la déclaration) : recalcul du stock (STOREVNAV).
// Les fichiers doivent être journalisés (db/db2/20261203-1200, 20261203-1600, 20261204-1000 : DOS010, SPF010, SYN100, AB0020,
// PROD_ENTITE ; A700F et AB001 le sont déjà pour les sorties de fabrication).
// =====================================================================

// Ligne : n° de ligne AB0020 choisi par l'opérateur (StocksArticles, genereSortieFab) ; 0 = dernière ligne de l'article et de
// l'indice sur l'OF (PPG, GRAGenereSortieFab). Dépôt : dépôt principal (PPG) ou dépôt choisi par l'opérateur (StocksArticles).
internal sealed record DeclarationAEcrire(
    int Societe, string Operateur, int NumeroOf, string CleOf, string Article, string Indice, IReadOnlyList<string> Sscc,
    bool ASolder, int Depot, string Emplacement, string TypeStock, int Ligne = 0);

internal sealed record DeclarationEcrite(int NumeroSortie, decimal Quantite, bool Soldee, IReadOnlyList<string> Avertissements);

internal partial class AtelierDb2
{
    protected const string MessageVerrou = "L'OF est en cours de modification par";

    // Programme du mouvement A700F (MVPRO), comme le PHP : les mouvements de la tablette restent reconnaissables
    protected const string ProgrammeTablette = "TABCAB";

    public async Task<DeclarationEcrite> DeclarerFabricationAsync(OdbcConnection cnx, DeclarationAEcrire d, CancellationToken ct)
    {
        var cleVerrou = ReglesDeclaration.CleVerrou(d.Societe, d.NumeroOf, d.CleOf);
        var profil = ProfilVerrou(d.Operateur);
        await VerrousApplicatifs.PoserAsync(cnx, Bib, "DOSSIER", cleVerrou, profil, MessageVerrou, ct);
        try
        {
            (int Numero, decimal Quantite, bool Soldee) ecrite;
            await using (var tx = cnx.BeginTransaction())
            {
                try
                {
                    ecrite = await EcrireDeclarationAsync(cnx, tx, d, ct);
                    await tx.CommitAsync(ct);
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None);
                    throw;
                }
            }
            var avertissements = new List<string>();
            if (!await RecalculerStockAsync(cnx, d))
                avertissements.Add($"Recalcul du stock non fait pour l'article {d.Article} (dépôt {d.Depot}) : il se fera au prochain passage.");
            return new DeclarationEcrite(ecrite.Numero, ecrite.Quantite, ecrite.Soldee, avertissements);
        }
        finally
        {
            await VerrousApplicatifs.LeverAsync(cnx, Bib, "DOSSIER", cleVerrou, profil, Journal);
        }
    }

    // Écritures de la déclaration dans une transaction ouverte par l'appelant, qui pose le verrou de l'OF (DeclarerFabricationAsync ;
    // préparation OPR de StocksArticles, lot SA4, pour les unités pas encore fabriquées) ; ne recalcule pas le stock
    protected async Task<(int Numero, decimal Quantite, bool Soldee)> EcrireDeclarationAsync(OdbcConnection cnx, OdbcTransaction tx,
        DeclarationAEcrire d, CancellationToken ct)
    {
        var maintenant = DateTime.Now;
        var jour = DateOnly.FromDateTime(maintenant);
        var dateSaisie = ReglesDeclaration.Aaaammjj(jour);
        var chrono = maintenant.Hour * 100 + maintenant.Minute;   // MVCHRO : convention du prototype (comme les sorties de fabrication)
        var lot = ReglesDeclaration.Lot(d.NumeroOf, d.CleOf);
        var marques = Marques(d.Sscc.Count);

        // Unités relues et verrouillées : toujours déclarées (une autre tablette a pu les déclarer entre-temps) ; quantité = somme
        // des unités (11/11/2026 dans le PHP : pas la quantité envoyée par le terminal)
        var quantite = 0m;
        var lues = 0;
        await using (var rd = await Lire(cnx, tx, $"""
                         SELECT NUMERO_SSCC, STATUT, QUANTITE_EX FROM {"{b}"}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC IN ({marques})
                         WITH RS USE AND KEEP EXCLUSIVE LOCKS
                         """, ct, [d.Societe, .. d.Sscc]))
        {
            while (await rd.ReadAsync(ct))
            {
                if (rd.Texte(1) != "0") throw new RefusAtelierException($"L'unité {rd.Texte(0)} a déjà été fabriquée.", rd.Texte(0));
                quantite += rd.Nombre(2);
                lues++;
            }
        }
        if (lues != d.Sscc.Count) throw new RefusAtelierException("Une unité n'existe plus : scannez-la à nouveau.");
        if (quantite <= 0) throw new RefusAtelierException("La quantité des unités est nulle : rien à déclarer.");

        // Article de l'OF : la ligne choisie (StocksArticles), qui doit être celle de l'article et de l'indice ; sinon la dernière
        // ligne AB0020 de l'article et de l'indice (PPG : le PHP garde la dernière lue) ; verrouillée plus bas
        var ligne = 0;
        var sqlLigne = d.Ligne > 0
            ? "SELECT LALIG FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LAART = ? AND LAIND = ? AND LALIG = ?"
            : "SELECT COALESCE(MAX(LALIG), 0) FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LAART = ? AND LAIND = ?";
        object?[] valeursLigne = d.Ligne > 0
            ? [d.Societe, d.NumeroOf, d.CleOf, d.Article, d.Indice, d.Ligne]
            : [d.Societe, d.NumeroOf, d.CleOf, d.Article, d.Indice];
        await using (var rd = await Lire(cnx, tx, sqlLigne, ct, valeursLigne))
            if (await rd.ReadAsync(ct)) ligne = rd.Entier(0);
        if (ligne == 0)
            throw new RefusAtelierException(d.Ligne > 0
                ? $"La ligne {d.Ligne} de l'OF {ReglesDeclaration.Lot(d.NumeroOf, d.CleOf)} n'est pas l'article {d.Article} : choisissez l'article à nouveau."
                : $"L'article {d.Article} n'est pas à fabriquer sur l'OF {ReglesDeclaration.Lot(d.NumeroOf, d.CleOf)}.");

        int commande;
        string cleCommande;
        decimal dejaFabrique, lance;
        await using (var rd = await Lire(cnx, tx, """
                         SELECT LADOSC, LACLDC, LAQTEF, LAQTEC FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?
                         WITH RS USE AND KEEP EXCLUSIVE LOCKS
                         """, ct, d.Societe, d.NumeroOf, d.CleOf, ligne))
        {
            if (!await rd.ReadAsync(ct)) throw new RefusAtelierException("L'OF a été modifié entre-temps : scannez l'unité à nouveau.");
            commande = rd.Entier(0);
            cleCommande = rd.Texte(1);
            dejaFabrique = rd.Nombre(2);
            lance = rd.Nombre(3);
        }

        // OF, article et valorisation (1re ligne de la commande servie et son unité, comme les sorties de fabrication)
        var modeValorisation = "";
        await using (var rd = await Lire(cnx, tx, "SELECT SOP20 FROM {b}.AA0007 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", ct, d.Societe))
            if (await rd.ReadAsync(ct)) modeValorisation = rd.Texte(0);

        bool synchronise;
        string famille, sousFamille;
        int derniereFabrication;
        ValorisationDeclaration valorisation;
        await using (var rd = await Lire(cnx, tx, """
                         SELECT h.CCOP11, s.AFAM, s.ASFAM, s.ADTFAB, s.APRVT, c.TNUM, f.TNUM, n.DNPUS, n.DNPXCE, n.DNQTEC
                         FROM {b}.AB0020 a
                         JOIN {b}.AB001 h ON h.RSOC = a.RSOC AND h.RDOSS = a.RDOSS AND h.CCDCLE = a.LADCLE
                         JOIN {b}.SPF010 s ON s.RSOC = a.RSOC AND s.AARTIC = a.LAART AND s.AINDIC = a.LAIND
                         LEFT JOIN {b}.AA00083 c ON s.RSOC = c.RSOC AND s.AUNITE = c.RARG AND c.RTABLE = 'UV' AND c.TTAG <> '*'
                         LEFT JOIN {b}.NEG100 n ON a.RSOC = n.RSOC AND a.LADOSC = n.RDOSS AND a.LACLDC = n.DNDCLE AND a.LAART = n.DNART
                              AND a.LAIND = n.DNIND
                              AND n.DNNLIG = (SELECT MIN(e.DNNLIG) FROM {b}.NEG100 e WHERE e.RSOC = n.RSOC AND e.RDOSS = n.RDOSS
                                              AND e.DNDCLE = n.DNDCLE AND e.DNART = n.DNART AND e.DNIND = n.DNIND)
                         LEFT JOIN {b}.AA00083 f ON n.RSOC = f.RSOC AND n.DNUV = f.RARG AND f.RTABLE = 'UV' AND f.TTAG <> '*'
                         WHERE a.RSOC = ? AND a.RDOSS = ? AND a.LADCLE = ? AND a.LALIG = ?
                         """, ct, d.Societe, d.NumeroOf, d.CleOf, ligne))
        {
            if (!await rd.ReadAsync(ct))
                throw new RefusAtelierException($"L'OF {ReglesDeclaration.Lot(d.NumeroOf, d.CleOf)} ou l'article {d.Article} n'existe plus.");
            synchronise = rd.Texte(0) == "O";
            famille = rd.Texte(1);
            sousFamille = rd.Texte(2);
            derniereFabrication = rd.Entier(3);
            valorisation = new ValorisationDeclaration(
                ModeValorisation: modeValorisation, PrixRevientArticle: rd.Nombre(4), Commande: commande,
                CoefficientArticle: rd.Nombre(5), CoefficientCommande: rd.Nombre(6), PrixVenteCommande: rd.Nombre(7),
                PrixCommande: rd.Nombre(8), QuantiteCommande: rd.Nombre(9));
        }
        var prix = ReglesDeclaration.PrixEntree(valorisation);
        var soldee = ReglesDeclaration.Soldee(d.ASolder, lance, dejaFabrique, quantite);

        // N° de sortie : max + 1, lu dans la transaction
        var numero = 0;
        await using (var rd = await Lire(cnx, tx, "SELECT COALESCE(MAX(SFNFAB), 0) FROM {b}.DOS010 WHERE RSOC = ? AND SFNDOS = ? AND SFCLEF = ?",
                         ct, d.Societe, d.NumeroOf, d.CleOf))
            if (await rd.ReadAsync(ct)) numero = rd.Entier(0);
        numero++;

        // Sortie de fabrication : nombre d'unités, dépôt et emplacement de mise en stock
        await Executer(cnx, tx, """
            INSERT INTO {b}.DOS010 (RSOC, SFNDOS, SFCLEF, SFNFAB, SFDSAA, SFDSMM, SFDSJJ, SFQTEF, SFTYPD, SFOBS, SFNBUC, SFDEST,
                SFART, SFIND, SFEMB1, SFEMB2, SFNUC2, SFEDIT, SFPOID, SFDOSC, SFCLEC, SFDEP, SFEMP)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ' ', ?, ' ', ?, ?, 0, 0, 0, 'N', 0, ?, ?, ?, ?)
            """, ct, d.Societe, d.NumeroOf, d.CleOf, numero, jour.Year, jour.Month, jour.Day, quantite,
            ReglesDeclaration.TypeSortie(d.ASolder), d.Sscc.Count, d.Article, d.Indice, commande, cleCommande, d.Depot, d.Emplacement);

        // Entrée en stock au lot de l'OF ; dossier du mouvement = la commande servie ; observation = 1re unité (PHP)
        await Executer(cnx, tx, """
            INSERT INTO {b}.A700F (RSOC, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVLOT, MVOBS, MVDOS, MVDCLE, MVREF,
                MVFAM, MVSFAM, MVQTUS, MVUS, MVPUUS, MVPRO, MVIND, MVLIGB, MVEMP, MVDATS, MVCHRO)
            VALUES (?, ?, ?, ?, ?, ?, 'MS', 'E', ?, ?, ?, ?, ?, ?, ?, ?, 'UN', ?, ?, ?, ?, ?, ?, ?)
            """, ct, d.Societe, jour.Year, jour.Month, jour.Day, d.TypeStock, d.Depot, lot, Tronquer(d.Sscc[0], 25), commande, cleCommande,
            d.Article, famille, sousFamille, quantite, prix, ProgrammeTablette, d.Indice, numero, d.Emplacement, dateSaisie, chrono);

        // Unités fabriquées
        var faites = await Executer(cnx, tx, $"""
            UPDATE {"{b}"}.PROD_ENTITE SET STATUT = '1', DATE_HEURE_FABRICATION = CURRENT TIMESTAMP, OPERATEUR_FABRICATION = ?,
                DEPOT = ?, EMPLACEMENT = ?, NUMERO_LIGNE_FABRICATION = ?
            WHERE SOCIETE = ? AND STATUT = '0' AND NUMERO_SSCC IN ({marques})
            """, ct, [d.Operateur, d.Depot, d.Emplacement, numero, d.Societe, .. d.Sscc]);
        if (faites != d.Sscc.Count) throw new RefusAtelierException("Une unité a été déclarée entre-temps : scannez-la à nouveau.");

        // Article à fabriquer : déjà fabriqué ; soldé si demandé ou si le lancé est atteint (sinon LASOLD reste tel quel, PHP)
        await Executer(cnx, tx,
            "UPDATE {b}.AB0020 SET LAQTEF = LAQTEF + ?" + (soldee ? ", LASOLD = 'O'" : "")
            + " WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?",
            ct, quantite, d.Societe, d.NumeroOf, d.CleOf, ligne);

        // Article : date et OF de la dernière fabrication (DOS600 ; le PHP GRAPPG ne le fait pas)
        if (dateSaisie > derniereFabrication)
            await Executer(cnx, tx, "UPDATE {b}.SPF010 SET ADTFAB = ?, ADRDOS = ?, ADRCLE = ? WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
                ct, dateSaisie, d.NumeroOf, d.CleOf, d.Societe, d.Article, d.Indice);

        // Quantité fabriquée de l'OF : sorties des articles stockés (comme les sorties de fabrication de type 2)
        await Executer(cnx, tx, """
            UPDATE {b}.AB001 h SET CCQTEF = (
                SELECT COALESCE(SUM(a.SFQTEF), 0) FROM {b}.DOS010 a
                JOIN {b}.SPF010 s ON a.RSOC = s.RSOC AND a.SFART = s.AARTIC AND a.SFIND = s.AINDIC AND s.ASTK = 'O'
                WHERE a.RSOC = h.RSOC AND a.SFNDOS = h.RDOSS AND a.SFCLEF = h.CCDCLE)
            WHERE h.RSOC = ? AND h.RDOSS = ? AND h.CCDCLE = ?
            """, ct, d.Societe, d.NumeroOf, d.CleOf);

        // Synchronisation de la sous-traitance (AB001.CCOP11 = O)
        if (synchronise)
            await Executer(cnx, tx, """
                INSERT INTO {b}.SYN100 (HTSOC, HTDOSS, HTDCLE, HTDATE, HTHEUR, HTSTAT, HTNBL, HTACT)
                VALUES (?, ?, ?, ?, CURRENT_TIMESTAMP, ' ', 0, 'SF')
                """, ct, d.Societe, d.NumeroOf, d.CleOf, dateSaisie);

        return (numero, quantite, soldee);
    }

    // Recalcul du stock de l'article au dépôt de mise en stock (programme STOREVNAV de l'IBM i), après la validation
    protected async Task<bool> RecalculerStockAsync(OdbcConnection cnx, DeclarationAEcrire d)
    {
        var parametre = $"{d.Societe:0000}{d.TypeStock,-2}{d.Depot:000}{d.Article,-15}{d.Indice,-2}".PadRight(256);
        try
        {
            await Executer(cnx, null, "CALL QSYS2.QCMDEXC(?)", CancellationToken.None,
                $"CALL PGM({BibliothequePgm}/STOREVNAV) PARM('{parametre.Replace("'", "''")}')");
            return true;
        }
        catch (OdbcException ex)
        {
            Journal.LogWarning(ex, "Atelier : STOREVNAV non exécuté (société {Societe}, OF {Numero}/{Cle}, article {Article})",
                d.Societe, d.NumeroOf, d.CleOf, d.Article);
            return false;
        }
    }

    // Profil du verrou PRTLCK (PLPROF, 10 caractères) : le login de l'opérateur, en majuscules
    protected static string ProfilVerrou(string login)
    {
        var profil = login.Trim().ToUpperInvariant();
        return profil.Length <= 10 ? profil : profil[..10];
    }

    protected static string Tronquer(string texte, int longueur) => texte.Length <= longueur ? texte : texte[..longueur];

    protected Task<Lecteur> Lire(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs) =>
        Lecteur.ExecuterAsync(cnx, tx, sql.Replace("{b}", Bib), ct, valeurs);

    protected async Task<int> Executer(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql.Replace("{b}", Bib);
        foreach (var v in valeurs) cmd.Parameters.Valeur(v is string t && t == "" ? " " : v);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
