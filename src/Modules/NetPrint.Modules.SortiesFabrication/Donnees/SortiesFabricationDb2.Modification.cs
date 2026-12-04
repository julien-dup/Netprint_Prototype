using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.SortiesFabrication.Donnees;

// =====================================================================
// Modification des sorties de fabrication (lot SF4), reprise du WinDev SortiesFabrication (InitModification, CtrlValidModif,
// ValidationModification) ; docs/analyse-sorties-fabrication.md § 4.5.
// Écritures, une transaction sous le verrou de l'OF : DOS010 et entrée A700F « MS » mis à jour, ou supprimés (quantité 0) ;
// AB0020 (déjà fabriqué recalculé, soldé) ; AB001.CCQTEF ; SYN100. Puis, dans une seconde transaction, les caisses (DOS008)
// recalculées : en erreur, elles ne changent pas et un message le dit (A7, comme la saisie). Puis STOREVNAV et événement 9011.
// Le lot AL00F (poids, emballage) n'est pas mis à jour et TRTMSGNAV n'est pas appelé (comme le WinDev).
// =====================================================================

// Une sortie modifiée : avant (lue dans DOS010 sous verrou) et après
internal sealed record SortieAModifier(SortieFaite Avant, DateOnly Date, int Quantite, int Depot, string Emplacement, int EmballagePar,
    decimal PoidsUnitaire, string Observation);

internal sealed record LigneAModifier(LigneLue Ligne, string TypeStock, bool Solder, IReadOnlyList<SortieAModifier> Sorties, int EmpreinteDejaFabrique)
{
    public int Ecart => Sorties.Sum(s => s.Quantite - s.Avant.Quantite);
}

internal sealed record EcritureModification(
    int Societe, string Profil, int Numero, string Cle, EnteteOf Of, ParametresSorties Parametres, IReadOnlyList<LigneAModifier> Lignes);

internal sealed partial class SortiesFabricationDb2
{
    // ---------- Lectures ----------

