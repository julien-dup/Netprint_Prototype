using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Stock;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Réservations de stock d'un dossier (AJ001 / AJ002 ; lignes du dossier AB003 / AB002 ; papier B7000F, matière C000F ; position
// AK00F) : lectures, préparation depuis le dossier, enregistrement en une transaction (lot P6d)
internal sealed class ReservationsDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private sealed record ParametresStock(int DepotPrincipal, IReadOnlyList<TypeStockReservation> Types, Dictionary<string, string> FeuilleOuBobine);

    private static async Task<ParametresStock> ParametresAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, CancellationToken ct)
    {
        var depot = 0;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PSDEPP FROM {b}.STO005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) depot = rd.Entier(0);
        var types = new List<TypeStockReservation>();
        var foub = new Dictionary<string, string>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT TSTSTO, TSLIB, TSPOUM, TSFOUB FROM {b}.AG00F WHERE RSOC = ? AND TSPOUM IN ('P', 'M') AND TSTAG <> '*' ORDER BY TSPOUM DESC, TSTSTO
            """, ct, societe))
            while (await rd.ReadAsync(ct))
            {
                types.Add(new TypeStockReservation(rd.Texte(0), rd.Texte(1), rd.Texte(2)));
                foub[rd.Texte(0)] = rd.Texte(3);
            }
        return new ParametresStock(depot, types, foub);
    }

    public async Task<ReservationsDossierLues?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        string designation;
        bool solde;
        DateOnly? livraison;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCDES1, a.CCTAGS, a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (designation, solde, livraison) = (rd.Texte(0), rd.Texte(1) != "", BaseDb2.DateAAAAMMJJ(rd.Entier(2)));
        }
        var p = await ParametresAsync(cnx, null, b, societe, ct);
        return new ReservationsDossierLues(numero, cle, designation, solde, false, false, false, p.Types, p.DepotPrincipal, livraison,
            await ReservationsAsync(cnx, null, b, societe, numero, cle, null, ct));
    }

    // Réservations du dossier (toutes, ou une seule), lignes triées par n°, avec désignation, unité et disponible
    private static async Task<List<Reservation>> ReservationsAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        int? seule, CancellationToken ct)
    {
        var entetes = new List<(int Numero, string Type, string Nature, int Depot, DateOnly? Le, DateOnly? Utilisation, bool Soldee)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT e.RERES, e.RETSTO, COALESCE(t.TSPOUM, ''), e.REDEP, e.REAA * 10000 + e.REMM * 100 + e.REJJ, e.REAAPR * 10000 + e.REMMPR * 100 + e.REJJPR,
                   e.RESOLD
            FROM {b}.AJ001 e LEFT OUTER JOIN {b}.AG00F t ON t.RSOC = e.RSOC AND t.TSTSTO = e.RETSTO
            WHERE e.RSOC = ? AND e.REDOS = ? AND e.REDCLE = ? {(seule is null ? "" : "AND e.RERES = ?")} ORDER BY e.RERES DESC
            """, ct, seule is null ? [societe, numero, cle] : [societe, numero, cle, seule]))
            while (await rd.ReadAsync(ct))
                entetes.Add((rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Entier(3), BaseDb2.DateAAAAMMJJ(rd.Entier(4)), BaseDb2.DateAAAAMMJJ(rd.Entier(5)),
                    rd.Texte(6) is "S" or "O"));
        var resultat = new List<Reservation>();
        foreach (var e in entetes)
        {
            var lignes = new List<LigneReservation>();
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT l.RDLIG, TRIM(l.RDREF), l.RDQRES, l.RDQSOR, l.RDDEP, l.RDOBS, l.RDSOLD, l.RDDLIG, l.RDUS,
                       COALESCE(TRIM(p.FSORTE) || ' ' || TRIM(p.FSSORT) || ' ' || TRIM(CHAR(p.FGRAMM)) || ' g ' ||
                                CASE WHEN p.FEUBOB = 'F' THEN TRIM(CHAR(p.FLAIZE)) || ' × ' || TRIM(CHAR(p.FHAUT)) ELSE 'laize ' || TRIM(CHAR(p.FLAIZE)) END, TRIM(m.GNOM), ''),
                       k.PRQENT - k.PRQRES
                FROM {b}.AJ002 l
                LEFT OUTER JOIN {b}.B7000F p ON ? = 'P' AND p.RSOC = l.RSOC AND DIGITS(p.RPAPIE) = TRIM(l.RDREF)
                LEFT OUTER JOIN {b}.C000F m ON ? = 'M' AND m.RSOC = l.RSOC AND DIGITS(m.RMATIE) = TRIM(l.RDREF)
                LEFT OUTER JOIN {b}.AK00F k ON k.RSOC = l.RSOC AND k.PRTSTO = l.RDTSTO AND k.PRDEP = CASE WHEN l.RDDEP <> 0 THEN l.RDDEP ELSE ? END
                     AND k.PRREF = l.RDREF AND k.PRIND = l.RDIND
                WHERE l.RSOC = ? AND l.RDRES = ? ORDER BY l.RDLIG
                """, ct, e.Nature, e.Nature, e.Depot, societe, e.Numero))
                while (await rd.ReadAsync(ct))
                    lignes.Add(new LigneReservation
                    {
                        Ligne = rd.Entier(0), Reference = rd.Texte(1), Quantite = rd.Nombre(2), Sortie = rd.Nombre(3),
                        Depot = rd.Entier(4) is var d && d != 0 && d != e.Depot ? d : null, Observation = rd.Texte(5), Soldee = rd.Texte(6) == "S",
                        LigneDossier = rd.Entier(7), Unite = rd.Texte(8), Designation = rd.Texte(9), Disponible = rd.IsDBNull(10) ? null : rd.Nombre(10),
                    });
            var r = new Reservation(e.Numero, e.Type, e.Nature, e.Depot, e.Le, e.Utilisation, e.Soldee, lignes, "");
            resultat.Add(r with { Empreinte = ReservationsDossierService.Empreinte(r) });
        }
        return resultat;
    }

    // Une réservation du dossier, relue dans la transaction
    internal static async Task<Reservation> ReservationAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        int reservation, CancellationToken ct) =>
        (await ReservationsAsync(cnx, tx, b, societe, numero, cle, reservation, ct)).SingleOrDefault()
        ?? throw new RegleMetierException($"La réservation {reservation} n'existe plus.");

    // Nouvelle réservation depuis les lignes à réserver du dossier (papier AB003, matière AB002) ; null si type inconnu ou dossier
    // inaccessible
    public async Task<ReservationSaisie?> PreparerAsync(int societe, int numero, string cle, string typeStock, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var p = await ParametresAsync(cnx, null, b, societe, ct);
        if (p.Types.FirstOrDefault(t => t.Code == typeStock) is not { } type) return null;
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        DateOnly? livraison;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCDTLA * 10000 + a.CCDTLM * 100 + a.CCDTLJ FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            livraison = BaseDb2.DateAAAAMMJJ(rd.Entier(0));
        }
        // Date d'utilisation proposée : la livraison, ou aujourd'hui si elle est passée (revue du 17/11 : une date passée était
        // ensuite refusée à l'enregistrement)
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        var saisie = new ReservationSaisie
        {
            TypeStock = type.Code, Nature = type.Nature, Depot = p.DepotPrincipal,
            DateUtilisation = livraison is { } l && l >= aujourdhui ? l : aujourdhui,
        };
        var sql = type.Nature == "P"
            ? $"""
              SELECT DIGITS(e.F3PAP), CASE WHEN f.FSUS = e.F3US THEN e.F3QTE * (100 + a.CCTOLP) / 100 ELSE e.F3QTE END, e.F3LIG, f.FSUS,
                     TRIM(f.FSORTE) || ' ' || TRIM(f.FSSORT) || ' ' || TRIM(CHAR(f.FGRAMM)) || ' g ' ||
                     CASE WHEN f.FEUBOB = 'F' THEN TRIM(CHAR(f.FLAIZE)) || ' × ' || TRIM(CHAR(f.FHAUT)) ELSE 'laize ' || TRIM(CHAR(f.FLAIZE)) END,
                     CASE WHEN f.FTSTO IN (' ', ?) THEN 0 ELSE 1 END, CASE WHEN f.FSUS <> e.F3US THEN 1 ELSE 0 END, e.F3US
              FROM {b}.AB003 e
              JOIN {b}.AB001 a ON a.RSOC = e.RSOC AND a.RDOSS = e.RDOSS AND a.CCDCLE = e.F3DCLE
              JOIN {b}.B7000F f ON f.RSOC = e.RSOC AND f.RPAPIE = e.F3PAP AND f.FTAG <> '*'
              WHERE e.RSOC = ? AND e.RDOSS = ? AND e.F3DCLE = ? AND e.F3WRES = 'O' AND e.F3PAP NOT IN (0, 999999) AND e.F3FOUB = ?
                AND e.F3TSTO IN (' ', ?)
              ORDER BY e.F3LIG
              """
            : $"""
              SELECT DIGITS(m.F2MAT), m.F2QTE, m.F2LIG, c.GUS, TRIM(c.GNOM), CASE WHEN c.GTSTO IN (' ', ?) THEN 0 ELSE 1 END, 0, ' '
              FROM {b}.AB002 m JOIN {b}.C000F c ON c.RSOC = m.RSOC AND c.RMATIE = m.F2MAT AND c.GTAG <> '*'
              WHERE m.RSOC = ? AND m.RDOSS = ? AND m.F2DCLE = ? AND m.F2WRES = 'O' AND m.F2LTXT <> 'O' AND c.GSTK = 'O' AND m.F2TSTO IN (' ', ?)
              ORDER BY m.F2LIG
              """;
        object?[] valeurs = type.Nature == "P"
            ? [type.Code, societe, numero, cle, p.FeuilleOuBobine.GetValueOrDefault(type.Code, ""), type.Code]
            : [type.Code, societe, numero, cle, type.Code];
        await using (var rd = await Db2Production.Lire(cnx, null, sql, ct, valeurs))
            while (await rd.ReadAsync(ct))
                saisie.Lignes.Add(new LigneReservation
                {
                    Reference = rd.Texte(0), Quantite = Math.Round(rd.Nombre(1), 3, MidpointRounding.AwayFromZero), LigneDossier = rd.Entier(2),
                    Unite = rd.Texte(3), Designation = rd.Texte(4),
                    // Signalé dès le chargement, comme le WinDev (refusé à l'enregistrement)
                    Alerte = string.Join(" ", new[]
                    {
                        rd.Entier(5) == 1 ? (type.Nature == "P" ? "Papier d'un autre type de stock." : "Matière d'un autre type de stock.") : "",
                        // Quantité de l'élément pas convertie dans l'unité de stock du papier (David, 17/11 : prévenir)
                        rd.Entier(6) == 1 ? $"Quantité de l'élément en {rd.Texte(7)} non convertie en {rd.Texte(3)} : vérifiez-la." : "",
                    }.Where(a => a != "")),
                });
        return saisie;
    }

    // Référence de chaque ligne : connue, compatible avec le type de stock (papier : FTSTO vide ou égal, feuille / bobine du type ;
    // matière : GTSTO vide ou égal), désignation et unité de stock
    public async Task<IReadOnlyList<ReferenceReservation>> VerifierAsync(int societe, ReservationSaisie s, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var foub = (await ParametresAsync(cnx, null, b, societe, ct)).FeuilleOuBobine.GetValueOrDefault(s.TypeStock, "");
        var cache = new Dictionary<string, ReferenceReservation>();
        var refs = new List<ReferenceReservation>();
        foreach (var l in s.Lignes)
        {
            if (!int.TryParse(l.Reference, out var code) || code <= 0 || code > 999_999)
            {
                refs.Add(new ReferenceReservation(false, false, "", ""));
                continue;
            }
            if (!cache.TryGetValue(l.Reference, out var r))
            {
                r = new ReferenceReservation(false, false, "", "");
                var sql = s.Nature == "P"
                    ? $"""
                      SELECT CASE WHEN FTSTO IN (' ', ?) AND FEUBOB = ? THEN 1 ELSE 0 END, FSUS,
                             TRIM(FSORTE) || ' ' || TRIM(FSSORT) || ' ' || TRIM(CHAR(FGRAMM)) || ' g'
                      FROM {b}.B7000F WHERE RSOC = ? AND RPAPIE = ? AND FTAG <> '*'
                      """
                    : $"SELECT CASE WHEN GTSTO IN (' ', ?) THEN 1 ELSE 0 END, GUS, TRIM(GNOM) FROM {b}.C000F WHERE RSOC = ? AND RMATIE = ? AND GTAG <> '*'";
                object?[] v = s.Nature == "P" ? [s.TypeStock, foub, societe, code] : [s.TypeStock, societe, code];
                await using (var rd = await Db2Production.Lire(cnx, null, sql, ct, v))
                    if (await rd.ReadAsync(ct)) r = new ReferenceReservation(true, rd.Entier(0) == 1, rd.Texte(2), rd.Texte(1));
                cache[l.Reference] = r;
            }
            refs.Add(r);
        }
        return refs;
    }

    public async Task<ResultatReservation> EnregistrerAsync(int societe, string profil, int numero, string cle, ReservationSaisie s,
        Func<Reservation, string> empreinteDe, int? representant, CancellationToken ct)
    {
        ResultatReservation? resultat = null;
        await Db2Production.EnTransactionAsync(config, async (cnx, tx) =>
            resultat = await EnregistrerDansAsync(cnx, tx, Bib, societe, numero, cle, s, empreinteDe, DateTime.Now, ct, representant), ct);
        return resultat!;
    }

    internal static async Task<ResultatReservation> EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero,
        string cle, ReservationSaisie s, Func<Reservation, string> empreinteDe, DateTime maintenant, CancellationToken ct, int? representant = null)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        var dossier = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "ses réservations ne peuvent plus être modifiées", ct);
        var parametres = await ParametresAsync(cnx, tx, b, societe, ct);
        // En modification, le type de stock est celui de la réservation enregistrée (pas celui envoyé par l'écran)
        Reservation? enregistree = s.Numero == 0 ? null : await ReservationAsync(cnx, tx, b, societe, numero, cle, s.Numero, ct);
        var codeType = enregistree?.TypeStock ?? s.TypeStock;
        var type = parametres.Types.FirstOrDefault(t => t.Code == codeType)
                   ?? throw new RegleMetierException("Type de stock inconnu (papier ou matière).");
        var utilisation = s.DateUtilisation!.Value;
        var positions = new HashSet<PositionStock>();
        var caracteristiques = await CaracteristiquesAsync(cnx, tx, b, societe, type.Nature, s.Lignes.Select(l => l.Reference), ct);

        int reservation;
        Reservation? avant = null;
        if (s.Numero == 0)
        {
            reservation = await NumeroAsync(cnx, tx, b, societe, ct);
            await Executer($"""
                INSERT INTO {b}.AJ001 (RSOC, RERES, RETSTO, REDEP, REEDIT, REAA, REMM, REJJ, REAAPR, REMMPR, REJJPR, REDOS, REDCLE, RESOLD, REGEN, RECLI)
                VALUES (?, ?, ?, ?, ' ', ?, ?, ?, ?, ?, ?, ?, ?, ' ', ?, ?)
                """, societe, reservation, type.Code, s.Depot, maintenant.Year, maintenant.Month, maintenant.Day, utilisation.Year, utilisation.Month,
                utilisation.Day, numero, cle, dossier.CompteGeneral, dossier.CompteClient);
        }
        else
        {
            reservation = s.Numero;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT RERES FROM {b}.AJ001 WHERE RSOC = ? AND RERES = ? AND REDOS = ? AND REDCLE = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
                """, ct, societe, reservation, numero, cle))
                if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"La réservation {reservation} n'existe plus.");
            avant = (await ReservationsAsync(cnx, tx, b, societe, numero, cle, reservation, ct)).Single();
            if (empreinteDe(avant) != s.Empreinte)
                throw new RegleMetierException("La réservation a été modifiée par un autre utilisateur depuis son ouverture : rechargez le dossier.");
            if (avant.Soldee) throw new RegleMetierException("La réservation est soldée.");
            await Executer($"UPDATE {b}.AJ001 SET REAAPR = ?, REMMPR = ?, REJJPR = ? WHERE RSOC = ? AND RERES = ?",
                utilisation.Year, utilisation.Month, utilisation.Day, societe, reservation);
            foreach (var l in avant.Lignes) positions.Add(Position(type.Code, l.Depot ?? avant.Depot, l.Reference));

            // Lignes retirées : pas si déjà sorties ; la ligne du dossier redevient à réserver
            var gardees = s.Lignes.Where(l => l.Ligne > 0).Select(l => l.Ligne).ToHashSet();
            foreach (var retiree in avant.Lignes.Where(l => !gardees.Contains(l.Ligne)))
            {
                if (retiree.Sortie > 0 || retiree.Soldee)
                    throw new RegleMetierException($"La ligne {retiree.Ligne} est soldée ou des quantités ont déjà été utilisées : suppression impossible.");
                await Executer($"DELETE FROM {b}.AJ002 WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?", societe, reservation, retiree.Ligne);
                await DelierAsync(cnx, tx, b, societe, numero, cle, type.Nature, reservation, retiree.LigneDossier, ct);
            }
        }

        var lues = avant?.Lignes.ToDictionary(l => l.Ligne) ?? [];
        var suivant = lues.Keys.DefaultIfEmpty(0).Max();
        foreach (var l in s.Lignes)
        {
            var depot = l.Depot ?? s.Depot;
            positions.Add(Position(type.Code, depot, l.Reference));
            if (l.Ligne > 0 && lues.TryGetValue(l.Ligne, out var ancienne))
            {
                if (ancienne.Sortie > 0 && ancienne.Reference != l.Reference)
                    throw new RegleMetierException($"La ligne {l.Ligne} a déjà été utilisée : sa référence ne se modifie plus.");
                // Autre référence : la ligne du dossier ne correspond plus, elle redevient à réserver
                if (ancienne.Reference != l.Reference && ancienne.LigneDossier > 0)
                {
                    await DelierAsync(cnx, tx, b, societe, numero, cle, type.Nature, reservation, ancienne.LigneDossier, ct);
                    await Executer($"UPDATE {b}.AJ002 SET RDDLIG = 0 WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?", societe, reservation, l.Ligne);
                }
                var c = caracteristiques[l.Reference];
                await Executer($"""
                    UPDATE {b}.AJ002 SET RDREF = ?, RDQRES = ?, RDDEP = ?, RDOBS = ?, RDSOLD = ?, RDAAPR = ?, RDMMPR = ?, RDJJPR = ?, RDUS = ?,
                        RDFAM = ?, RDSFAM = ?, RDSORT = ?, RDSSOR = ?, RDFB = ?, RDBCK = ?, RDGRAM = ?, RDCOLO = ?, RDLARG = ?, RDHAUT = ?
                    WHERE RSOC = ? AND RDRES = ? AND RDLIG = ?
                    """, [l.Reference, l.Quantite, depot, Blanc(l.Observation), l.Soldee ? "S" : " ", utilisation.Year, utilisation.Month, utilisation.Day,
                        .. c.Valeurs(), societe, reservation, l.Ligne]);
            }
            else
            {
                if (++suivant > 999) throw new RegleMetierException("Une réservation a au plus 999 lignes.");
                var c = caracteristiques[l.Reference];
                await TablesDb2.InsererAsync(cnx, tx, b, "AJ002", new Dictionary<string, object?>
                {
                    ["RSOC"] = societe, ["RDRES"] = reservation, ["RDLIG"] = suivant, ["RDTSTO"] = type.Code, ["RDDEP"] = depot,
                    ["RDAAPR"] = utilisation.Year, ["RDMMPR"] = utilisation.Month, ["RDJJPR"] = utilisation.Day, ["RDEDIT"] = " ",
                    ["RDDOS"] = numero, ["RDDCLE"] = cle, ["RDDLIG"] = l.LigneDossier, ["RDREF"] = l.Reference, ["RDLOT"] = " ", ["RDQRES"] = l.Quantite,
                    ["RDQSOR"] = 0m, ["RDQRML"] = 0m, ["RDQRUN"] = 0m, ["RDSOLD"] = l.Soldee ? "S" : " ", ["RDIND"] = " ", ["RDOBS"] = Blanc(l.Observation),
                    ["RDUS"] = c.Unite, ["RDFAM"] = c.Famille, ["RDSFAM"] = c.SousFamille, ["RDSORT"] = c.Sorte, ["RDSSOR"] = c.SousSorte, ["RDFB"] = c.FeuilleOuBobine,
                    ["RDBCK"] = c.Bck, ["RDGRAM"] = c.Grammage, ["RDCOLO"] = c.Coloris, ["RDLARG"] = c.Largeur, ["RDHAUT"] = c.Hauteur,
                }, ct);
                // Ligne du dossier réservée, si elle est encore à réserver (revue du 17/11 : deux réservations préparées en même temps
                // réservaient deux fois la même ligne ; le verrou du dossier pris plus haut rend ce contrôle sûr)
                if (l.LigneDossier > 0
                    && await Executer(type.Nature == "P"
                        ? $"UPDATE {b}.AB003 SET F3RES = ?, F3WRES = 'N', F3AARE = ?, F3MMRE = ?, F3JJRE = ? WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ? AND F3RES = 0 AND F3WRES = 'O'"
                        : $"UPDATE {b}.AB002 SET F2RES = ?, F2WRES = 'N', F2AARE = ?, F2MMRE = ?, F2JJRE = ? WHERE RSOC = ? AND RDOSS = ? AND F2DCLE = ? AND F2LIG = ? AND F2RES = 0 AND F2WRES = 'O'",
                        reservation, utilisation.Year, utilisation.Month, utilisation.Day, societe, numero, cle, l.LigneDossier) == 0)
                    throw new RegleMetierException($"La ligne {l.LigneDossier} du dossier est déjà réservée (autre réservation enregistrée entre-temps) : rechargez.");
            }
        }
        // En-tête soldé si toutes les lignes le sont
        await Executer($"""
            UPDATE {b}.AJ001 SET RESOLD = CASE WHEN (SELECT COUNT(*) FROM {b}.AJ002 l WHERE l.RSOC = ? AND l.RDRES = ? AND l.RDSOLD <> 'S') > 0
                                               THEN ' ' ELSE 'S' END
            WHERE RSOC = ? AND RERES = ?
            """, societe, reservation, societe, reservation);

        return new ResultatReservation(reservation, await RecalculerAsync(cnx, tx, b, societe, positions, ct));
    }

    // Solde (ou réactivation) d'une réservation : en-tête et lignes ; la réactivation rouvre les lignes qui ont encore un reste
    public async Task SolderAsync(int societe, int numero, string cle, int reservation, string empreinte, Func<Reservation, string> empreinteDe,
        int? representant, bool solder, CancellationToken ct) =>
        await Db2Production.EnTransactionAsync(config, (cnx, tx) =>
            SolderDansAsync(cnx, tx, Bib, societe, numero, cle, reservation, empreinte, empreinteDe, solder, ct, representant), ct);

    internal static async Task SolderDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle, int reservation,
        string empreinte, Func<Reservation, string> empreinteDe, bool solder, CancellationToken ct, int? representant = null)
    {
            var r = await VerrouillerAsync(cnx, tx, b, societe, numero, cle, reservation, empreinte, empreinteDe, representant, ct);
            if (solder && r.Soldee) throw new RegleMetierException("La réservation est déjà soldée.");
            if (!solder && !r.Soldee) throw new RegleMetierException("La réservation n'est pas soldée.");
            await using (var cmd = Db2Production.Commande(cnx, tx, solder
                ? $"UPDATE {b}.AJ002 SET RDSOLD = 'S' WHERE RSOC = ? AND RDRES = ?"
                : $"UPDATE {b}.AJ002 SET RDSOLD = ' ' WHERE RSOC = ? AND RDRES = ? AND RDQRES > RDQSOR", [societe, reservation]))
                await cmd.ExecuteNonQueryAsync(ct);
            await using (var cmd = Db2Production.Commande(cnx, tx, $"UPDATE {b}.AJ001 SET RESOLD = ? WHERE RSOC = ? AND RERES = ?",
                             [solder ? "S" : " ", societe, reservation]))
                await cmd.ExecuteNonQueryAsync(ct);
            await RecalculerAsync(cnx, tx, b, societe, r.Lignes.Select(l => Position(r.TypeStock, l.Depot ?? r.Depot, l.Reference)), ct);
    }

    // Suppression : pas si soldée ou déjà sortie ; les lignes du dossier redeviennent à réserver
    public async Task SupprimerAsync(int societe, int numero, string cle, int reservation, string empreinte, Func<Reservation, string> empreinteDe,
        int? representant, CancellationToken ct) =>
        await Db2Production.EnTransactionAsync(config, (cnx, tx) =>
            SupprimerDansAsync(cnx, tx, Bib, societe, numero, cle, reservation, empreinte, empreinteDe, ct, representant), ct);

    internal static async Task SupprimerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle, int reservation,
        string empreinte, Func<Reservation, string> empreinteDe, CancellationToken ct, int? representant = null)
    {
            var r = await VerrouillerAsync(cnx, tx, b, societe, numero, cle, reservation, empreinte, empreinteDe, representant, ct);
            if (r.Soldee) throw new RegleMetierException("Suppression impossible, la réservation est soldée.");
            if (r.Entamee) throw new RegleMetierException("Suppression impossible, des quantités ont été utilisées.");
            foreach (var table in new[] { ("AJ002", "RDRES"), ("AJ001", "RERES") })
                await using (var cmd = Db2Production.Commande(cnx, tx, $"DELETE FROM {b}.{table.Item1} WHERE RSOC = ? AND {table.Item2} = ?", [societe, reservation]))
                    await cmd.ExecuteNonQueryAsync(ct);
            foreach (var l in r.Lignes) await DelierAsync(cnx, tx, b, societe, numero, cle, r.Nature, reservation, l.LigneDossier, ct);
            await RecalculerAsync(cnx, tx, b, societe, r.Lignes.Select(l => Position(r.TypeStock, l.Depot ?? r.Depot, l.Reference)), ct);
    }

    private static async Task<Reservation> VerrouillerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        int reservation, string empreinte, Func<Reservation, string> empreinteDe, int? representant, CancellationToken ct)
    {
        await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "ses réservations ne peuvent plus être modifiées", ct);
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT RERES FROM {b}.AJ001 WHERE RSOC = ? AND RERES = ? AND REDOS = ? AND REDCLE = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, societe, reservation, numero, cle))
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"La réservation {reservation} n'existe plus.");
        var r = (await ReservationsAsync(cnx, tx, b, societe, numero, cle, reservation, ct)).Single();
        if (empreinteDe(r) != empreinte)
            throw new RegleMetierException("La réservation a été modifiée par un autre utilisateur depuis son ouverture : rechargez le dossier.");
        return r;
    }

    // Ligne du dossier liée à cette réservation remise à réserver
    private static async Task DelierAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle, string nature,
        int reservation, int ligneDossier, CancellationToken ct)
    {
        if (ligneDossier <= 0) return;
        await using var cmd = Db2Production.Commande(cnx, tx, nature == "P"
            ? $"UPDATE {b}.AB003 SET F3RES = 0, F3WRES = 'O', F3AARE = 0, F3MMRE = 0, F3JJRE = 0 WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ? AND F3RES = ?"
            : $"UPDATE {b}.AB002 SET F2RES = 0, F2WRES = 'O', F2AARE = 0, F2MMRE = 0, F2JJRE = 0 WHERE RSOC = ? AND RDOSS = ? AND F2DCLE = ? AND F2LIG = ? AND F2RES = ?",
            [societe, numero, cle, ligneDossier, reservation]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Réservé des positions touchées recalculé ; avertissements de disponible (stock − réservé) négatif
    internal static async Task<List<string>> RecalculerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, IEnumerable<PositionStock> positions,
        CancellationToken ct)
    {
        var avertissements = new List<string>();
        foreach (var p in positions.Distinct())
        {
            await ReserveStock.RecalculerAsync(cnx, tx, b, societe, p, ct);
            var cible = await ReserveStock.PositionCibleAsync(cnx, tx, b, societe, p, ct);
            await using var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT PRQENT - PRQRES FROM {b}.AK00F WHERE RSOC = ? AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ?
                """, ct, societe, cible.TypeStock, cible.Depot, cible.Reference, cible.Indice);
            if (!await rd.ReadAsync(ct))
                avertissements.Add($"Aucun stock pour la référence {p.Reference} au dépôt {cible.Depot} : rien n'est disponible.");
            else if (rd.Nombre(0) < 0)
                avertissements.Add($"Plus de disponibilité en stock pour la référence {p.Reference} au dépôt {cible.Depot} (disponible : {rd.Nombre(0):0.###}).");
        }
        return avertissements;
    }

    private static PositionStock Position(string type, int depot, string reference) => new(type, depot, reference, "");

    // N° « RV » (AA00082) pris sous verrou, en sautant les n° encore utilisés par une réservation ; après 99 999, retour à 1
    internal static async Task<int> NumeroAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, CancellationToken ct)
    {
        for (var essai = 0; essai < 1000; essai++)
        {
            var n = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "RV", " ", ct);
            if (n > 99_999)
            {
                await using var raz = Db2Production.Commande(cnx, tx, $"UPDATE {b}.AA00082 SET TNUM = 0 WHERE RSOC = ? AND RTABLE = 'RV' AND RARG = ' '", [societe]);
                await raz.ExecuteNonQueryAsync(ct);
                continue;
            }
            await using var rd = await Db2Production.Lire(cnx, tx, $"SELECT 1 FROM {b}.AJ001 WHERE RSOC = ? AND RERES = ?", ct, societe, n);
            if (!await rd.ReadAsync(ct)) return n;
        }
        throw new RegleMetierException("Aucun n° de réservation libre trouvé (compteur RV).");
    }

    internal sealed record Caracteristiques(string Unite, string Famille, string SousFamille, string Sorte, string SousSorte, string FeuilleOuBobine,
        string Bck, int Grammage, string Coloris, int Largeur, int Hauteur)
    {
        public object?[] Valeurs() => [Unite, Famille, SousFamille, Sorte, SousSorte, FeuilleOuBobine, Bck, Grammage, Coloris, Largeur, Hauteur];
    }

    // Caractéristiques recopiées dans AJ002 (papier B7000F, matière C000F), comme le WinDev
    internal static async Task<Dictionary<string, Caracteristiques>> CaracteristiquesAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe,
        string nature, IEnumerable<string> references, CancellationToken ct)
    {
        var resultat = new Dictionary<string, Caracteristiques>();
        foreach (var r in references.Distinct())
        {
            var c = new Caracteristiques(" ", " ", " ", " ", " ", " ", " ", 0, " ", 0, 0);
            if (int.TryParse(r, out var code))
            {
                var sql = nature == "P"
                    ? $"SELECT FSUS, ' ', ' ', FSORTE, FSSORT, FEUBOB, FBCK, FGRAMM, FCOLOR, FLAIZE, FHAUT FROM {b}.B7000F WHERE RSOC = ? AND RPAPIE = ?"
                    : $"SELECT GUS, GFAMIL, GSSFAM, ' ', ' ', ' ', ' ', 0, ' ', 0, 0 FROM {b}.C000F WHERE RSOC = ? AND RMATIE = ?";
                await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, societe, code);
                if (await rd.ReadAsync(ct))
                    c = new Caracteristiques(Blanc(rd.Texte(0)), Blanc(rd.Texte(1)), Blanc(rd.Texte(2)), Blanc(rd.Texte(3)), Blanc(rd.Texte(4)),
                        Blanc(rd.Texte(5)), Blanc(rd.Texte(6)), rd.Entier(7), Blanc(rd.Texte(8)), rd.Entier(9), rd.Entier(10));
            }
            resultat[r] = c;
        }
        return resultat;
    }

    private static string Blanc(string v) => v == "" ? " " : v;
}
