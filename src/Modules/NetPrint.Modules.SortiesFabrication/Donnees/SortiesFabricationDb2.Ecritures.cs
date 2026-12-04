using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.SortiesFabrication.Donnees;

// =====================================================================
// Sorties de fabrication : écritures (ValidationCreation du WinDev, SPSOR de DOS600), en UNE transaction (anomalie A1 du
// WinDev : aucune), sous le verrou PRTLCK « DOSSIER » de l'OF posé le temps de l'écriture (vu par DOS600 et le WinDev).
//   - DOS010 : une sortie par répartition (n° = max + 1, lu dans la transaction : anomalie A2) ;
//   - article stocké : entrée A700F « MS » / « E » au lot de l'OF, valorisée (SOP20) ; lot AL00F (poids, emballage, DLU) ;
//   - AB0020 : déjà fabriqué, soldé ; SPF010 : dernière fabrication, emballage par ; AB001.CCQTEF ; SYN100 si l'OF est
//     synchronisé (CCOP11).
// Puis, dans une seconde transaction, la sortie automatique des caisses (DOS008, SortiesFabricationDb2.Caisses.cs) : en erreur,
// les caisses ne sortent pas mais la sortie de fabrication reste enregistrée (anomalie A7 gardée comme le WinDev, Julien 03/12).
// Après la validation (hors transaction, ne font pas échouer la saisie) : recalcul du stock (STOREVNAV), événement 9011
// (EVE100NAV), message de sortie de fabrication (TRTMSGNAV « DOS600 … SOFA »), comme le WinDev.
// Les fichiers DOS010, AL00F, SPF010, SYN100 et AB0020 doivent être journalisés (db/db2/20261203-1200_journalisation_sorties_fabrication.sql).
// =====================================================================

// Une répartition à écrire (Repartition : rang 1 à 5 dans la saisie)
internal sealed record SortieAEcrire(int Repartition, int Quantite, int Depot, string Emplacement, string Observation);

// Un article à fabriquer et ses sorties
internal sealed record LigneAEcrire(
    LigneLue Ligne, DateOnly Date, string TypeStock, int PeriodeStock, bool Solder, int EmballagePar, decimal PoidsUnitaire,
    decimal Prix, IReadOnlyList<SortieAEcrire> Sorties, int EmpreinteDejaFabrique)
{
    public int Total => Sorties.Sum(s => s.Quantite);
}

// Type 1 : une sortie sans article ni stock
internal sealed record SortieType1(DateOnly Date, int Quantite, bool Definitif, string Observation, int EmpreinteQuantiteFabriquee);

internal sealed record EcritureSorties(
    int Societe, string Profil, int Numero, string Cle, EnteteOf Of, ParametresSorties Parametres,
    IReadOnlyList<LigneAEcrire> Lignes, SortieType1? Type1);

internal sealed partial class SortiesFabricationDb2
{
    private const string MessageVerrou = "L'OF est en cours de modification par";

