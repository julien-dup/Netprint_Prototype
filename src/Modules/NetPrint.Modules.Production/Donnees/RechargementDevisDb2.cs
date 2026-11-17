using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Rechargement d'un dossier depuis son devis (DOS510 F17 SPCHDV, voir RechargementDevis) : AB001, D5000F, D50002 → AB0011,
// AB007, NEG100E, DOS040, éléments AB003 recalculés ; une transaction
internal sealed class RechargementDevisDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private sealed record DossierLu(string Type, string TypeCout, int Devis, int Version, int Hypothese, EtatQuantitePrix Etat,
        decimal PrixCession, int Representant, decimal Gache, decimal Largeur, decimal Hauteur, decimal Troisieme, string CodeHauteur);

    private const string ColonnesDossier = """
        a.CCTYPC, a.CCARC, a.CCDEV, a.CCVERS, a.CCHYP, a.CCQTEC, a.CCPXVE, a.CCPAVE, a.CCPXQS, a.CCPAQS, a.CCUNIT, a.CCPXCE, a.CCREP,
        a.CCGACT, a.CCLRFF, a.CCHAFF, a.CC3CFF, a.CCODHT
        """;

    private static DossierLu Dossier(System.Data.Common.DbDataReader rd) => new(rd.Texte(0), rd.Texte(1) == "" ? "C" : rd.Texte(1),
        rd.Entier(2), rd.Entier(3), rd.Entier(4),
        new EtatQuantitePrix((long)rd.Nombre(5), rd.Nombre(6), rd.Nombre(7), rd.Nombre(8), rd.Nombre(9), rd.Texte(10)),
        rd.Nombre(11), rd.Entier(12), rd.Nombre(13), rd.Nombre(14), rd.Nombre(15), rd.Nombre(16), rd.Texte(17));

    private const string FiltreDevis = "RSOC = ? AND RCOUT = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ?";
    private static object?[] CleDevis(int societe, DossierLu d) => [societe, d.TypeCout, d.Devis, d.Version, d.Hypothese];

    public async Task<RechargementPossible?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        DossierLu d;
        bool solde;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT {ColonnesDossier}, a.CCTAGS FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (d, solde) = (Dossier(rd), rd.Texte(18) != "");
        }
        if (d.Devis == 0) return new RechargementPossible(0, 0, 0, "", "Ce dossier n'a pas de devis.");
        string? designation = null;
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT DEDES1 FROM {b}.D5000F WHERE {FiltreDevis}", ct, CleDevis(societe, d)))
            if (await rd.ReadAsync(ct)) designation = rd.Texte(0);
        var refus = designation is null ? $"Le devis {Libelle(d)} n'existe plus."
            : solde ? "Le dossier est soldé : il ne se recharge plus."
            : null;
        return new RechargementPossible(d.Devis, d.Version, d.Hypothese, designation ?? "", refus);
    }

    public async Task<ResultatRechargement> RechargerAsync(int societe, string profil, int numero, string cle, ChoixRechargement choix,
        int? representant, CancellationToken ct)
    {
        ResultatRechargement? resultat = null;
        await Db2Production.EnTransactionAsync(config, async (cnx, tx) =>
            resultat = await RechargerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, choix.Effectif(), representant, DateTime.Now, ct, choix.Tout), ct);
        return resultat!;
    }

    // choixTout : « Tout » demandé (un chapitre sans objet pour ce dossier, comme le plan de livraison d'un OF, est alors ignoré)
    internal static async Task<ResultatRechargement> RechargerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil,
        int numero, string cle, ChoixRechargement choix, int? representant, DateTime maintenant, CancellationToken ct, bool choixTout = false)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        var verrou = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant, "il ne se recharge plus depuis son devis", ct);
        DossierLu d;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT {ColonnesDossier} FROM {b}.AB001 a WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?",
                         ct, societe, numero, cle))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus.");
            d = Dossier(rd);
        }
        if (d.Devis == 0) throw new RegleMetierException("Ce dossier n'a pas de devis.");
        DevisRecharge devis;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT DEQTED, DEPVR, DEAVR, DEPVRM, DEAVRM, DEUNIT, DETXGA, DELRFF, DEHAFF, DE3CFF, DECODH, DEEMBP FROM {b}.D5000F WHERE {FiltreDevis}
            """, ct, CleDevis(societe, d)))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le devis {Libelle(d)} n'existe plus.");
            devis = new DevisRecharge((long)rd.Nombre(0), rd.Nombre(1), rd.Nombre(2), rd.Nombre(3), rd.Nombre(4), rd.Texte(5), rd.Nombre(6),
                rd.Nombre(7), rd.Nombre(8), rd.Nombre(9), rd.Texte(10), rd.Nombre(11));
        }

        var recharges = new List<string>();
        var infos = new List<string>();
        var heure = maintenant.Hour * 10000 + maintenant.Minute * 100 + maintenant.Second;
        var recalcul = false;

        if (choix.QuantitePrix)
        {
            if (devis.Quantite > 99_999_999) throw new RegleMetierException($"La quantité du devis ({devis.Quantite:N0}) dépasse la quantité d'un dossier.");
            var apres = RechargementDevisService.DepuisDevis(devis, d.Type == "2");
            if (RechargementDevisService.JournalNecessaire(d.Etat, apres))
                await Executer($"""
                    INSERT INTO {b}.NEG100E (RSOC, RDOSS, DNDCLE, DNNLIG, ANCART, ANCND, ANCQTE, ANCPUS, ANCUV, ANCPXC, DNART, DNIND, DNQTEC,
                        DNPUS, DNUV, DNPXCE, DEDTMO, DEDTHE, DETYMO, DETRAI, DEPROF, ANCREP, DNREP, ANCTYC, DNTYPC)
                    VALUES (?, ?, ?, 0, ' ', ' ', ?, ?, ?, ?, ' ', ' ', ?, ?, ?, ?, ?, ?, 'M', 'N', ?, ?, ?, ?, ?)
                    """, societe, numero, cle, d.Etat.Quantite, d.Etat.Prix, Blanc(d.Etat.Unite), d.PrixCession, apres.Quantite, apres.Prix,
                    Blanc(apres.Unite), d.PrixCession, BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant)), heure, profil.ToUpperInvariant(),
                    d.Representant, d.Representant, Blanc(d.Type), Blanc(d.Type));
            if (d.Largeur != devis.Largeur || d.Hauteur != devis.Hauteur || d.Troisieme != devis.Troisieme || d.CodeHauteur != devis.CodeHauteur)
                infos.Add("Le format fini a changé : vérifiez l'imposition.");
            await Executer($"""
                UPDATE {b}.AB001 SET CCQTEC = ?, CCPXVE = ?, CCPAVE = ?, CCPXQS = ?, CCPAQS = ?, CCUNIT = ?, CCLRFF = ?, CCHAFF = ?, CC3CFF = ?, CCODHT = ?
                WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
                """, apres.Quantite, apres.Prix, apres.PrixAchat, apres.PrixMille, apres.PrixAchatMille, Blanc(apres.Unite), devis.Largeur,
                devis.Hauteur, devis.Troisieme, Blanc(devis.CodeHauteur), societe, numero, cle);
            // Emballage du devis (« carton par » des données de fabrication), s'il est renseigné ; le reste de AB007 est gardé
            if (devis.Emballage > 0)
                await Executer($"UPDATE {b}.AB007 SET F7CART = ? WHERE RSOC = ? AND RDOSS = ? AND F7DCLE = ?", devis.Emballage, societe, numero, cle);
            recalcul |= apres.Quantite != d.Etat.Quantite;
            recharges.Add("quantité et prix");
        }

        if (choix.Gache)
        {
            await Executer($"UPDATE {b}.AB001 SET CCGACT = ? WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", devis.Gache, societe, numero, cle);
            recalcul |= devis.Gache != d.Gache;
            recharges.Add("taux de gâche");
        }

        if (choix.QuantitePrix || choix.Gache)
            await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, verrou.CompteGeneral, verrou.CompteClient, profil, "EN",
                verrou.Date, maintenant, ct);

        // Éléments, outils, plaques (et coloris) remplacés par ceux du devis ; refus si un papier est déjà réservé ou commandé
        if (choix.Elements)
        {
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT F3LIG, F3RES, F3CDE FROM {b}.AB003 WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND (F3RES <> 0 OR F3CDE <> 0) ORDER BY F3LIG
                """, ct, societe, numero, cle))
                if (await rd.ReadAsync(ct))
                    throw new RegleMetierException(rd.Entier(1) != 0
                        ? $"Le papier de l'élément {rd.Entier(0)} est réservé (réservation {rd.Entier(1)}) : supprimez la réservation avant de recharger les éléments."
                        : $"Le papier de l'élément {rd.Entier(0)} est commandé (commande {rd.Entier(2)}) : annulez la commande avant de recharger les éléments.");
            foreach (var table in choix.Coloris ? new[] { "AB003", "AB003B", "AB003C", "AB0031" } : ["AB003", "AB003B", "AB003C"])
                await Executer($"DELETE FROM {b}.{table} WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ?", societe, numero, cle);
            await RecopieDevisDb2.RecopierElementsAsync(cnx, tx, b, societe, numero, cle, new RecopieDevisDb2.Devis(d.Devis, d.Version, d.Hypothese),
                d.TypeCout, choix.Coloris, ct);
            // Sans les coloris : ceux des éléments qui n'existent plus sont retirés
            if (!choix.Coloris)
                await Executer($"""
                    DELETE FROM {b}.AB0031 c WHERE c.RSOC = ? AND c.RDOSS = ? AND c.F3DCLE = ?
                      AND NOT EXISTS (SELECT 1 FROM {b}.AB003 e WHERE e.RSOC = c.RSOC AND e.RDOSS = c.RDOSS AND e.F3DCLE = c.F3DCLE AND e.F3LIG = c.F3LIG)
                    """, societe, numero, cle);
            recalcul = true;
            recharges.Add(choix.Coloris ? "éléments et coloris" : "éléments");
        }

        // Éléments recalculés pour la quantité et la gâche du dossier (rechargés : SPRECE ; quantité ou gâche changée : le RPG ne le
        // faisait pas)
        if (recalcul)
        {
            await RecalculElementsDb2.RecalculerAsync(cnx, tx, b, societe, numero, cle, ct);
            await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, verrou.CompteGeneral, verrou.CompteClient, profil, "PA",
                verrou.Date, maintenant.AddSeconds(1), ct);
            if (!choix.Elements) infos.Add("Les éléments ont été recalculés pour la nouvelle quantité ou la nouvelle gâche.");
        }

        if (choix.TexteTechnique)
        {
            string[]? textes = null;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT DETXT1, DETXT2, DETXT3, DETXT4, DETXT5, DETXT6 FROM {b}.D50002 WHERE {FiltreDevis}",
                             ct, CleDevis(societe, d)))
                if (await rd.ReadAsync(ct)) textes = [.. Enumerable.Range(0, 6).Select(i => rd.Texte(i))];
            if (textes is null || textes.All(t => t == ""))
                infos.Add("Le devis n'a pas de texte technique : celui du dossier est gardé.");
            else
            {
                object?[] valeurs = [.. textes.Select(t => (object?)Blanc(t))];
                if (await Executer($"""
                        UPDATE {b}.AB0011 SET CCTXT1 = ?, CCTXT2 = ?, CCTXT3 = ?, CCTXT4 = ?, CCTXT5 = ?, CCTXT6 = ? WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
                        """, [.. valeurs, societe, numero, cle]) == 0)
                    await Executer($"""
                        INSERT INTO {b}.AB0011 (RSOC, RDOSS, CCDCLE, CCTXT1, CCTXT2, CCTXT3, CCTXT4, CCTXT5, CCTXT6, CCTXT7, CCTXT8, CCIARC, CCIBL, CCIFAC)
                        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ' ', ' ', 'N', 'N', 'N')
                        """, [societe, numero, cle, .. valeurs]);
                await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, verrou.CompteGeneral, verrou.CompteClient, profil, "TT",
                    verrou.Date, maintenant.AddSeconds(2), ct);
                recharges.Add("texte technique");
            }
        }

        // Matières : refus si une ligne est réservée ou si une commande de matière vise le dossier
        if (choix.Matieres)
        {
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT F2LIG, F2RES FROM {b}.AB002 WHERE RSOC = ? AND RDOSS = ? AND F2DCLE = ? AND F2RES <> 0 ORDER BY F2LIG
                """, ct, societe, numero, cle))
                if (await rd.ReadAsync(ct))
                    throw new RegleMetierException($"La matière de la ligne {rd.Entier(0)} est réservée (réservation {rd.Entier(1)}) : supprimez la réservation avant de recharger les matières.");
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT l.CDCDE FROM {b}.A1002 l JOIN {b}.AG00F t ON t.RSOC = l.RSOC AND t.TSTSTO = l.CDTSTO AND t.TSPOUM = 'M'
                WHERE l.RSOC = ? AND l.CDDOS = ? AND l.CDDCLE = ? ORDER BY l.CDCDE FETCH FIRST 1 ROW ONLY
                """, ct, societe, numero, cle))
                if (await rd.ReadAsync(ct))
                    throw new RegleMetierException($"Des matières sont commandées pour ce dossier (commande {rd.Entier(0)}) : annulez la commande avant de recharger les matières.");
            await Executer($"DELETE FROM {b}.AB002 WHERE RSOC = ? AND RDOSS = ? AND F2DCLE = ?", societe, numero, cle);
            await RecopieDevisDb2.RecopierMatieresAsync(cnx, tx, b, societe, numero, cle, new RecopieDevisDb2.Devis(d.Devis, d.Version, d.Hypothese),
                d.TypeCout, ct);
            await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, verrou.CompteGeneral, verrou.CompteClient, profil, "MA",
                verrou.Date, maintenant.AddSeconds(3), ct);
            recharges.Add("matières");
        }

        // Sous-traitances : refus si une commande de sous-traitance vise le dossier
        if (choix.SousTraitances)
        {
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT CDCDE FROM {b}.CSTRD WHERE RSOC = ? AND CDDOS = ? AND CDDCLE = ? ORDER BY CDCDE FETCH FIRST 1 ROW ONLY
                """, ct, societe, numero, cle))
                if (await rd.ReadAsync(ct))
                    throw new RegleMetierException($"Une sous-traitance est commandée pour ce dossier (commande {rd.Entier(0)}) : annulez la commande avant de recharger les sous-traitances.");
            await Executer($"DELETE FROM {b}.AB006 WHERE RSOC = ? AND RDOSS = ? AND F6DCLE = ?", societe, numero, cle);
            await RecopieDevisDb2.RecopierSousTraitancesAsync(cnx, tx, b, societe, numero, cle, new RecopieDevisDb2.Devis(d.Devis, d.Version, d.Hypothese),
                d.TypeCout, ct);
            await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, verrou.CompteGeneral, verrou.CompteClient, profil, "ST",
                verrou.Date, maintenant.AddSeconds(4), ct);
            recharges.Add("sous-traitances");
        }

        // Plan de livraison : fabrication simple livrée par l'imprimerie, sans livraison déjà faite ; avec « Tout », un OF ou un
        // dossier en enlèvement garde simplement son plan (rien à recharger)
        if (choix.PlanLivraison)
        {
            string ecal;
            int livraison;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT CCECAL, CCDTLA * 10000 + CCDTLM * 100 + CCDTLJ FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
                """, ct, societe, numero, cle))
            {
                await rd.ReadAsync(ct);
                (ecal, livraison) = (rd.Texte(0), rd.Entier(1));
            }
            var sansPlan = d.Type == "2" ? "Un OF n'a pas de plan de livraison."
                : ecal != "A" ? "Le dossier est en enlèvement client : pas de plan de livraison."
                : null;
            if (sansPlan is not null)
            {
                if (!choixTout) throw new RegleMetierException(sansPlan);
            }
            else
            {
                await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                    SELECT (SELECT COUNT(*) FROM {b}.EXP020 WHERE RSOC = ? AND RDOSS = ? AND F4DCLE = ? AND PDQDLI <> 0),
                           (SELECT MIN(HNOBL) FROM {b}.EXP010 WHERE RSOC = ? AND HNODOS = ? AND HCLEF = ?)
                    FROM SYSIBM.SYSDUMMY1
                    """, ct, societe, numero, cle, societe, numero, cle))
                    if (await rd.ReadAsync(ct) && (rd.Entier(0) > 0 || !rd.IsDBNull(1)))
                        throw new RegleMetierException(rd.IsDBNull(1)
                            ? "Des quantités ont déjà été livrées : le plan de livraison ne se recharge plus."
                            : $"Le dossier a déjà un bon de livraison (BL {rd.Entier(1)}) : le plan de livraison ne se recharge plus.");
                var adresses = new List<Dictionary<string, object?>>();
                await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                    SELECT DEPRIO, DEFJ, DERS, DERUE1, DERUE2, DEPOST, DEVILL, DECOMM, DECOM2, DECOM3, DETRSA, DEBART, DEDEP, DEQTEL
                    FROM {b}.D50001 WHERE {FiltreDevis} ORDER BY DEPRIO
                    """, ct, CleDevis(societe, d)))
                    while (await rd.ReadAsync(ct))
                    {
                        // Adresse codée du client (priorité sans adresse en clair) : n° d'adresse seul
                        var codee = rd.Entier(0) > 0 && rd.Texte(2) == "" && rd.Texte(5) == "" && rd.Texte(6) == "";
                        var a = new Dictionary<string, object?>
                        {
                            ["RSOC"] = societe, ["RDOSS"] = numero, ["F4DCLE"] = cle, ["F4NLIG"] = adresses.Count + 1,
                            ["F4NADC"] = codee ? rd.Entier(0) : 0, ["F4FJ"] = codee ? " " : Blanc(rd.Texte(1)), ["F4RS"] = codee ? " " : Blanc(rd.Texte(2)),
                            ["F4RUE1"] = codee ? " " : Blanc(rd.Texte(3)), ["F4RUE2"] = codee ? " " : Blanc(rd.Texte(4)),
                            ["F4CP"] = codee ? " " : Blanc(rd.Texte(5)), ["F4VILL"] = codee ? " " : Blanc(rd.Texte(6)),
                            ["F4OBS"] = Blanc(rd.Texte(7)), ["F4OBS2"] = Blanc(rd.Texte(8)), ["F4OBS3"] = Blanc(rd.Texte(9)), ["F4TRS"] = rd.Entier(10),
                            ["F4BART"] = rd.Entier(11), ["F4DEPT"] = Blanc(rd.Texte(12)), ["PQTE"] = Math.Min(rd.Nombre(13), 99_999_999m),
                            ["PDQDLI"] = 0, ["PDSOLD"] = " ",
                        };
                        if (BaseDb2.DateAAAAMMJJ(livraison) is { } l)
                            (a["PDEDAA"], a["PDEDMM"], a["PDEDJJ"]) = (l.Year, l.Month, l.Day);
                        adresses.Add(a);
                    }
                await Executer($"DELETE FROM {b}.EXP020 WHERE RSOC = ? AND RDOSS = ? AND F4DCLE = ?", societe, numero, cle);
                foreach (var a in adresses) await TablesDb2.InsererAsync(cnx, tx, b, "EXP020", a, ct);
                if (adresses.Count == 0) infos.Add("Le devis n'a pas d'adresse de livraison : le plan de livraison du dossier est vide.");
                recharges.Add("plan de livraison");
            }
        }

        // Devis client : passé en commande (le RPG le refaisait à chaque rechargement)
        if (d.TypeCout == "C" && recharges.Count > 0)
            await Executer($"UPDATE {b}.D5000F SET DETAG = '*' WHERE {FiltreDevis}", CleDevis(societe, d));

        return new ResultatRechargement(recharges, infos);
    }

    private static string Libelle(DossierLu d) => $"{d.Devis}/{d.Version}/{d.Hypothese}";

    private static string Blanc(string v) => v == "" ? " " : v;
}