    // Sorties déjà faites de l'OF (DOS010), rattachées à leur article à fabriquer (AB0020 : article, indice et commande servie)
    public async Task<List<SortieFaite>> SortiesFaitesAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var sorties = new List<SortieFaite>();
        const string sql = """
            SELECT a.LALIG, b.SFNFAB, b.SFDSAA, b.SFDSMM, b.SFDSJJ, b.SFQTEF, b.SFDEP, b.SFEMP, b.SFEMB1, b.SFPOID, b.SFOBS
            FROM {b}.DOS010 b
            JOIN {b}.AB0020 a ON a.RSOC = b.RSOC AND a.RDOSS = b.SFNDOS AND a.LADCLE = b.SFCLEF AND a.LAART = b.SFART
                 AND a.LAIND = b.SFIND AND a.LADOSC = b.SFDOSC AND a.LACLDC = b.SFCLEC
            WHERE b.RSOC = ? AND b.SFNDOS = ? AND b.SFCLEF = ?
            ORDER BY a.LALIG, b.SFDSAA, b.SFDSMM, b.SFDSJJ, b.SFNFAB
            """;
        await using var rd = tx is null ? await Lire(cnx, sql, ct, societe, numero, cle) : await Lire(cnx, tx, sql, ct, societe, numero, cle);
        while (await rd.ReadAsync(ct))
        {
            var (aa, mm, jj) = (rd.Entier(2), rd.Entier(3), rd.Entier(4));
            var date = ReglesSorties.DateValide(aa * 10000 + mm * 100 + jj) ? new DateOnly(aa, mm, jj) : DateOnly.MinValue;
            sorties.Add(new SortieFaite(rd.Entier(0), rd.Entier(1), date, rd.Entier(5), rd.Entier(6), rd.Texte(7).Trim(), rd.Entier(8),
                rd.Nombre(9), rd.Texte(10).Trim(), Modifiable: false));
        }
        return sorties;
    }

    // Stock du lot de l'OF à un dépôt (AL00F.PLQENT) ou à un emplacement (AP00F.PEQTE) ; null : pas de ligne de stock
    public async Task<decimal?> StockLotAsync(OdbcConnection cnx, int societe, string typeStock, int depot, string article, string indice,
        string lot, string? emplacement, CancellationToken ct)
    {
        await using var rd = emplacement is null
            ? await Lire(cnx, """
                SELECT PLQENT FROM {b}.AL00F WHERE RSOC = ? AND PLTSTO = ? AND PLDEP = ? AND PLREF = ? AND PLIND = ? AND PLLOT = ?
                FETCH FIRST 1 ROW ONLY
                """, ct, societe, typeStock, depot, article, indice, lot)
            : await Lire(cnx, """
                SELECT PEQTE FROM {b}.AP00F WHERE RSOC = ? AND PETSTO = ? AND PEDEP = ? AND PEREF = ? AND PEIND = ? AND PELOT = ? AND PEEMP = ?
                FETCH FIRST 1 ROW ONLY
                """, ct, societe, typeStock, depot, article, indice, lot, emplacement);
        return await rd.ReadAsync(ct) ? rd.Nombre(0) : null;
    }

    // CTRPOSSTK / CTRPOSEMP : 0 = possible, sinon date AAAAMMJJ où le stock deviendrait négatif, -1 = erreur
    public async Task<int> ControlerStockAsync(OdbcConnection cnx, int societe, string typeStock, int depot, string article, string indice,
        string lot, string? emplacement, DateOnly date, decimal variation, CancellationToken ct)
    {
        const string Debut = """
            CAST(? AS NUMERIC(4, 0)), CAST(? AS CHAR(2)), CAST(? AS NUMERIC(3, 0)), CAST(? AS CHAR(15)), CAST(? AS CHAR(2)),
            CAST(? AS CHAR(6)), CAST(? AS NUMERIC(8, 0))
            """;
        var aaaammjj = ReglesSorties.Aaaammjj(date);
        try
        {
            await using var rd = emplacement is null
                ? await Lire(cnx, $"SELECT {{b}}.CTRPOSSTK({Debut}, CAST(? AS NUMERIC(11, 3))) FROM SYSIBM.SYSDUMMY1", ct,
                    societe, typeStock, depot, article, indice, lot, aaaammjj, variation)
                : await Lire(cnx, $"SELECT {{b}}.CTRPOSEMP({Debut}, CAST(? AS CHAR(8)), CAST(? AS NUMERIC(11, 3))) FROM SYSIBM.SYSDUMMY1", ct,
                    societe, typeStock, depot, article, indice, lot, aaaammjj, emplacement, variation);
            return await rd.ReadAsync(ct) ? rd.Entier(0) : -1;
        }
        catch (OdbcException ex)
        {
            journal?.LogWarning(ex, "Sorties de fabrication : contrôle de stock de l'article {Article} en erreur", article);
            return -1;
        }
    }

    // ---------- Écritures ----------

    public async Task<List<string>> ModifierAsync(EcritureModification e, CancellationToken ct)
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
            await using (var tx = cnx.BeginTransaction())
            {
                try
                {
                    await ModifierTransactionAsync(cnx, tx, e, ct);
                    await tx.CommitAsync(ct);
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None);
                    throw;
                }
            }
            var (messages, matieres) = await ModifierCaissesAsync(cnx, e, ct);
            var suites = await SuitesModificationAsync(cnx, e, matieres);
            return [.. messages, .. suites];
        }
        finally
        {
            await VerrousApplicatifs.LeverAsync(cnx, Bib, "DOSSIER", cleVerrou, e.Profil, journal);
        }
    }

    private async Task ModifierTransactionAsync(OdbcConnection cnx, OdbcTransaction tx, EcritureModification e, CancellationToken ct)
    {
        var lot = Lot(e.Numero, e.Cle);

        // Empreintes : déjà fabriqué de chaque article et sorties telles que lues au chargement
        var actuelles = (await SortiesFaitesAsync(cnx, tx, e.Societe, e.Numero, e.Cle, ct)).ToDictionary(s => s.Numero);
        foreach (var l in e.Lignes)
        {
            await using (var rd = await Lire(cnx, tx, """
                             SELECT LAQTEF FROM {b}.AB0020 WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?
                             WITH RS USE AND KEEP EXCLUSIVE LOCKS
                             """, ct, e.Societe, e.Numero, e.Cle, l.Ligne.Ligne))
                if (!await rd.ReadAsync(ct) || rd.Entier(0) != l.EmpreinteDejaFabrique)
                    throw new SortieRefuseeException($"Article {l.Ligne.Article} : les sorties ont changé entre-temps, rechargez l'OF.");
            foreach (var s in l.Sorties)
                if (!actuelles.TryGetValue(s.Avant.Numero, out var a) || (a with { Modifiable = false }) != (s.Avant with { Modifiable = false }))
                    throw new SortieRefuseeException($"Article {l.Ligne.Article} : la sortie n° {s.Avant.Numero} a changé entre-temps, rechargez l'OF.");
        }

        foreach (var l in e.Lignes)
        {
            var ligne = l.Ligne;
            var cumul = Math.Max(0, ligne.DejaFabrique + l.Ecart);
            var soldee = l.Solder || ligne.DejaFabrique + l.Ecart >= ligne.QuantiteAFabriquer;
            foreach (var s in l.Sorties)
            {
                var avant = s.Avant;
                if (s.Quantite != 0)
                    await Executer(cnx, tx, """
                        UPDATE {b}.DOS010 SET SFDSAA = ?, SFDSMM = ?, SFDSJJ = ?, SFQTEF = ?, SFDEP = ?, SFEMP = ?, SFEMB1 = ?, SFPOID = ?,
                            SFOBS = ?, SFTYPD = ?
                        WHERE RSOC = ? AND SFNDOS = ? AND SFCLEF = ? AND SFNFAB = ?
                        """, ct, s.Date.Year, s.Date.Month, s.Date.Day, s.Quantite, s.Depot, s.Emplacement, s.EmballagePar, s.PoidsUnitaire,
                        Tronquer(s.Observation, LimitesSaisieSorties.Observation), soldee ? "D" : "P", e.Societe, e.Numero, e.Cle, avant.Numero);
                else
                    await Executer(cnx, tx, "DELETE FROM {b}.DOS010 WHERE RSOC = ? AND SFNDOS = ? AND SFCLEF = ? AND SFNFAB = ?",
                        ct, e.Societe, e.Numero, e.Cle, avant.Numero);

                if (!ligne.GereEnStock) continue;
                // Entrée en stock « MS » de la sortie : retrouvée par l'ancienne date, l'ancien dépôt et le n° de sortie (MVLIGB)
                const string Cle = """
                    WHERE RSOC = ? AND MVTSTO = ? AND MVDEP = ? AND MVREF = ? AND MVIND = ? AND MVAA = ? AND MVMM = ? AND MVJJ = ?
                      AND MVLIGB = ? AND MVCMVT = 'MS' AND MVLOT = ?
                    """;
                object?[] cle = [e.Societe, l.TypeStock, avant.Depot, ligne.Article, ligne.Indice, avant.Date.Year, avant.Date.Month,
                    avant.Date.Day, avant.Numero, lot];
                if (s.Quantite != 0)
                    await Executer(cnx, tx, "UPDATE {b}.A700F SET MVAA = ?, MVMM = ?, MVJJ = ?, MVDEP = ?, MVEMP = ?, MVQTUS = ?, MVOBS = ? " + Cle,
                        ct, [s.Date.Year, s.Date.Month, s.Date.Day, s.Depot, s.Emplacement, s.Quantite, Tronquer(s.Observation, 25), .. cle]);
                else
                    await Executer(cnx, tx, "DELETE FROM {b}.A700F " + Cle, ct, cle);
            }

            // Article à fabriquer : déjà fabriqué recalculé ; soldé, ou remis à non soldé s'il redevient insuffisant (WinDev)
            if (soldee || ligne.DejaFabrique + l.Ecart < ligne.QuantiteAFabriquer)
                await Executer(cnx, tx, "UPDATE {b}.AB0020 SET LAQTEF = ?, LASOLD = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?",
                    ct, cumul, soldee ? "O" : "N", e.Societe, e.Numero, e.Cle, ligne.Ligne);
            else
                await Executer(cnx, tx, "UPDATE {b}.AB0020 SET LAQTEF = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LALIG = ?",
                    ct, cumul, e.Societe, e.Numero, e.Cle, ligne.Ligne);
        }

        // Quantité fabriquée de l'OF (sorties des articles stockés) et synchronisation de la sous-traitance, comme la saisie
        await Executer(cnx, tx, """
            UPDATE {b}.AB001 h SET CCQTEF = (
                SELECT COALESCE(SUM(a.SFQTEF), 0) FROM {b}.DOS010 a
                JOIN {b}.SPF010 s ON a.RSOC = s.RSOC AND a.SFART = s.AARTIC AND a.SFIND = s.AINDIC AND s.ASTK = 'O'
                WHERE a.RSOC = h.RSOC AND a.SFNDOS = h.RDOSS AND a.SFCLEF = h.CCDCLE)
            WHERE h.RSOC = ? AND h.RDOSS = ? AND h.CCDCLE = ?
            """, ct, e.Societe, e.Numero, e.Cle);
        if (e.Of.Synchronise)
            await Executer(cnx, tx, """
                INSERT INTO {b}.SYN100 (HTSOC, HTDOSS, HTDCLE, HTDATE, HTHEUR, HTSTAT, HTNBL, HTACT)
                VALUES (?, ?, ?, ?, CURRENT_TIMESTAMP, ' ', 0, 'SF')
                """, ct, e.Societe, e.Numero, e.Cle, ReglesSorties.Aaaammjj(DateOnly.FromDateTime(DateTime.Now)));
    }

    // Caisses des sorties modifiées (ValidationModification du WinDev) : mouvement de sortie de la caisse (retrouvé par l'ancienne
    // date et le n° de sortie) mis à jour ou supprimé, réservation AJ002 / AJ001 et ligne de PRA A20002 corrigées.
    // Contrôle : CTRPOSSTK quand le nombre de caisses augmente (le WinDev le fait quand il baisse : sens corrigé).
    private async Task<(List<string> Messages, List<string> Matieres)> ModifierCaissesAsync(OdbcConnection cnx, EcritureModification e,
        CancellationToken ct)
    {
        var messages = new List<string>();
        var matieres = new List<string>();
        if (e.Parametres.Caisses is not { } c) return (messages, matieres);
        var depot = e.Parametres.DepotPrincipal;

        foreach (var l in e.Lignes.Where(x => x.Ligne.GereEnStock && x.Ligne.MatiereCaisse != 0))
        {
            var ligne = l.Ligne;
            var matiere = $"{ligne.MatiereCaisse:000000}";
            foreach (var s in l.Sorties.Where(x => x.Quantite != x.Avant.Quantite || x.Date != x.Avant.Date))
            {
                var avant = ReglesSorties.NombreCaisses(s.Avant.Quantite, s.EmballagePar, ligne.EmballageArticle, c.Coefficient);
                var apres = s.Quantite == 0 ? 0 : ReglesSorties.NombreCaisses(s.Quantite, s.EmballagePar, ligne.EmballageArticle, c.Coefficient);
                if (apres > avant)
                {
                    var controle = await ControlerStockAsync(cnx, e.Societe, c.TypeStock, depot, matiere, " ", " ", null, s.Date, avant - apres, ct);
                    if (controle != 0)
                    {
                        messages.Add($"Article {ligne.Article}, sortie n° {s.Avant.Numero} : caisses non modifiées, "
                                     + (controle == -1 ? "erreur de la fonction CTRPOSSTK." : $"stock de la caisse {matiere} négatif au {controle % 100:00}/{controle / 100 % 100:00}/{controle / 10000}."));
                        continue;
                    }
                }
                try
                {
                    await using var tx = cnx.BeginTransaction();
                    try
                    {
                        await ModifierCaissesSortieAsync(cnx, tx, e, c, matiere, s, avant, apres, ct);
                        await tx.CommitAsync(ct);
                    }
                    catch
                    {
                        await tx.RollbackAsync(CancellationToken.None);
                        throw;
                    }
                    if (!matieres.Contains(matiere)) matieres.Add(matiere);
                }
                catch (OdbcException ex)
                {
                    journal?.LogWarning(ex, "Sorties de fabrication : caisses non modifiées (société {Societe}, OF {Numero}/{Cle})", e.Societe, e.Numero, e.Cle);
                    messages.Add($"Article {ligne.Article}, sortie n° {s.Avant.Numero} : caisses non modifiées (erreur de la base : {ex.Message.Trim()}).");
                }
            }
        }
        return (messages, matieres);
    }

    private async Task ModifierCaissesSortieAsync(OdbcConnection cnx, OdbcTransaction tx, EcritureModification e, ParametresCaisses c,
        string matiere, SortieAModifier s, int avant, int apres, CancellationToken ct)
    {
        const string Cle = """
            WHERE RSOC = ? AND MVTSTO = ? AND MVDEP = ? AND MVREF = ? AND MVAA = ? AND MVMM = ? AND MVJJ = ? AND MVLIGB = ?
              AND MVCMVT = ? AND MVDOS = ? AND MVDCLE = ?
            """;
        object?[] cle = [e.Societe, c.TypeStock, e.Parametres.DepotPrincipal, matiere, s.Avant.Date.Year, s.Avant.Date.Month, s.Avant.Date.Day,
            s.Avant.Numero, c.CodeMouvement, e.Numero, e.Cle];
        int reservation = 0, ligneReservation = 0, lignePra = 0;
        await using (var rd = await Lire(cnx, tx, "SELECT MVRES, MVRLIG, MVFACI FROM {b}.A700F " + Cle + " FETCH FIRST 1 ROW ONLY", ct, cle))
            if (await rd.ReadAsync(ct)) (reservation, ligneReservation, lignePra) = (rd.Entier(0), rd.Entier(1), rd.Entier(2));
            else return;   // pas de caisse sortie pour cette sortie

        if (apres != 0)
            await Executer(cnx, tx, "UPDATE {b}.A700F SET MVAA = ?, MVMM = ?, MVJJ = ?, MVQTUS = ?, MVOBS = ? " + Cle,
                ct, [s.Date.Year, s.Date.Month, s.Date.Day, apres, Tronquer(s.Observation, 25), .. cle]);
        else
            await Executer(cnx, tx, "DELETE FROM {b}.A700F " + Cle, ct, cle);

        if (reservation != 0)
        {
            int sortie = 0, reservee = 0;
            await using (var rd = await Lire(cnx, tx, "SELECT RDQSOR, RDQRES FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?",
                             ct, e.Societe, reservation, ligneReservation))
                if (await rd.ReadAsync(ct)) (sortie, reservee) = (rd.Entier(0), rd.Entier(1));
            var ligneSoldee = sortie - avant + apres >= reservee;
            await Executer(cnx, tx, "UPDATE {b}.AJ002 SET RDQSOR = RDQSOR - ? + ?, RDSOLD = ? WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?",
                ct, avant, apres, ligneSoldee ? "S" : " ", e.Societe, reservation, ligneReservation);
            var soldee = ligneSoldee;
            if (soldee)
                await using (var rd = await Lire(cnx, tx, "SELECT 1 FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ? AND RDSOLD = ' ' FETCH FIRST 1 ROW ONLY",
                                 ct, e.Societe, reservation))
                    soldee = !await rd.ReadAsync(ct);
            await Executer(cnx, tx, "UPDATE {b}.AJ001 SET RESOLD = ? WHERE RSOC = ? AND RERES = ?", ct, soldee ? "S" : " ", e.Societe, reservation);
        }

        if (c.Pra && lignePra != 0)
        {
            const string ClePra = "WHERE RSOC = ? AND RDOSS = ? AND S2DCLE = ? AND S2REF = ? AND S2PROV = 'S' AND SLIG = ?";
            if (apres != 0)
                await Executer(cnx, tx, "UPDATE {b}.A20002 SET S2QSOS = ?, S2AA = ?, S2MM = ?, S2JJ = ? " + ClePra,
                    ct, apres, s.Date.Year, s.Date.Month, s.Date.Day, e.Societe, e.Numero, e.Cle, matiere, lignePra);
            else
                await Executer(cnx, tx, "DELETE FROM {b}.A20002 " + ClePra, ct, e.Societe, e.Numero, e.Cle, matiere, lignePra);
        }
    }

    // Après la modification : STOREVNAV (anciens et nouveaux dépôts des articles, caisses), événement 9011 ; pas de TRTMSGNAV
    private async Task<List<string>> SuitesModificationAsync(OdbcConnection cnx, EcritureModification e, IReadOnlyCollection<string> matieres)
    {
        var avertissements = new List<string>();
        var stocks = new List<(string TypeStock, int Depot, string Article, string Indice)>();
        foreach (var l in e.Lignes.Where(x => x.Ligne.GereEnStock))
            foreach (var depot in l.Sorties.SelectMany(s => new[] { s.Avant.Depot, s.Depot }).Where(d => d != 0))
                stocks.Add((l.TypeStock, depot, l.Ligne.Article, l.Ligne.Indice));
        if (e.Parametres.Caisses is { } caisses)
            foreach (var matiere in matieres)
                stocks.Add((caisses.TypeStock, e.Parametres.DepotPrincipal, matiere, ""));
        foreach (var (typeStock, depot, article, indice) in stocks.Distinct())
        {
            var parametre = $"{e.Societe:0000}{typeStock,-2}{depot:000}{article,-15}{indice,-2}".PadRight(256);
            if (!await AppelerProgrammeAsync(cnx, "STOREVNAV", [parametre], e.Societe, e.Numero, e.Cle))
                avertissements.Add($"Recalcul du stock non fait pour {article} (dépôt {depot}) : il se fera au prochain passage.");
        }

        if (e.Parametres.EvenementSoldeInsuffisant)
            foreach (var l in e.Lignes)
            {
                var cumul = Math.Max(0, l.Ligne.DejaFabrique + l.Ecart);
                var soldee = l.Solder || l.Ligne.DejaFabrique + l.Ecart >= l.Ligne.QuantiteAFabriquer;
                if (!soldee || !ReglesSorties.SoldeInsuffisant(cumul, l.Ligne.QuantiteAffectee, l.Ligne.QuantiteAFabriquer)) continue;
                var parametre = $"{e.Societe:0000}9011{0:00000000}{ReglesSorties.Aaaammjj(DateOnly.FromDateTime(DateTime.Now)):00000000}"
                                + $"{e.Profil.ToUpperInvariant(),-10}{e.Numero:00000}{Cle1(e.Cle)}{0:00000}{0:000}{0:00000000}    "
                                + $"{l.Ligne.QuantiteAFabriquer:00000000}{cumul:00000000}{l.Ligne.Commande:00000}{Cle1(l.Ligne.CleCommande)}"
                                + $"{l.Ligne.Article,-15}{l.Ligne.Indice,-2}";
                if (!await AppelerProgrammeAsync(cnx, "EVE100NAV", [parametre], e.Societe, e.Numero, e.Cle))
                    avertissements.Add($"Événement « article soldé en quantité insuffisante » non envoyé pour l'article {l.Ligne.Article}.");
            }
        return avertissements.Distinct().ToList();
    }

    // Appel d'un programme de l'IBM i par QCMDEXC ; false (et trace) s'il n'a pas pu être exécuté
    private async Task<bool> AppelerProgrammeAsync(OdbcConnection cnx, string programme, string[] parametres, int societe, int numero, string cle)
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
                programme, societe, numero, cle);
            return false;
        }
    }
}
