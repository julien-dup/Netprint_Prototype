using System.Data.Odbc;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Stock;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Réservation de la matière d'emballage d'une répartition (DOSREP R12, lot P6f), dans la transaction de la répartition, quand la
// société ne l'ignore pas (DOS005.PIGNOR ≠ O) :
//   - une seule réservation par dossier, n° ABREPE.LRRESM, pris au compteur « RV » à la 1re validation puis gardé ;
//   - en-tête AJ001 créé s'il manque (type de stock DOS008.PSTYPS, sinon STO005.PSTYPM ; dépôt principal ; date du jour), REEDIT = N ;
//   - une ligne AJ002 par ligne de répartition (RDLIG = LALIG) : une ligne entamée (sorti ≠ 0) ou soldée n'est pas touchée ; sinon
//     elle est réécrite si la matière UC est renseignée (≠ 0 et ≠ 999999) : quantité = caisses (quantité / emballage, au supérieur)
//     + 5, ou les caisses seules si DOS008.PSAUTO = O ; date probable = date de livraison du dossier ;
//   - position de stock créée si elle manque (période du type de stock), puis réservé recalculé en natif (STOCK03) sur les
//     positions touchées (le RPG recalculait tout le dépôt).
// =====================================================================
internal static class ReservationEmballageDb2
{
    public const int Marge = 5;

    // Caisses d'une ligne (CalcDet) : quantité / emballage, arrondi au supérieur ; 0 sans emballage ni matière
    internal static long Caisses(long quantite, int emballage, int matiere) =>
        emballage > 0 && matiere is not (0 or RepartitionDossierService.MatiereIgnoree) ? (quantite + emballage - 1) / emballage : 0;

    internal static decimal QuantiteReservee(long caisses, bool sortieParCaisse) => caisses + (sortieParCaisse ? 0 : Marge);

