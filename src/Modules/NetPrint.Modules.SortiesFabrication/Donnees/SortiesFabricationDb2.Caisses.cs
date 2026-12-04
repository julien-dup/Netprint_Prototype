using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.SortiesFabrication.Services;

namespace NetPrint.Modules.SortiesFabrication.Donnees;

// =====================================================================
// Sortie automatique des caisses d'emballage (DOS008.PSAUTO = O, lot SF3), reprise du WinDev SortiesFabrication
// (ValidationCreation, « Creation automatique sortie caisses ») ; docs/analyse-sorties-fabrication.md § 4.6.
// Pour chaque article sorti : la caisse de l'article (SPF010.AMATUC) sort du stock au dépôt principal (STO005.PSDEPP), type de
// stock PSTYPS, sur la réservation de l'OF (AJ002 de la ligne d'article) ; nombre = arrondi supérieur (quantité ÷ emballage par
// × PSCOEF), par répartition pour les mouvements, sur le total de l'article pour la réservation (comme le WinDev).
// Contrôles (WinDev) : code caisse et emballage par de l'article ; date dans la période ouverte de PSTYPS ; stock AK00F de la
// caisse suffisant pour le cumul des articles de la saisie qui ont la même caisse ; CTRPOSSTK et POSSTK.
// Écritures, dans une transaction à part, après celle des sorties : A700F sortie (PSCMVT, réservation, ligne de sortie DOS010),
// A20002 si PSPRA = O, AJ002 (RDQSOR, soldée), AJ001 (soldée quand toutes ses lignes le sont). Puis STOREVNAV de la caisse.
// En erreur (contrôle ou SQL) : les caisses de l'article ne sortent pas, un message le dit, la sortie de fabrication reste
// enregistrée (anomalie A7 gardée comme le WinDev, décision de Julien du 03/12). AJ001, AJ002 et A20002 doivent être
// journalisés (db/db2/20261203-1600_journalisation_caisses.sql).
// =====================================================================

internal sealed partial class SortiesFabricationDb2
{
    // Réservation de la ligne d'article dans le type de stock des caisses (AJ002)
    private sealed record ReservationCaisse(int Reservation, int Ligne, int Sortie, int Reservee);

    private sealed record CaissesArticle(LigneAEcrire Ligne, string Matiere, int Nombre, ReservationCaisse? Reservation);

