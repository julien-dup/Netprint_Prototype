using System.Data.Odbc;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Modules.SortiesFabrication.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.SortiesFabrication.Donnees;

// =====================================================================
// Modification SSCC (lot SF5), reprise de FEN_ModificationSSCC du WinDev (version des 11-16/11/2026) ; § 5 de l'analyse.
// Lectures : unités (PROD_ENTITE) jointes aux sorties DOS010 par le n° de ligne de fabrication ; parcours de l'unité
// reconstitué depuis ses transferts (A900F, paires A700F S / E des codes AH00F CMORIG = T portant le SSCC en observation).
// Écritures (une transaction sous le verrou de l'OF), par unité :
//   - annulation : entrée A700F « MS » et DOS010 diminuées (supprimées à 0), AB0020 (LAQTEF, LASOLD), PROD_ENTITE remise
//     « déclarée » (supprimée si quantité variable), transferts de l'unité supprimés ;
//   - quantité variable : A700F « MS », DOS010, AB0020, PROD_ENTITE et transferts ajustés.
// Puis AB001.CCQTEF ; après : STOREVNAV de chaque dépôt du parcours. A900F doit être journalisé
// (db/db2/20261204-1000_journalisation_sscc.sql).
// =====================================================================

// Position occupée par une unité : arrivée à une date, quittée à une autre (0 : elle y est toujours)
internal sealed record EtapeUnite(int Depot, string Emplacement, int DateArrivee, int DateDepart);

internal sealed record UniteAModifier(UniteSortie Unite, bool Annuler, decimal Quantite, IReadOnlyList<EtapeUnite> Parcours);

internal sealed record EcritureUnites(int Societe, string Profil, int Numero, string Cle, IReadOnlyList<UniteAModifier> Unites);

internal sealed partial class SortiesFabricationDb2
{
    // Unités de l'OF ; types de stock calculés par l'appelant (fonction de l'article)
    public async Task<List<(UniteSortie Unite, string TypeArticle, string TypeFacturation)>> UnitesAsync(OdbcConnection cnx, int societe,
        int numero, string cle, string article, string? sscc, CancellationToken ct)
    {
        var sql = """
            SELECT a.SFDSAA, a.SFDSMM, a.SFDSJJ, a.SFQTEF, a.SFART, a.SFIND, b.NUMERO_SSCC, b.QUANTITE_EX, b.STATUT, b.DEPOT,
                   COALESCE(c.DLIB, ''), COALESCE(d.ATYPEA, ''), COALESCE(d.ATYFAC, ''), a.SFNFAB, a.SFDOSC, a.SFCLEC, b.EMPLACEMENT,
                   COALESCE(d.AGESTU, ''), a.SFDEP, a.SFEMP
            FROM {b}.DOS010 a
            JOIN {b}.PROD_ENTITE b ON a.RSOC = b.SOCIETE AND a.SFNDOS = b.NUMERO_OF AND a.SFCLEF = b.CLE_OF AND a.SFNFAB = b.NUMERO_LIGNE_FABRICATION
            LEFT JOIN {b}.B100F c ON b.SOCIETE = c.RSOC AND b.DEPOT = c.RDEP AND c.DTAG <> '*'
            LEFT JOIN {b}.SPF010 d ON a.RSOC = d.RSOC AND a.SFART = d.AARTIC AND a.SFIND = d.AINDIC
            WHERE a.RSOC = ? AND a.SFNDOS = ? AND a.SFCLEF = ?
            """;
        var valeurs = new List<object?> { societe, numero, cle };
        if (article.Trim() != "") { sql += " AND a.SFART = ?"; valeurs.Add(article.Trim().ToUpperInvariant()); }
        if (sscc is not null) { sql += " AND b.NUMERO_SSCC = ?"; valeurs.Add(sscc); }
        sql += " ORDER BY a.SFDSAA, a.SFDSMM, a.SFDSJJ, a.SFART, a.SFIND, b.NUMERO_SSCC";

        var unites = new List<(UniteSortie, string, string)>();
        await using var rd = await Lire(cnx, sql, ct, [.. valeurs]);
        while (await rd.ReadAsync(ct))
        {
            var (aa, mm, jj) = (rd.Entier(0), rd.Entier(1), rd.Entier(2));
            var date = ReglesSorties.DateValide(aa * 10000 + mm * 100 + jj) ? new DateOnly(aa, mm, jj) : DateOnly.MinValue;
            unites.Add((new UniteSortie(rd.Texte(6).Trim(), rd.Entier(13), date, rd.Texte(4).Trim(), rd.Texte(5).Trim(), rd.Entier(3),
                rd.Nombre(7), rd.Texte(8).Trim(), rd.Entier(9), rd.Texte(10).Trim(), rd.Texte(16).Trim(), rd.Texte(17).Trim() == "2",
                rd.Entier(18), rd.Texte(19).Trim(), rd.Entier(14), rd.Texte(15), TypeStock: ""), rd.Texte(11), rd.Texte(12)));
        }
        return unites;
    }