    // Écrit les sorties ; rend les avertissements (suites non faites après la validation). Refus (verrou, OF modifié) :
    // SortieRefuseeException, rien n'est écrit.
    public async Task<List<string>> EcrireAsync(EcritureSorties e, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        var cleVerrou = CleVerrou(e.Societe, e.Numero, e.Cle);
        try
        {
            await VerrousApplicatifs.PoserAsync(cnx, Bib, "DOSSIER", cleVerrou, e.Profil, MessageVerrou, ct);
        }
        catch (RegleMetierException ex)
        {
            throw new SortieRefuseeException(ex.Message);
        }
        try
        {
            Dictionary<(int Ligne, int Repartition), int> numeros;
            await using (var tx = cnx.BeginTransaction())
            {
                try
                {
                    numeros = await EcrireTransactionAsync(cnx, tx, e, ct);
                    await tx.CommitAsync(ct);
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None);
                    throw;
                }
            }
            var (messagesCaisses, matieres) = await SortirCaissesAsync(cnx, e, numeros, ct);
            var suites = await SuitesAsync(cnx, e, matieres);
            return [.. messagesCaisses, .. suites];
        }
        finally
        {
            await VerrousApplicatifs.LeverAsync(cnx, Bib, "DOSSIER", cleVerrou, e.Profil, journal);
        }
    }

    // Rend le n° de sortie DOS010 de chaque répartition écrite (MVLIGB des caisses)
    private async Task<Dictionary<(int Ligne, int Repartition), int>> EcrireTransactionAsync(OdbcConnection cnx, OdbcTransaction tx,
        EcritureSorties e, CancellationToken ct)
    {
        var numeros = new Dictionary<(int Ligne, int Repartition), int>();
        var lot = Lot(e.Numero, e.Cle);
        var maintenant = DateTime.Now;
        var dateSaisie = ReglesSorties.Aaaammjj(DateOnly.FromDateTime(maintenant));
        var chrono = maintenant.Hour * 100 + maintenant.Minute;   // MVCHRO : convention du prototype (DOS600 ne le renseigne pas)

        // Empreintes : une autre sortie saisie entre-temps (5250, WinDev, autre tablette) → refus, rien n'est écrit
        if (e.Type1 is { } t1)
        {
            var of = await EnteteAsync(cnx, tx, e.Societe, e.Numero, e.Cle, ct);
            if (of is null || of.QuantiteFabriquee != t1.EmpreinteQuantiteFabriquee)
                throw new SortieRefuseeException("Une autre sortie a été enregistrée sur cet OF entre-temps : rechargez-le.");
        }
        foreach (var l in e.Lignes)
        {
            await using var rd = await Lire(cnx, tx, """
                SELECT LAQTEF FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?
                WITH RS USE AND KEEP EXCLUSIVE LOCKS
                """, ct, e.Societe, e.Numero, e.Cle, l.Ligne.Ligne);
            if (!await rd.ReadAsync(ct) || rd.Entier(0) != l.EmpreinteDejaFabrique)
                throw new SortieRefuseeException(
                    $"Article {l.Ligne.Article} : une autre sortie a été enregistrée entre-temps, rechargez l'OF.");
        }

        // N° de sortie : max + 1, lu dans la transaction
        var numeroSortie = 0;
        await using (var rd = await Lire(cnx, tx, "SELECT COALESCE(MAX(SFNFAB), 0) FROM {b}.DOS010 WHERE RSOC = ? AND SFNDOS = ? AND SFCLEF = ?",
                         ct, e.Societe, e.Numero, e.Cle))
            if (await rd.ReadAsync(ct)) numeroSortie = rd.Entier(0);

        if (e.Type1 is { } s)
        {
            await InsererDos010Async(cnx, tx, e, ++numeroSortie, s.Date, s.Quantite, s.Definitif ? "D" : "P", s.Observation,
                article: "", indice: "", emballage: 0, poids: 0, commande: 0, cleCommande: "", depot: 0, emplacement: "", ct);
        }

        foreach (var l in e.Lignes)
        {
            var ligne = l.Ligne;
            var etat = ReglesSorties.Soldee(l.Solder, ligne.DejaFabrique, l.Total, ligne.QuantiteAFabriquer) ? "D" : "P";
            foreach (var r in l.Sorties)
            {
                await InsererDos010Async(cnx, tx, e, ++numeroSortie, l.Date, r.Quantite, etat, r.Observation, ligne.Article, ligne.Indice,
                    l.EmballagePar, l.PoidsUnitaire, ligne.Commande, ligne.CleCommande, r.Depot, r.Emplacement, ct);
                numeros[(ligne.Ligne, r.Repartition)] = numeroSortie;
                if (!ligne.GereEnStock) continue;

                // Entrée en stock au lot de l'OF ; dossier du mouvement = la commande servie (WinDev, DOS600)
                await Executer(cnx, tx, """
                    INSERT INTO {b}.A700F (RSOC, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVLOT, MVOBS, MVDOS, MVDCLE, MVREF,
                        MVFAM, MVSFAM, MVQTUS, MVUS, MVPUUS, MVPRO, MVIND, MVLIGB, MVEMP, MVDATS, MVCHRO)
                    VALUES (?, ?, ?, ?, ?, ?, 'MS', 'E', ?, ?, ?, ?, ?, ?, ?, ?, 'UN', ?, ?, ?, ?, ?, ?, ?)
                    """, ct, e.Societe, l.Date.Year, l.Date.Month, l.Date.Day, l.TypeStock, r.Depot, lot, Tronquer(r.Observation, 25),
                    ligne.Commande, ligne.CleCommande, ligne.Article, ligne.Famille, ligne.SousFamille, r.Quantite, l.Prix, e.Profil,
                    ligne.Indice, numeroSortie, r.Emplacement, dateSaisie, chrono);

                await EcrireLotAsync(cnx, tx, e.Societe, l, r.Depot, lot, ct);
            }

            // Article à fabriquer : déjà fabriqué et soldé
            await Executer(cnx, tx, """
                UPDATE {b}.AB0020 SET LAQTEF = LAQTEF + ?, LASOLD = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?
                """, ct, l.Total, etat == "D" ? "O" : "N", e.Societe, e.Numero, e.Cle, ligne.Ligne);

            // Article : date et OF de la dernière fabrication, emballage par s'il est vide (DOS005.PDDEVT, 4e car.)
            var dateSortie = ReglesSorties.Aaaammjj(l.Date);
            var majDate = dateSortie > ligne.DerniereFabrication;
            var majEmballage = e.Parametres.RecopierEmballage && ligne.EmballageArticle == 0 && l.EmballagePar > 0;
            if (majDate || majEmballage)
            {
                var zones = new List<string>();
                var valeurs = new List<object?>();
                if (majDate) { zones.Add("ADTFAB = ?, ADRDOS = ?, ADRCLE = ?"); valeurs.AddRange([dateSortie, e.Numero, e.Cle]); }
                if (majEmballage) { zones.Add("AEMBP = ?"); valeurs.Add(l.EmballagePar); }
                valeurs.AddRange([e.Societe, ligne.Article, ligne.Indice]);
                await Executer(cnx, tx, $"UPDATE {{b}}.SPF010 SET {string.Join(", ", zones)} WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
                    ct, [.. valeurs]);
            }
        }

        // Quantité fabriquée de l'OF : type 1, toutes les sorties ; type 2, celles des articles stockés (WinDev)
        var cumul = e.Type1 is not null
            ? "SELECT COALESCE(SUM(a.SFQTEF), 0) FROM {b}.DOS010 a WHERE a.RSOC = h.RSOC AND a.SFNDOS = h.RDOSS AND a.SFCLEF = h.CCDCLE"
            : """
              SELECT COALESCE(SUM(a.SFQTEF), 0) FROM {b}.DOS010 a
              JOIN {b}.SPF010 s ON a.RSOC = s.RSOC AND a.SFART = s.AARTIC AND a.SFIND = s.AINDIC AND s.ASTK = 'O'
              WHERE a.RSOC = h.RSOC AND a.SFNDOS = h.RDOSS AND a.SFCLEF = h.CCDCLE
              """;
        await Executer(cnx, tx, $"UPDATE {{b}}.AB001 h SET CCQTEF = ({cumul}) WHERE h.RSOC = ? AND h.RDOSS = ? AND h.CCDCLE = ?",
            ct, e.Societe, e.Numero, e.Cle);

        // Synchronisation de la sous-traitance (AB001.CCOP11 = O)
        if (e.Of.Synchronise)
            await Executer(cnx, tx, """
                INSERT INTO {b}.SYN100 (HTSOC, HTDOSS, HTDCLE, HTDATE, HTHEUR, HTSTAT, HTNBL, HTACT)
                VALUES (?, ?, ?, ?, CURRENT_TIMESTAMP, ' ', 0, 'SF')
                """, ct, e.Societe, e.Numero, e.Cle, dateSaisie);
        return numeros;
    }

    private Task InsererDos010Async(OdbcConnection cnx, OdbcTransaction tx, EcritureSorties e, int numeroSortie, DateOnly date,
        int quantite, string etat, string observation, string article, string indice, int emballage, decimal poids, int commande,
        string cleCommande, int depot, string emplacement, CancellationToken ct) =>
        Executer(cnx, tx, """
            INSERT INTO {b}.DOS010 (RSOC, SFNDOS, SFCLEF, SFNFAB, SFDSAA, SFDSMM, SFDSJJ, SFQTEF, SFTYPD, SFOBS, SFNBUC, SFDEST,
                SFART, SFIND, SFEMB1, SFEMB2, SFNUC2, SFEDIT, SFPOID, SFDOSC, SFCLEC, SFDEP, SFEMP)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 0, ' ', ?, ?, ?, 0, 0, 'N', ?, ?, ?, ?, ?)
            """, ct, e.Societe, e.Numero, e.Cle, numeroSortie, date.Year, date.Month, date.Day, quantite, etat,
            Tronquer(observation, LimitesSaisieSorties.Observation), article, indice, emballage, poids, commande, cleCommande, depot,
            emplacement);

    // Lot de l'OF (AL00F) : poids unitaire, emballage par, DLU, mis à jour ou créé (WinDev), avec l'indice (anomalie A5)
    private async Task EcrireLotAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, LigneAEcrire l, int depot, string lot, CancellationToken ct)
    {
        var ligne = l.Ligne;
        var dlu = ReglesSorties.Dlu(ligne.DluLigne, ligne.MoisDlu, l.Date);
        if (l.PoidsUnitaire == 0 && l.EmballagePar == 0 && dlu == 0) return;

        var existe = false;
        await using (var rd = await Lire(cnx, tx, """
                         SELECT 1 FROM {b}.AL00F WHERE RSOC = ? AND PLTSTO = ? AND PLDEP = ? AND PLREF = ? AND PLIND = ? AND PLLOT = ?
                         FETCH FIRST 1 ROW ONLY
                         """, ct, societe, l.TypeStock, depot, ligne.Article, ligne.Indice, lot))
            existe = await rd.ReadAsync(ct);

        if (existe)
        {
            var zones = new List<string>();
            var valeurs = new List<object?>();
            if (l.PoidsUnitaire != 0) { zones.Add("PLPSD1 = ?"); valeurs.Add(l.PoidsUnitaire); }
            if (l.EmballagePar != 0) { zones.Add("PLEMB1 = ?"); valeurs.Add(l.EmballagePar); }
            if (dlu != 0) { zones.Add("PLDLU = ?"); valeurs.Add(dlu); }
            valeurs.AddRange([societe, l.TypeStock, depot, ligne.Article, ligne.Indice, lot]);
            await Executer(cnx, tx,
                "UPDATE {b}.AL00F SET " + string.Join(", ", zones)
                + " WHERE RSOC = ? AND PLTSTO = ? AND PLDEP = ? AND PLREF = ? AND PLIND = ? AND PLLOT = ?", ct, [.. valeurs]);
        }
        else
            await Executer(cnx, tx, """
                INSERT INTO {b}.AL00F (RSOC, PLTSTO, PLDEP, PLREF, PLIND, PLLOT, PLFAM, PLSFAM, PLPERI, PLEMB1, PLPSD1, PLDLU)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """, ct, societe, l.TypeStock, depot, ligne.Article, ligne.Indice, lot, ligne.Famille, ligne.SousFamille, l.PeriodeStock,
                l.EmballagePar, l.PoidsUnitaire, dlu);
    }

    // ---------- Après la validation : programmes de l'IBM i, comme le WinDev ----------
    private async Task<List<string>> SuitesAsync(OdbcConnection cnx, EcritureSorties e, IReadOnlyCollection<string> matieresCaisses)
    {
        var avertissements = new List<string>();

        // Recalcul du stock des caisses sorties (type de stock DOS008.PSTYPS, dépôt principal)
        if (e.Parametres.Caisses is { } caisses)
            foreach (var matiere in matieresCaisses)
            {
                var parametre = $"{e.Societe:0000}{caisses.TypeStock,-2}{e.Parametres.DepotPrincipal:000}{matiere,-15}{"",-2}".PadRight(256);
                if (!await AppelerAsync("STOREVNAV", [parametre]))
                    avertissements.Add($"Recalcul du stock non fait pour la caisse {matiere} : il se fera au prochain passage.");
            }

        // Recalcul du stock par type de stock, dépôt et article touchés
        foreach (var (typeStock, depot, article, indice) in e.Lignes.Where(l => l.Ligne.GereEnStock)
                     .SelectMany(l => l.Sorties.Select(s => (l.TypeStock, s.Depot, l.Ligne.Article, l.Ligne.Indice))).Distinct())
        {
            var parametre = $"{e.Societe:0000}{typeStock,-2}{depot:000}{article,-15}{indice,-2}".PadRight(256);
            if (!await AppelerAsync("STOREVNAV", [parametre]))
                avertissements.Add($"Recalcul du stock non fait pour l'article {article} (dépôt {depot}) : il se fera au prochain passage.");
        }

        // Événement 9011 : article soldé avec moins que l'affecté (EVE005.EVAOP1)
        if (e.Parametres.EvenementSoldeInsuffisant)
            foreach (var l in e.Lignes)
            {
                var cumul = l.Ligne.DejaFabrique + l.Total;
                if (!ReglesSorties.Soldee(l.Solder, l.Ligne.DejaFabrique, l.Total, l.Ligne.QuantiteAFabriquer)
                    || !ReglesSorties.SoldeInsuffisant(cumul, l.Ligne.QuantiteAffectee, l.Ligne.QuantiteAFabriquer)) continue;
                var parametre = $"{e.Societe:0000}9011{0:00000000}{ReglesSorties.Aaaammjj(DateOnly.FromDateTime(DateTime.Now)):00000000}"
                                + $"{e.Profil.ToUpperInvariant(),-10}{e.Numero:00000}{Cle1(e.Cle)}{0:00000}{0:000}{0:00000000}    "
                                + $"{l.Ligne.QuantiteAFabriquer:00000000}{cumul:00000000}{l.Ligne.Commande:00000}{Cle1(l.Ligne.CleCommande)}"
                                + $"{l.Ligne.Article,-15}{l.Ligne.Indice,-2}";
                if (!await AppelerAsync("EVE100NAV", [parametre]))
                    avertissements.Add($"Événement « article soldé en quantité insuffisante » non envoyé pour l'article {l.Ligne.Article}.");
            }

        // Message de sortie de fabrication (TRTMSG, programme DOS600, événement SOFA)
        var lot = Lot(e.Numero, e.Cle);
        var messages = new List<(string Article, string Indice, string Observation, int Quantite)>();
        if (e.Type1 is { } t) messages.Add(("", "", t.Observation, t.Quantite));
        else messages.AddRange(e.Lignes.Select(l => (l.Ligne.Article, l.Ligne.Indice, l.Sorties.FirstOrDefault()?.Observation ?? "", l.Total)));
        foreach (var (article, indice, observation, quantite) in messages)
        {
            var programme = $"{e.Societe:0000}DOS600    ";
            var detail = $"{lot}SOFA{new string('0', 23)}  {article,-15}{indice,-2}{Tronquer(observation, 50),-50}{quantite:00000000}";
            if (!await AppelerAsync("TRTMSGNAV", [programme, detail]))
                avertissements.Add("Message de sortie de fabrication non envoyé (TRTMSG).");
        }
        return avertissements.Distinct().ToList();

        async Task<bool> AppelerAsync(string programme, string[] parametres)
        {
            var bibPgm = BaseDb2.Bibliotheque(config["Db2:BibliothequePgm"] ?? "NP11P");
            var parm = string.Join(" ", parametres.Select(p => $"'{p.Replace("'", "''")}'"));
            try
            {
                await Executer(cnx, null, "CALL QSYS2.QCMDEXC(?)", CancellationToken.None, $"CALL PGM({bibPgm}/{programme}) PARM({parm})");
                return true;
            }
            catch (OdbcException ex)
            {
                journal?.LogWarning(ex, "Sorties de fabrication : {Programme} non exécuté (société {Societe}, OF {Numero}/{Cle})",
                    programme, e.Societe, e.Numero, e.Cle);
                return false;
            }
        }
    }

    private static string Cle1(string cle) => string.IsNullOrEmpty(cle) ? " " : cle[..1];

    private static string Tronquer(string texte, int longueur) => texte.Length <= longueur ? texte : texte[..longueur];

    private async Task<int> Executer(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql.Replace("{b}", Bib);
        foreach (var v in valeurs) cmd.Parameters.Valeur(v is string t && t == "" ? " " : v);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