    // Rend les messages (caisses non sorties) et les caisses sorties (pour STOREVNAV)
    private async Task<(List<string> Messages, List<string> Matieres)> SortirCaissesAsync(OdbcConnection cnx, EcritureSorties e,
        IReadOnlyDictionary<(int Ligne, int Repartition), int> numeros, CancellationToken ct)
    {
        var messages = new List<string>();
        if (e.Parametres.Caisses is not { } c || e.Type1 is not null) return (messages, new List<string>());
        var depot = e.Parametres.DepotPrincipal;

        // ---------- Contrôles, article par article ; cumul des quantités par caisse (tabCaisses du WinDev) ----------
        var cumuls = new Dictionary<int, int>();
        var aSortir = new List<CaissesArticle>();
        foreach (var l in e.Lignes.Where(x => x.Total > 0))
        {
            var ligne = l.Ligne;
            var matiere = $"{ligne.MatiereCaisse:000000}";
            var raisons = new List<string>();
            if (ligne.MatiereCaisse == 0 && ligne.EmballageArticle == 0) raisons.Add("l'article n'a pas de code caisse ni d'emballage par");
            else if (ligne.MatiereCaisse == 0) raisons.Add("l'article n'a pas de code caisse");
            else if (ligne.EmballageArticle == 0) raisons.Add("l'article n'a pas d'emballage par");
            if (c.Debut is { } debut && (l.Date < debut || l.Date > c.Fin))
                raisons.Add($"la date {l.Date:dd/MM/yyyy} est hors période ({c.TypeStock} : {debut:MM/yyyy})");

            var nombre = ReglesSorties.NombreCaisses(l.Total, l.EmballagePar, ligne.EmballageArticle, c.Coefficient);
            ReservationCaisse? reservation = null;
            if (ligne.MatiereCaisse != 0)
            {
                var cumul = cumuls.GetValueOrDefault(ligne.MatiereCaisse) + l.Total;
                cumuls[ligne.MatiereCaisse] = cumul;
                var nombreCumul = ReglesSorties.NombreCaisses(cumul, l.EmballagePar, ligne.EmballageArticle, c.Coefficient);

                decimal? enStock = null;
                await using (var rd = await Lire(cnx, """
                                 SELECT PRQENT FROM {b}.AK00F WHERE RSOC = ? AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ' '
                                 FETCH FIRST 1 ROW ONLY
                                 """, ct, e.Societe, c.TypeStock, depot, matiere))
                    if (await rd.ReadAsync(ct)) enStock = rd.Nombre(0);
                if (enStock is null || nombreCumul > enStock)
                    raisons.Add($"stock de la caisse {matiere} insuffisant ({enStock ?? 0:#,##0} pour {nombreCumul:#,##0})");
                else
                {
                    var (controle, stockALaDate) = await ControlerStockCaisseAsync(cnx, e.Societe, c.TypeStock, depot, matiere, l.Date, -nombreCumul, ct);
                    if (controle == -1) raisons.Add("erreur de la fonction CTRPOSSTK");
                    else if (controle > 0)
                        raisons.Add($"la sortie de la caisse {matiere} provoquerait un stock négatif au {controle % 100:00}/{controle / 100 % 100:00}/{controle / 10000}");
                    else if (stockALaDate is { } stock && stock - nombreCumul < 0)
                        raisons.Add($"la sortie de la caisse {matiere} provoquerait un stock négatif");
                }

                await using (var rd = await Lire(cnx, """
                                 SELECT RDRES, RDLIG, RDQSOR, RDQRES FROM {b}.AJ002
                                 WHERE RSOC = ? AND RDDOS = ? AND RDDCLE = ? AND RDLIG = ? AND RDTSTO = ? FETCH FIRST 1 ROW ONLY
                                 """, ct, e.Societe, e.Numero, e.Cle, ligne.Ligne, c.TypeStock))
                    if (await rd.ReadAsync(ct)) reservation = new ReservationCaisse(rd.Entier(0), rd.Entier(1), rd.Entier(2), rd.Entier(3));

                if (raisons.Count > 0) cumuls[ligne.MatiereCaisse] = cumul - l.Total;   // caisses non sorties : hors du cumul
            }

            if (raisons.Count > 0)
                messages.Add($"Article {ligne.Article} : caisses non sorties, {string.Join(" ; ", raisons)}.");
            else
                aSortir.Add(new CaissesArticle(l, matiere, nombre, reservation));
        }
        if (aSortir.Count == 0) return (messages, new List<string>());

        // ---------- Écritures, dans une transaction à part ----------
        var maintenant = DateTime.Now;
        var dateSaisie = ReglesSorties.Aaaammjj(DateOnly.FromDateTime(maintenant));
        var chrono = maintenant.Hour * 100 + maintenant.Minute;
        try
        {
            await using var tx = cnx.BeginTransaction();
            try
            {
                foreach (var a in aSortir)
                    await EcrireCaissesAsync(cnx, tx, e, c, a, numeros, dateSaisie, chrono, ct);
                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None);
                throw;
            }
        }
        catch (OdbcException ex)
        {
            journal?.LogWarning(ex, "Sorties de fabrication : caisses non sorties (société {Societe}, OF {Numero}/{Cle})",
                e.Societe, e.Numero, e.Cle);
            messages.Add($"Caisses non sorties (erreur de la base : {ex.Message.Trim()}). Les sorties de fabrication sont enregistrées.");
            return (messages, new List<string>());
        }
        return (messages, aSortir.Select(a => a.Matiere).Distinct().ToList());
    }

    private async Task EcrireCaissesAsync(OdbcConnection cnx, OdbcTransaction tx, EcritureSorties e, ParametresCaisses c, CaissesArticle a,
        IReadOnlyDictionary<(int Ligne, int Repartition), int> numeros, int dateSaisie, int chrono, CancellationToken ct)
    {
        var l = a.Ligne;
        var ligne = l.Ligne;
        var r = a.Reservation;
        foreach (var s in l.Sorties.Where(x => x.Quantite > 0))
        {
            var nombre = ReglesSorties.NombreCaisses(s.Quantite, l.EmballagePar, ligne.EmballageArticle, c.Coefficient);

            // Ligne de PRA (A20002) : n° = max + 1 de l'OF, aussi en n° de facture interne du mouvement (WinDev)
            var lignePra = 0;
            if (c.Pra)
                await using (var rd = await Lire(cnx, tx, "SELECT COALESCE(MAX(SLIG), 0) FROM {b}.A20002 WHERE RSOC = ? AND RDOSS = ? AND S2DCLE = ?",
                                 ct, e.Societe, e.Numero, e.Cle))
                    lignePra = (await rd.ReadAsync(ct) ? rd.Entier(0) : 0) + 1;

            await Executer(cnx, tx, """
                INSERT INTO {b}.A700F (RSOC, MVBON, MVAA, MVMM, MVJJ, MVTSTO, MVDEP, MVCMVT, MVSENS, MVDOS, MVDCLE, MVRES, MVRLIG, MVREF,
                    MVQTUS, MVUS, MVPRO, MVLIGB, MVFACI, MVDATS, MVCHRO)
                VALUES (?, ' ', ?, ?, ?, ?, ?, ?, 'S', ?, ?, ?, ?, ?, ?, 'UN', ?, ?, ?, ?, ?)
                """, ct, e.Societe, l.Date.Year, l.Date.Month, l.Date.Day, c.TypeStock, e.Parametres.DepotPrincipal, c.CodeMouvement,
                e.Numero, e.Cle, r?.Reservation ?? 0, r?.Ligne ?? 0, a.Matiere, nombre, e.Profil,
                numeros.GetValueOrDefault((ligne.Ligne, s.Repartition)), lignePra, dateSaisie, chrono);

            if (c.Pra)
                await Executer(cnx, tx, """
                    INSERT INTO {b}.A20002 (RSOC, RDOSS, S2DCLE, S2REF, S2AA, S2MM, S2JJ, S2PROV, S2FRN, S2NOM, S2FAMI, S2SFAM, S2QSOS,
                        S2QRES, S2VAL, S2PUS, S2US, S2OR, SLIG, MVDATS, MVCHRO)
                    VALUES (?, ?, ?, ?, ?, ?, ?, 'S', 0, ?, ?, ?, ?, 0, 0, 0, 'UN', 'S', ?, ?, ?)
                    """, ct, e.Societe, e.Numero, e.Cle, a.Matiere, l.Date.Year, l.Date.Month, l.Date.Day, ligne.NomMatiere.Trim(),
                    ligne.FamilleMatiere, ligne.SousFamilleMatiere, nombre, lignePra, dateSaisie, chrono);
        }

        // Réservation : quantité sortie (total de l'article), ligne soldée, réservation soldée quand toutes ses lignes le sont
        if (r is null) return;
        var ligneSoldee = r.Sortie + a.Nombre >= r.Reservee;
        await Executer(cnx, tx, "UPDATE {b}.AJ002 SET RDQSOR = RDQSOR + ?, RDSOLD = ? WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?",
            ct, a.Nombre, ligneSoldee ? "S" : " ", e.Societe, r.Reservation, r.Ligne);
        var soldee = ligneSoldee;
        if (soldee)
            await using (var rd = await Lire(cnx, tx, "SELECT 1 FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ? AND RDSOLD = ' ' FETCH FIRST 1 ROW ONLY",
                             ct, e.Societe, r.Reservation))
                soldee = !await rd.ReadAsync(ct);
        await Executer(cnx, tx, "UPDATE {b}.AJ001 SET RESOLD = ? WHERE RSOC = ? AND RERES = ?", ct, soldee ? "S" : " ", e.Societe, r.Reservation);
    }

    // CTRPOSSTK (0 = possible, sinon date AAAAMMJJ du stock négatif, -1 = erreur) puis POSSTK (stock à la date ; null si la
    // fonction n'a pas pu être appelée : CTRPOSSTK, qui contrôle toute la chronologie, suffit alors)
    private async Task<(int Controle, decimal? Stock)> ControlerStockCaisseAsync(OdbcConnection cnx, int societe, string typeStock, int depot,
        string matiere, DateOnly date, decimal variation, CancellationToken ct)
    {
        const string Debut = """
            CAST(? AS NUMERIC(4, 0)), CAST(? AS CHAR(2)), CAST(? AS NUMERIC(3, 0)), CAST(? AS CHAR(15)), CAST(? AS CHAR(2)),
            CAST(? AS CHAR(6)), CAST(? AS NUMERIC(8, 0))
            """;
        var aaaammjj = ReglesSorties.Aaaammjj(date);
        var controle = -1;
        try
        {
            await using var rd = await Lire(cnx, $"SELECT {{b}}.CTRPOSSTK({Debut}, CAST(? AS NUMERIC(11, 3))) FROM SYSIBM.SYSDUMMY1", ct,
                societe, typeStock, depot, matiere, " ", " ", aaaammjj, variation);
            if (await rd.ReadAsync(ct)) controle = rd.Entier(0);
        }
        catch (OdbcException ex)
        {
            journal?.LogWarning(ex, "Sorties de fabrication : CTRPOSSTK de la caisse {Matiere} en erreur", matiere);
            return (-1, null);
        }
        try
        {
            await using var rd = await Lire(cnx, $"SELECT {{b}}.POSSTK({Debut}) FROM SYSIBM.SYSDUMMY1", ct,
                societe, typeStock, depot, matiere, " ", " ", aaaammjj);
            return (controle, await rd.ReadAsync(ct) ? rd.Nombre(0) : null);
        }
        catch (OdbcException ex)
        {
            journal?.LogWarning(ex, "Sorties de fabrication : POSSTK de la caisse {Matiere} en erreur", matiere);
            return (controle, null);
        }
    }
}