    // Parcours de l'unité depuis sa sortie de fabrication (ParcoursSSCC du WinDev) : null si cohérent, sinon le motif du refus
    public async Task<(string? Erreur, List<EtapeUnite> Etapes)> ParcoursUniteAsync(OdbcConnection cnx, int societe, int numero, string cle,
        UniteSortie u, decimal quantite, CancellationToken ct)
    {
        var etapes = new List<EtapeUnite>();
        var lot = Lot(numero, cle);
        var transferts = new List<(int Date, int DepotO, string EmplO, int DepotD, string EmplD, decimal Qte)>();
        try
        {
            // Transferts d'emplacement (A900F)
            await using (var rd = await Lire(cnx, """
                             SELECT TEAA, TEMM, TEJJ, TEDEP, TEEMPO, TEDEP, TEEMPD, TEQTUS FROM {b}.A900F
                             WHERE RSOC = ? AND TEOBS = ? AND TELOT = ? AND TEREF = ? AND TEIND = ?
                             """, ct, societe, u.Sscc, lot, u.Article, u.Indice))
                while (await rd.ReadAsync(ct))
                    transferts.Add((rd.Entier(0) * 10000 + rd.Entier(1) * 100 + rd.Entier(2), rd.Entier(3), rd.Texte(4).Trim(), rd.Entier(5),
                        rd.Texte(6).Trim(), rd.Nombre(7)));

            // Transferts de dépôt (A700F) : la sortie (S) appariée à son entrée (E)
            const string Unite = " s.RSOC = ? AND s.MVOBS = ? AND s.MVLOT = ? AND s.MVREF = ? AND s.MVIND = ?";
            object?[] cleUnite = [societe, u.Sscc, lot, u.Article, u.Indice];
            var paires = 0;
            await using (var rd = await Lire(cnx, """
                             SELECT s.MVAA, s.MVMM, s.MVJJ, s.MVDEP, s.MVEMP, e.MVDEP, e.MVEMP, s.MVQTUS FROM {b}.A700F s
                             JOIN {b}.AH00F h ON h.RSOC = s.RSOC AND h.RCMVT = s.MVCMVT AND h.CMORIG = 'T'
                             JOIN {b}.A700F e ON e.RSOC = s.RSOC AND e.MVCMVT = s.MVCMVT AND e.MVSENS = 'E' AND e.MVOBS = s.MVOBS
                                  AND e.MVLOT = s.MVLOT AND e.MVREF = s.MVREF AND e.MVIND = s.MVIND AND e.MVAA = s.MVAA AND e.MVMM = s.MVMM
                                  AND e.MVJJ = s.MVJJ AND e.MVDEP = s.MVDEPX AND e.MVDEPX = s.MVDEP
                             WHERE s.MVSENS = 'S' AND
                             """ + Unite, ct, cleUnite))
                while (await rd.ReadAsync(ct))
                {
                    transferts.Add((rd.Entier(0) * 10000 + rd.Entier(1) * 100 + rd.Entier(2), rd.Entier(3), rd.Texte(4).Trim(), rd.Entier(5),
                        rd.Texte(6).Trim(), rd.Nombre(7)));
                    paires++;
                }

            // Toutes les lignes de transfert de l'unité forment des paires sortie / entrée
            var lignes = 0;
            await using (var rd = await Lire(cnx, """
                             SELECT COUNT(*) FROM {b}.A700F s JOIN {b}.AH00F h ON h.RSOC = s.RSOC AND h.RCMVT = s.MVCMVT AND h.CMORIG = 'T'
                             WHERE
                             """ + Unite, ct, cleUnite))
                if (await rd.ReadAsync(ct)) lignes = rd.Entier(0);
            if (lignes != paires * 2)
                return ($"transferts de dépôt incomplets au A700F ({lignes} lignes pour {paires} transferts).", etapes);

            // Aucun autre mouvement rattaché au SSCC (seuls les transferts et l'entrée MS de la sortie de l'unité)
            var autres = new List<string>();
            await using (var rd = await Lire(cnx, """
                             SELECT DISTINCT s.MVCMVT FROM {b}.A700F s
                             WHERE s.MVCMVT NOT IN (SELECT RCMVT FROM {b}.AH00F WHERE RSOC = ? AND CMORIG = 'T')
                               AND NOT (s.MVCMVT = 'MS' AND s.MVLIGB = ? AND s.MVAA = ? AND s.MVMM = ? AND s.MVJJ = ?) AND
                             """ + Unite, ct, [societe, u.Sortie, u.Date.Year, u.Date.Month, u.Date.Day, .. cleUnite]))
                while (await rd.ReadAsync(ct)) autres.Add(rd.Texte(0).Trim());
            if (autres.Count > 0)
                return ($"d'autres mouvements de stock (codes {string.Join(", ", autres)}) ont été passés sur cette unité.", etapes);
        }
        catch (OdbcException ex)
        {
            return ($"erreur de lecture des transferts ({ex.Message.Trim()}).", etapes);
        }

        // Enchaînement des transferts depuis la position de sortie de fabrication
        var (depot, emplacement, date) = (u.DepotSortie, u.EmplacementSortie, ReglesSorties.Aaaammjj(u.Date));
        var utilises = new bool[transferts.Count];
        while (true)
        {
            var suivant = -1;
            for (var j = 0; j < transferts.Count; j++)
                if (!utilises[j] && transferts[j].DepotO == depot && transferts[j].EmplO == emplacement && transferts[j].Date >= date
                    && (suivant == -1 || transferts[j].Date < transferts[suivant].Date))
                    suivant = j;
            if (suivant == -1) break;
            etapes.Add(new EtapeUnite(depot, emplacement, date, transferts[suivant].Date));
            utilises[suivant] = true;
            (depot, emplacement, date) = (transferts[suivant].DepotD, transferts[suivant].EmplD, transferts[suivant].Date);
        }
        etapes.Add(new EtapeUnite(depot, emplacement, date, 0));

        for (var j = 0; j < transferts.Count; j++)
        {
            var t = transferts[j];
            if (!utilises[j])
                return ($"un transfert du {Jour(t.Date)} ({t.DepotO}/{t.EmplO} vers {t.DepotD}/{t.EmplD}) ne s'enchaîne pas avec les autres mouvements de l'unité.", etapes);
            if (t.Qte != quantite)
                return ($"la quantité d'un transfert du {Jour(t.Date)} ({t.Qte:#,##0.###}) diffère de celle de l'unité ({quantite:#,##0.###}).", etapes);
        }
        if (depot != u.Depot || emplacement != u.Emplacement)
            return ($"l'unité est en {u.Depot}/{u.Emplacement} mais ses transferts la placent en {depot}/{emplacement} (mouvement non rattaché au SSCC).", etapes);
        return (null, etapes);

        static string Jour(int aaaammjj) => $"{aaaammjj % 100:00}/{aaaammjj / 100 % 100:00}/{aaaammjj / 10000}";
    }