    public static async Task ReserverAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        IReadOnlyList<LigneRepartition> lignes, DateTime maintenant, CancellationToken ct)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        // Paramètres : dépôt principal et type de stock matières (STO005), type des réservations et sortie par caisse (DOS008)
        int depot = 0;
        string typeMatieres = "", typeReservation = "";
        var sortieParCaisse = false;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PSDEPP, TRIM(PSTYPM) FROM {b}.STO005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (depot, typeMatieres) = (rd.Entier(0), rd.Texte(1));
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT TRIM(PSTYPS), PSAUTO FROM {b}.DOS008 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (typeReservation, sortieParCaisse) = (rd.Texte(0), rd.Texte(1) == "O");
        var type = typeReservation != "" ? typeReservation : typeMatieres;
        if (type == "")
            throw new RegleMetierException("Type de stock des réservations d'emballage non paramétré (DOS008.PSTYPS ou STO005.PSTYPM).");

        // Dossier : date de livraison (date probable), client
        int livraison = 0, gen = 0, cli = 0;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT CCDTLA * 10000 + CCDTLM * 100 + CCDTLJ, RGEN, RCLI FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) (livraison, gen, cli) = (rd.Entier(0), rd.Entier(1), rd.Entier(2));
        var dateProbable = BaseDb2.DateAAAAMMJJ(livraison);

        // N° de réservation du dossier
        var reservation = 0;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT LRRESM FROM {b}.ABREPE WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?", ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) reservation = rd.Entier(0);
        // Aucune matière à réserver et pas encore de réservation : pas de n° « RV » consommé ni d'en-tête vide
        if (reservation == 0 && lignes.All(l => l.MatiereUc is 0 or RepartitionDossierService.MatiereIgnoree)) return;
        if (reservation == 0)
        {
            reservation = await ReservationsDossierDb2.NumeroAsync(cnx, tx, b, societe, ct);
            await Executer($"UPDATE {b}.ABREPE SET LRRESM = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?", reservation, societe, numero, cle);
        }
        if (await Executer($"UPDATE {b}.AJ001 SET REEDIT = 'N' WHERE RSOC = ? AND RERES = ?", societe, reservation) == 0)
            await Executer($"""
                INSERT INTO {b}.AJ001 (RSOC, RERES, RETSTO, REDEP, REEDIT, REAA, REMM, REJJ, REAAPR, REMMPR, REJJPR, REDOS, REDCLE, RESOLD, REGEN, RECLI)
                VALUES (?, ?, ?, ?, 'N', ?, ?, ?, 0, 0, 0, ?, ?, ' ', ?, ?)
                """, societe, reservation, type, depot, maintenant.Year, maintenant.Month, maintenant.Day, numero, cle, gen, cli);

        // Lignes actuelles de la réservation
        var existantes = new Dictionary<int, (string Reference, bool Figee)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT RDLIG, TRIM(RDREF), RDQSOR, RDSOLD FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ?
            """, ct, societe, reservation))
            while (await rd.ReadAsync(ct)) existantes[rd.Entier(0)] = (rd.Texte(1), rd.Nombre(2) != 0 || rd.Texte(3) == "S");

        var positions = new HashSet<PositionStock>();
        var references = lignes.Where(l => l.MatiereUc is not (0 or RepartitionDossierService.MatiereIgnoree)).Select(l => $"{l.MatiereUc:000000}");
        var caracteristiques = await ReservationsDossierDb2.CaracteristiquesAsync(cnx, tx, b, societe, "M", references, ct);
        foreach (var l in lignes)
        {
            if (existantes.TryGetValue(l.Ligne, out var e))
            {
                if (e.Figee) continue;                                                     // entamée ou soldée : gardée telle quelle
                await Executer($"DELETE FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?", societe, reservation, l.Ligne);
                positions.Add(new PositionStock(type, depot, e.Reference, ""));
            }
            if (l.MatiereUc is 0 or RepartitionDossierService.MatiereIgnoree) continue;
            var reference = $"{l.MatiereUc:000000}";
            var c = caracteristiques[reference];
            await TablesDb2.InsererAsync(cnx, tx, b, "AJ002", new Dictionary<string, object?>
            {
                ["RSOC"] = societe, ["RDRES"] = reservation, ["RDLIG"] = l.Ligne, ["RDTSTO"] = type, ["RDDEP"] = depot,
                ["RDAAPR"] = dateProbable?.Year ?? 0, ["RDMMPR"] = dateProbable?.Month ?? 0, ["RDJJPR"] = dateProbable?.Day ?? 0, ["RDEDIT"] = " ",
                ["RDDOS"] = numero, ["RDDCLE"] = cle, ["RDDLIG"] = 0, ["RDREF"] = reference, ["RDLOT"] = " ",
                ["RDQRES"] = QuantiteReservee(Caisses(l.Quantite, l.EmballagePar, l.MatiereUc), sortieParCaisse),
                ["RDQSOR"] = 0m, ["RDQRML"] = 0m, ["RDQRUN"] = 0m, ["RDSOLD"] = " ", ["RDIND"] = " ", ["RDOBS"] = " ",
                ["RDUS"] = c.Unite, ["RDFAM"] = c.Famille, ["RDSFAM"] = c.SousFamille, ["RDSORT"] = c.Sorte, ["RDSSOR"] = c.SousSorte, ["RDFB"] = c.FeuilleOuBobine,
                ["RDBCK"] = c.Bck, ["RDGRAM"] = c.Grammage, ["RDCOLO"] = c.Coloris, ["RDLARG"] = c.Largeur, ["RDHAUT"] = c.Hauteur,
            }, ct);
            var position = new PositionStock(type, depot, reference, "");
            positions.Add(position);
            // Position de stock créée si elle manque (période du type de stock), comme DOSREP
            await Executer($"""
                INSERT INTO {b}.AK00F (RSOC, PRTSTO, PRDEP, PRREF, PRIND, PRFAM, PRSFAM, PRPERI)
                SELECT CAST(? AS NUMERIC(4, 0)), CAST(? AS CHAR(2)), CAST(? AS NUMERIC(3, 0)), CAST(? AS CHAR(15)), ' ', CAST(? AS VARCHAR(10)), CAST(? AS VARCHAR(10)),
                       COALESCE((SELECT t.TSAA * 100 + t.TSMM FROM {b}.AG00F t WHERE t.RSOC = ? AND t.TSTSTO = ?), 0)
                FROM SYSIBM.SYSDUMMY1
                WHERE NOT EXISTS (SELECT 1 FROM {b}.AK00F k WHERE k.RSOC = ? AND k.PRTSTO = ? AND k.PRDEP = ? AND k.PRREF = ? AND k.PRIND = ' ')
                """, societe, type, depot, reference, c.Famille, c.SousFamille, societe, type, societe, type, depot, reference);
        }
        // Lignes de réservation dont l'article n'est plus dans la répartition : gardées (le RPG ne les supprimait pas)
        await ReservationsDossierDb2.RecalculerAsync(cnx, tx, b, societe, positions, ct);
    }
}