    // CTRPOSEMP sur une position de l'unité (variation négative : diminution)
    public async Task<int> ControlerEmplacementUniteAsync(OdbcConnection cnx, int societe, string typeStock, string article, string indice,
        string lot, EtapeUnite etape, decimal variation, CancellationToken ct)
    {
        var date = ReglesSorties.DateValide(etape.DateArrivee)
            ? new DateOnly(etape.DateArrivee / 10000, etape.DateArrivee / 100 % 100, etape.DateArrivee % 100)
            : DateOnly.MinValue;
        if (date == DateOnly.MinValue) return -1;
        return await ControlerStockAsync(cnx, societe, typeStock, etape.Depot, article, indice, lot, etape.Emplacement, date, variation, ct);
    }

    // ---------- Écritures ----------

    public async Task<List<string>> ModifierUnitesAsync(EcritureUnites e, CancellationToken ct)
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
                    foreach (var u in e.Unites) await ModifierUniteAsync(cnx, tx, e, u, ct);
                    await Executer(cnx, tx, """
                        UPDATE {b}.AB001 h SET CCQTEF = (
                            SELECT COALESCE(SUM(a.SFQTEF), 0) FROM {b}.DOS010 a
                            JOIN {b}.SPF010 s ON a.RSOC = s.RSOC AND a.SFART = s.AARTIC AND a.SFIND = s.AINDIC AND s.ASTK = 'O'
                            WHERE a.RSOC = h.RSOC AND a.SFNDOS = h.RDOSS AND a.SFCLEF = h.CCDCLE)
                        WHERE h.RSOC = ? AND h.RDOSS = ? AND h.CCDCLE = ?
                        """, ct, e.Societe, e.Numero, e.Cle);
                    await tx.CommitAsync(ct);
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None);
                    throw;
                }
            }

            // Recalcul du stock de tous les dépôts occupés par les unités (sortie, intermédiaires, actuel)
            var avertissements = new List<string>();
            foreach (var (typeStock, depot, article, indice) in e.Unites
                         .SelectMany(u => u.Parcours.Select(p => p.Depot).Append(u.Unite.Depot).Append(u.Unite.DepotSortie)
                             .Where(d => d != 0).Select(d => (u.Unite.TypeStock, d, u.Unite.Article, u.Unite.Indice)))
                         .Distinct())
            {
                var parametre = $"{e.Societe:0000}{typeStock,-2}{depot:000}{article,-15}{indice,-2}".PadRight(256);
                if (!await AppelerProgrammeAsync(cnx, "STOREVNAV", [parametre], e.Societe, e.Numero, e.Cle))
                    avertissements.Add($"Recalcul du stock non fait pour l'article {article} (dépôt {depot}) : il se fera au prochain passage.");
            }
            return avertissements.Distinct().ToList();
        }
        finally
        {
            await VerrousApplicatifs.LeverAsync(cnx, Bib, "DOSSIER", cleVerrou, e.Profil, journal);
        }
    }

    private async Task ModifierUniteAsync(OdbcConnection cnx, OdbcTransaction tx, EcritureUnites e, UniteAModifier m, CancellationToken ct)
    {
        var u = m.Unite;
        var lot = Lot(e.Numero, e.Cle);

        // Empreinte : l'unité n'a pas bougé depuis le chargement
        await using (var rd = await Lire(cnx, tx, """
                         SELECT STATUT, QUANTITE_EX, DEPOT, EMPLACEMENT, NUMERO_LIGNE_FABRICATION FROM {b}.PROD_ENTITE
                         WHERE SOCIETE = ? AND NUMERO_SSCC = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
                         """, ct, e.Societe, u.Sscc))
            if (!await rd.ReadAsync(ct) || rd.Texte(0).Trim() != u.Statut || rd.Nombre(1) != u.Quantite || rd.Entier(2) != u.Depot
                || rd.Texte(3).Trim() != u.Emplacement || rd.Entier(4) != u.Sortie)
                throw new SortieRefuseeException($"L'unité {u.Sscc} a changé entre-temps : rechargez l'OF.");

        // Variation de la sortie : − quantité de l'unité (annulation), ou nouvelle − ancienne (quantité variable)
        var variation = m.Annuler ? -u.Quantite : m.Quantite - u.Quantite;

        // Entrée en stock « MS » de la sortie et sortie DOS010 : ajustées, supprimées à 0
        const string CleMs = """
            WHERE RSOC = ? AND MVAA = ? AND MVMM = ? AND MVJJ = ? AND MVDEP = ? AND MVREF = ? AND MVIND = ? AND MVCMVT = 'MS'
              AND MVTSTO = ? AND MVLIGB = ? AND MVLOT = ?
            """;
        object?[] cleMs = [e.Societe, u.Date.Year, u.Date.Month, u.Date.Day, u.DepotSortie, u.Article, u.Indice, u.TypeStock, u.Sortie, lot];
        await Executer(cnx, tx, "UPDATE {b}.A700F SET MVQTUS = MVQTUS + ? " + CleMs, ct, [variation, .. cleMs]);
        await Executer(cnx, tx, "DELETE FROM {b}.A700F " + CleMs + " AND MVQTUS <= 0", ct, cleMs);

        const string CleDos = "WHERE RSOC = ? AND SFNDOS = ? AND SFCLEF = ? AND SFNFAB = ? AND SFART = ? AND SFIND = ?";
        object?[] cleDos = [e.Societe, e.Numero, e.Cle, u.Sortie, u.Article, u.Indice];
        await Executer(cnx, tx, "UPDATE {b}.DOS010 SET SFQTEF = SFQTEF + ? " + CleDos, ct, [variation, .. cleDos]);
        await Executer(cnx, tx, "DELETE FROM {b}.DOS010 " + CleDos + " AND SFQTEF <= 0", ct, cleDos);

        // Article à fabriquer : déjà fabriqué et soldé (WinDev : soldé si le déjà fabriqué reste ≥ à fabriquer)
        await Executer(cnx, tx, """
            UPDATE {b}.AB0020 SET LAQTEF = LAQTEF + ?, LASOLD = CASE WHEN LAQTEF + ? < LAQTEC THEN 'N' ELSE 'O' END
            WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LAART = ? AND LAIND = ? AND LADOSC = ? AND LACLDC = ?
            """, ct, variation, variation, e.Societe, e.Numero, e.Cle, u.Article, u.Indice, u.Commande, u.CleCommande);

        // Unité : remise « déclarée » (supprimée si quantité variable), ou nouvelle quantité
        if (m.Annuler && !u.QuantiteVariable)
            await Executer(cnx, tx, """
                UPDATE {b}.PROD_ENTITE SET STATUT = '0', DATE_HEURE_FABRICATION = NULL, OPERATEUR_FABRICATION = ' ', DEPOT = 0,
                    EMPLACEMENT = ' ', NUMERO_LIGNE_FABRICATION = 0
                WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                """, ct, e.Societe, u.Sscc);
        else if (m.Annuler)
            await Executer(cnx, tx, "DELETE FROM {b}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC = ?", ct, e.Societe, u.Sscc);
        else
            await Executer(cnx, tx, "UPDATE {b}.PROD_ENTITE SET QUANTITE_EX = ? WHERE SOCIETE = ? AND NUMERO_SSCC = ?", ct, m.Quantite, e.Societe, u.Sscc);

        // Transferts de l'unité (TraiteTransfertsSSCC) : supprimés, ou mis à la nouvelle quantité
        const string CleA900 = "WHERE RSOC = ? AND TEOBS = ? AND TELOT = ? AND TEREF = ? AND TEIND = ?";
        const string CleA700 = """
            WHERE RSOC = ? AND MVOBS = ? AND MVLOT = ? AND MVREF = ? AND MVIND = ?
              AND MVCMVT IN (SELECT RCMVT FROM {b}.AH00F WHERE RSOC = ? AND CMORIG = 'T')
            """;
        object?[] cleTransfert = [e.Societe, u.Sscc, lot, u.Article, u.Indice];
        if (m.Annuler)
        {
            await Executer(cnx, tx, "DELETE FROM {b}.A900F " + CleA900, ct, cleTransfert);
            await Executer(cnx, tx, "DELETE FROM {b}.A700F " + CleA700, ct, [.. cleTransfert, e.Societe]);
        }
        else
        {
            await Executer(cnx, tx, "UPDATE {b}.A900F SET TEQTUS = ? " + CleA900, ct, [m.Quantite, .. cleTransfert]);
            await Executer(cnx, tx, "UPDATE {b}.A700F SET MVQTUS = ? " + CleA700, ct, [m.Quantite, .. cleTransfert, e.Societe]);
        }
    }
}
