using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Éléments d'un dossier (AB003, plaques AB003B ; outils AB003C et coloris AB0031 créés vides pour un nouvel élément, comme
// DOS520 SPVAL) ; lot P3a. Enregistrement en une transaction (tables journalisées) :
//   - dossier relu sous verrou (accès : type 1 ou 2, représentant imposé), refusé s'il est soldé ou si ses éléments ont changé
//     depuis la lecture ;
//   - éléments modifiés seulement (un élément inchangé n'est pas réécrit) : zones saisies mises à jour, les autres gardées ;
//     nouveaux : n° suivant le plus grand restant, zones par défaut ; supprimés : AB003, AB003B, AB003C et AB0031 de leur n°,
//     refusé si leur papier est déjà commandé ou réservé ;
//   - feuille ou bobine, unité de stock du papier (B7000F.FSUS, sinon UN / ML), papier à commander / réserver (provenance S ou
//     N, pas encore commandé / réservé ; autre provenance : plus à commander / réserver s'il ne l'est pas déjà) ; puis tous les
//     éléments recalculés (RecalculElementsDb2) ;
//   - historique DOS040 « PA » si le dossier date d'avant le jour (DOS520 SPVAL l. 6942-6951).
// =====================================================================
internal sealed class ElementsDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string ColonnesElement = """
        e.F3LIG, e.F3DESI, e.F3SORT, e.F3SSOR, e.F3PAP, e.F3GRAM, e.F3COUL, e.F3PROV, e.F3FOU, e.F3LRFF, e.F3HAFF, e.F3LRFO, e.F3HAFO,
        e.F3LRFT, e.F3HAFT, e.F3LRFP, e.F3HAFP, e.F3SECP, e.F3POSE, e.F3IDEM, e.F3PAGE, e.F3PLI, e.F3CRO, e.F3CVO, e.F3GACV, e.F3NTRG,
        e.F3NBFT, e.F3QTEE, COALESCE(p.F3PLQ, 0), e.F3NTR, e.F3NML, e.F3QTE, e.F3US, e.F3FOUB,
        e.F3BCK, e.F33CFF, e.F3CBAS, e.F3PQDF, e.F3CLDF, e.F3FOND, e.F3TFON, e.F3DOUG, e.F3TDG, e.F3POSL, e.F3POSH, e.F3TYBA, e.F3LOUH,
        e.F3BOFL, e.F3PRPI, e.F3FIPR, COALESCE(o.F3NOUT, 0), COALESCE(o.F3NOU1, 0), COALESCE(o.F3NOU2, 0), COALESCE(k.F3LBR1, ''),
        COALESCE(k.F3LBR2, ''), COALESCE(k.F3LBV1, ''), COALESCE(k.F3LBV2, '')
        """;

    public async Task<ElementsDossierLus?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        ElementsDossierLus? lus = null;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCTYPC, a.CCDES1, a.CCQTEC, a.CCMACP, a.CCTAGS, a.CCAT, a.CCODHT, a.CCLRFF, a.CCHAFF, a.CC3CFF, a.CCNORM, a.RGEN, a.RCLI,
                   COALESCE((SELECT MAX(SUBSTR(t.TPOPT1, 10, 1)) FROM {b}.AA0009 c JOIN {b}.AA0002 t ON t.RSOC = c.RSOC AND t.RTYPD = c.TTYPDT
                             WHERE c.RSOC = a.RSOC AND c.RCAT = a.CCAT AND t.RCAT = a.CCAT),
                            (SELECT MAX(SUBSTR(t.TPOPT1, 10, 1)) FROM {b}.AA0009 c JOIN {b}.AA0002 t ON t.RSOC = c.RSOC AND t.RTYPD = c.TTYPDT
                             WHERE c.RSOC = a.RSOC AND c.RCAT = a.CCAT AND t.RCAT = ' '), ' ')
            FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            lus = new ElementsDossierLus(numero, cle, rd.Texte(0) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple, rd.Texte(1),
                (long)rd.Nombre(2), rd.Texte(3), rd.Texte(4) != "", false, [], "",
                new ProduitImpose(rd.Texte(5), rd.Texte(6), rd.Nombre(7), rd.Nombre(8), rd.Nombre(9)), rd.Texte(13), Norme: rd.Texte(10),
                Client: rd.Entier(11) > 0 ? $"{rd.Entier(11)} {rd.Entier(12)}" : "");
        }
        var elements = await ElementsAsync(cnx, null, b, societe, numero, cle, ct);
        if (await RecalculElementsDb2.DossierAsync(cnx, null, b, societe, numero, cle, ct) is { } dossier)
            foreach (var e in elements)
                e.Poids = RecalculElements.Poids(new RecalculElements.Element(e.QuantiteElement ?? 0, e.Idem ?? 0, e.Poses ?? 0, e.GacheVariable ?? 0,
                    e.GacheFixe ?? 0, e.NbFeuilles ?? 0, e.HauteurTirage ?? 0, e.Unite, e.FeuilleOuBobine, e.LargeurPapier ?? 0, e.HauteurPapier ?? 0,
                    e.Grammage ?? 0, e.QuantitePapier), dossier);
        return lus with { Elements = elements };
    }

    private static async Task<List<ElementSaisi>> ElementsAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var elements = new List<ElementSaisi>();
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT {ColonnesElement}
            FROM {b}.AB003 e
            LEFT OUTER JOIN {b}.AB003B p ON p.RSOC = e.RSOC AND p.RDOSS = e.RDOSS AND p.F3DCLE = e.F3DCLE AND p.F3LIG = e.F3LIG
            LEFT OUTER JOIN {b}.AB003C o ON o.RSOC = e.RSOC AND o.RDOSS = e.RDOSS AND o.F3DCLE = e.F3DCLE AND o.F3LIG = e.F3LIG
            LEFT OUTER JOIN {b}.AB0031 k ON k.RSOC = e.RSOC AND k.RDOSS = e.RDOSS AND k.F3DCLE = e.F3DCLE AND k.F3LIG = e.F3LIG
            WHERE e.RSOC = ? AND e.RDOSS = ? AND e.F3DCLE = ? ORDER BY e.F3LIG
            """, ct, societe, numero, cle);
        while (await rd.ReadAsync(ct)) elements.Add(Lire(rd));
        return elements;
    }

    private static ElementSaisi Lire(DbDataReader rd)
    {
        int? N(int i) => rd.Entier(i) is var v && v != 0 ? v : null;
        decimal? D(int i) => rd.Nombre(i) is var v && v != 0 ? v : null;
        return new ElementSaisi
        {
            Ligne = rd.Entier(0), Designation = rd.Texte(1), Sorte = rd.Texte(2), SousSorte = rd.Texte(3), Papier = N(4), Grammage = N(5),
            Coloris = rd.Texte(6), Provenance = rd.Texte(7), Fournisseur = N(8), LargeurFini = D(9), HauteurFini = D(10), LargeurOuvert = D(11),
            HauteurOuvert = D(12), LargeurTirage = N(13), HauteurTirage = N(14), LargeurPapier = N(15), HauteurPapier = N(16), Machine = rd.Texte(17),
            Poses = N(18), Idem = N(19), Pages = N(20), Pli = rd.Texte(21), CouleursRecto = N(22), CouleursVerso = N(23), GacheVariable = N(24),
            GacheFixe = N(25), NbFeuilles = N(26), QuantiteElement = rd.Nombre(27) is var q && q != 0 ? (long)q : null, Plaques = N(28),
            Tours = rd.Nombre(29), Metres = rd.Nombre(30), QuantitePapier = rd.Nombre(31), Unite = rd.Texte(32), FeuilleOuBobine = rd.Texte(33),
            Bck = rd.Texte(34), Cote3Fini = D(35), CouleursBascule = N(36), PlaquesDifferentes = N(37), CouleursDifferentes = N(38),
            FondPerdu = rd.Texte(39), TailleFondPerdu = D(40), Depassant = rd.Texte(41), TailleDepassant = D(42), PosesLargeur = N(43),
            PosesHauteur = N(44), TypeBascule = rd.Texte(45), SensPoses = rd.Texte(46), BordFeuille = N(47), PrisePince = N(48), FinPression = N(49),
            Outil = N(50), OutilSupplementaire1 = N(51), OutilSupplementaire2 = N(52), CouleursRecto1 = rd.Texte(53), CouleursRecto2 = rd.Texte(54),
            CouleursVerso1 = rd.Texte(55), CouleursVerso2 = rd.Texte(56),
        };
    }

    // Existence des références de chaque élément
    // controleOutil : 10e caractère de AA0002.TPOPT1 (« 1 » outils FOU001P, « 2 » formes de découpe FDD010, sinon pas de contrôle) ;
    // outils : 0 correct, 9059 inconnu, 9060 non utilisable sur la machine
    public async Task<IReadOnlyList<ReferencesElement>> VerifierAsync(int societe, IReadOnlyList<ElementSaisi> elements, string controleOutil,
        CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var cache = new Dictionary<string, bool>();
        async Task<bool> Existe(string cle, string sql, params object?[] v)
        {
            if (cache.TryGetValue(cle, out var connu)) return connu;
            await using var rd = await Db2Production.Lire(cnx, null, sql, ct, v);
            return cache[cle] = await rd.ReadAsync(ct);
        }
        // Outil de FOU001P, utilisable sur la machine s'il a des machines (FOU005P) : 0, 9059 ou 9060
        async Task<int> OutilFou(int? outil, string machine)
        {
            if (outil is not > 0) return 0;
            if (outil > 99_999) return 9059;   // ONOUT a 5 chiffres (AB003C.F3NOUT en a 6)
            if (!await Existe("O" + outil, $"SELECT 1 FROM {b}.FOU001P WHERE RSOC = ? AND ONOUT = ? FETCH FIRST 1 ROW ONLY", societe, outil)) return 9059;
            if (machine is "" or "***") return 0;
            if (!await Existe("C" + outil, $"SELECT 1 FROM {b}.FOU005P WHERE RSOC = ? AND OCOUT = ? FETCH FIRST 1 ROW ONLY", societe, outil)) return 0;
            return await Existe($"C{outil}/{machine}", $"SELECT 1 FROM {b}.FOU005P WHERE RSOC = ? AND OCOUT = ? AND OCMACC = ? FETCH FIRST 1 ROW ONLY",
                societe, outil, machine) ? 0 : 9060;
        }
        async Task<int> Outil(int? outil, string machine) => controleOutil switch
        {
            "1" => await OutilFou(outil, machine),
            "2" when outil is > 0 and not 999999 =>
                await Existe("F" + outil, $"SELECT 1 FROM {b}.FDD010 WHERE RSOC = ? AND FDFORME = ?", societe, outil) ? 0 : 9059,
            _ => 0,
        };
        // Fiche du papier codé (B7000F) : zones reprises ou comparées (1663, 1740 de SPCTR4)
        var fiches = new Dictionary<int, FichePapier?>();
        async Task<FichePapier?> Fiche(int? papier)
        {
            if (papier is not > 0 or ElementsDossierService.PapierNonCode) return null;
            if (fiches.TryGetValue(papier.Value, out var connue)) return connue;
            await using var rd = await Db2Production.Lire(cnx, null,
                $"SELECT FSORTE, FSSORT, FGRAMM, FCOLOR, FLAIZE, FHAUT FROM {b}.B7000F WHERE RSOC = ? AND RPAPIE = ?", ct, societe, papier);
            return fiches[papier.Value] = await rd.ReadAsync(ct)
                ? new FichePapier(rd.Texte(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Entier(4), rd.Entier(5)) : null;
        }
        // Norme de la sous-sorte (AE0004.TNORM) et « ignorer la norme » (TIGNOR = O), pour l'avertissement 2406
        var normes = new Dictionary<string, (string Norme, bool Ignorer)>();
        async Task<(string Norme, bool Ignorer)> Norme(string sorte, string sousSorte)
        {
            if (sorte is "" or "*" || sousSorte == "") return ("", true);
            if (normes.TryGetValue($"{sorte}/{sousSorte}", out var connue)) return connue;
            await using var rd = await Db2Production.Lire(cnx, null,
                $"SELECT TNORM, TIGNOR FROM {b}.AE0004 WHERE RSOC = ? AND RSORTE = ? AND RSSORT = ? AND TTAG <> '*'", ct, societe, sorte, sousSorte);
            return normes[$"{sorte}/{sousSorte}"] = await rd.ReadAsync(ct) ? (rd.Texte(0), rd.Texte(1) == "O") : ("", true);
        }
        var refs = new List<ReferencesElement>();
        foreach (var e in elements)
        {
            var fiche = await Fiche(e.Papier);
            // Sorte et sous-sorte effectives : celles de la fiche du papier quand l'élément ne les donne pas (comme SPCTR4)
            var (sorte, sousSorte) = (e.Sorte == "" ? fiche?.Sorte ?? "" : e.Sorte, e.SousSorte == "" ? fiche?.SousSorte ?? "" : e.SousSorte);
            var (norme, ignorer) = await Norme(sorte, sousSorte);
            refs.Add(new ReferencesElement(
                e.Sorte is "" or "*" || await Existe("S" + e.Sorte, $"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'SP' AND RARG = ? AND TTAG <> '*'", societe, e.Sorte),
                e.SousSorte == "" || e.Sorte == "*" || await Existe($"T{e.Sorte}/{e.SousSorte}",
                    $"SELECT 1 FROM {b}.AE0004 WHERE RSOC = ? AND RSORTE = ? AND RSSORT = ? AND TTAG <> '*'", societe, e.Sorte, e.SousSorte),
                e.Papier is not > 0 or ElementsDossierService.PapierNonCode || await Existe("P" + e.Papier, $"SELECT 1 FROM {b}.B7000F WHERE RSOC = ? AND RPAPIE = ?", societe, e.Papier),
                e.Coloris == "" || await Existe("K" + e.Coloris, $"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'KL' AND RARG = ? AND TTAG <> '*'", societe, e.Coloris),
                e.Machine is "" or "***" || await Existe("M" + e.Machine, $"SELECT 1 FROM {b}.C800F WHERE RSOC = ? AND RSECT = ? AND RSTAG <> '*'", societe, e.Machine),
                await Outil(e.Outil, e.Machine), await OutilFou(e.OutilSupplementaire1, e.Machine), await OutilFou(e.OutilSupplementaire2, e.Machine))
            {
                Fiche = fiche, NormeSousSorte = norme, IgnorerNorme = ignorer,
            });
        }
        return refs;
    }

    public async Task EnregistrerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<ElementSaisi> elements, string empreinte,
        Func<IEnumerable<ElementSaisi>, string> empreinteDe, int? representant, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var valide = false;
        try
        {
            await EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, elements, empreinte, empreinteDe, DateTime.Now, ct, representant);
            await tx.CommitAsync(ct);
            valide = true;
        }
        finally
        {
            if (!valide) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    // Enregistrement dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero,
        string cle, IReadOnlyList<ElementSaisi> elements, string empreinte, Func<IEnumerable<ElementSaisi>, string> empreinteDe, DateTime maintenant,
        CancellationToken ct, int? representant = null)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        // Dossier verrouillé : soldé ou éléments changés depuis la lecture → refus
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "ses éléments ne peuvent plus être modifiés", ct);
        var actuels = await ElementsAsync(cnx, tx, b, societe, numero, cle, ct);
        var commandes = new Dictionary<int, bool>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT F3LIG, F3CDE, F3RES FROM {b}.AB003 WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ?",
                         ct, societe, numero, cle))
            while (await rd.ReadAsync(ct)) commandes[rd.Entier(0)] = rd.Nombre(1) != 0 || rd.Nombre(2) != 0;
        if (empreinteDe(actuels) != empreinte)
            throw new RegleMetierException("Les éléments ont été modifiés par un autre utilisateur depuis leur ouverture : rechargez le dossier.");

        // Supprimés : refus si leur papier est déjà commandé ou réservé (la commande ou la réservation viserait un élément disparu)
        var gardes = elements.Where(e => e.Ligne > 0).Select(e => e.Ligne).ToHashSet();
        foreach (var supprime in actuels.Where(a => !gardes.Contains(a.Ligne)))
        {
            if (commandes.TryGetValue(supprime.Ligne, out var engage) && engage)
                throw new RegleMetierException($"L'élément {supprime.Ligne} ne peut pas être supprimé : son papier est déjà commandé ou réservé.");
            foreach (var table in new[] { "AB003", "AB003B", "AB003C", "AB0031" })
                await Executer($"DELETE FROM {b}.{table} WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ?", societe, numero, cle, supprime.Ligne);
        }

        // Unités de stock des papiers codés
        var unites = new Dictionary<int, string>();
        foreach (var papier in elements.Where(e => e.Papier is > 0 and not ElementsDossierService.PapierNonCode).Select(e => e.Papier!.Value).Distinct())
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT FSUS FROM {b}.B7000F WHERE RSOC = ? AND RPAPIE = ?", ct, societe, papier))
                if (await rd.ReadAsync(ct)) unites[papier] = rd.Texte(0);

        var suivant = actuels.Select(a => a.Ligne).DefaultIfEmpty(0).Max();
        var lus = actuels.ToDictionary(a => a.Ligne);
        foreach (var e in elements)
        {
            // Élément inchangé : rien n'est réécrit (unité, feuille / bobine, indicateurs de commande gardés)
            if (e.Ligne > 0 && lus.TryGetValue(e.Ligne, out var avant)
                && empreinteDe([ElementsDossierService.Normaliser(avant)]) == empreinteDe([e])) continue;
            var unite = e.Papier is { } p && unites.TryGetValue(p, out var u) && u != "" ? u : e.FeuilleOuBobine == "F" ? "UN" : "ML";
            var zones = new Dictionary<string, object?>
            {
                ["F3DESI"] = e.Designation, ["F3SORT"] = e.Sorte, ["F3SSOR"] = e.SousSorte, ["F3PAP"] = e.Papier ?? 0, ["F3GRAM"] = e.Grammage ?? 0,
                ["F3COUL"] = e.Coloris, ["F3PROV"] = e.Provenance, ["F3FOU"] = e.Fournisseur ?? 0, ["F3LRFF"] = e.LargeurFini ?? 0m,
                ["F3HAFF"] = e.HauteurFini ?? 0m, ["F3LRFO"] = e.LargeurOuvert ?? 0m, ["F3HAFO"] = e.HauteurOuvert ?? 0m, ["F3LRFT"] = e.LargeurTirage ?? 0,
                ["F3HAFT"] = e.HauteurTirage ?? 0, ["F3LRFP"] = e.LargeurPapier ?? 0, ["F3HAFP"] = e.HauteurPapier ?? 0, ["F3SECP"] = e.Machine,
                ["F3POSE"] = e.Poses ?? 0, ["F3IDEM"] = e.Idem ?? 1, ["F3PAGE"] = e.Pages ?? 1, ["F3PLI"] = e.Pli, ["F3CRO"] = e.CouleursRecto ?? 0,
                ["F3CVO"] = e.CouleursVerso ?? 0, ["F3GACV"] = e.GacheVariable ?? 0, ["F3NTRG"] = e.GacheFixe ?? 0, ["F3NBFT"] = e.NbFeuilles ?? 0,
                ["F3QTEE"] = e.QuantiteElement ?? 0, ["F3FOUB"] = e.FeuilleOuBobine, ["F3US"] = unite,
                ["F3BCK"] = e.Bck, ["F33CFF"] = e.Cote3Fini ?? 0m, ["F3CBAS"] = e.CouleursBascule ?? 0, ["F3PQDF"] = e.PlaquesDifferentes ?? 0,
                ["F3CLDF"] = e.CouleursDifferentes ?? 0, ["F3FOND"] = e.FondPerdu, ["F3TFON"] = e.TailleFondPerdu ?? 0m, ["F3DOUG"] = e.Depassant,
                ["F3TDG"] = e.TailleDepassant ?? 0m, ["F3POSL"] = e.PosesLargeur ?? 0, ["F3POSH"] = e.PosesHauteur ?? 0, ["F3TYBA"] = e.TypeBascule,
                ["F3LOUH"] = e.SensPoses, ["F3BOFL"] = e.BordFeuille ?? 0, ["F3PRPI"] = e.PrisePince ?? 0, ["F3FIPR"] = e.FinPression ?? 0,
            };
            int ligne;
            if (e.Ligne > 0)
            {
                ligne = e.Ligne;
                var noms = zones.Keys.ToList();
                await Executer($"""
                    UPDATE {b}.AB003 SET {string.Join(", ", noms.Select(n => n + " = ?"))}
                    WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ?
                    """, [.. noms.Select(n => Texte(zones[n])), societe, numero, cle, ligne]);
            }
            else
            {
                ligne = ++suivant;
                var nouveau = new Dictionary<string, object?>(zones.ToDictionary(z => z.Key, z => Texte(z.Value)))
                {
                    ["RSOC"] = societe, ["RDOSS"] = numero, ["F3DCLE"] = cle, ["F3LIG"] = ligne, ["F3WRES"] = "N", ["F3WCDE"] = "N", ["F3VIR"] = "N",
                };
                await TablesDb2.InsererAsync(cnx, tx, b, "AB003", nouveau, ct);
            }

            // Outils (AB003C) et libellés des couleurs (AB0031, codes couleur gardés) : mis à jour, créés s'ils manquent
            foreach (var (table, valeurs) in new[]
                     {
                         ("AB003C", new Dictionary<string, object?> { ["F3NOUT"] = e.Outil ?? 0, ["F3NOU1"] = e.OutilSupplementaire1 ?? 0,
                             ["F3NOU2"] = e.OutilSupplementaire2 ?? 0 }),
                         ("AB0031", new Dictionary<string, object?> { ["F3LBR1"] = Texte(e.CouleursRecto1), ["F3LBR2"] = Texte(e.CouleursRecto2),
                             ["F3LBV1"] = Texte(e.CouleursVerso1), ["F3LBV2"] = Texte(e.CouleursVerso2) }),
                     })
            {
                if (await Executer($"""
                        UPDATE {b}.{table} SET {string.Join(", ", valeurs.Keys.Select(n => n + " = ?"))}
                        WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ?
                        """, [.. valeurs.Values, societe, numero, cle, ligne]) == 0)
                    await TablesDb2.InsererAsync(cnx, tx, b, table,
                        new Dictionary<string, object?>(valeurs) { ["RSOC"] = societe, ["RDOSS"] = numero, ["F3DCLE"] = cle, ["F3LIG"] = ligne }, ct);
            }

            // Plaques (AB003B : une ligne par élément)
            await Executer($"DELETE FROM {b}.AB003B WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ?", societe, numero, cle, ligne);
            await Executer($"INSERT INTO {b}.AB003B (RSOC, RDOSS, F3DCLE, F3LIG, F3PLQ) VALUES (?, ?, ?, ?, ?)", societe, numero, cle, ligne, e.Plaques ?? 0);

            // Papier à commander / réserver si la provenance est S ou N, sinon plus (sauf déjà commandé / réservé)
            var aTraiter = e.Provenance is "S" or "N" ? "O" : "N";
            await Executer($"""
                UPDATE {b}.AB003 SET F3WCDE = CASE WHEN F3CDE = 0 THEN ? ELSE F3WCDE END, F3WRES = CASE WHEN F3RES = 0 THEN ? ELSE F3WRES END
                WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3LIG = ?
                """, aTraiter, aTraiter, societe, numero, cle, ligne);
        }

        // Tours, mètres et quantité de papier de tous les éléments
        await RecalculElementsDb2.RecalculerAsync(cnx, tx, b, societe, numero, cle, ct);

        // Répartition planche d'un dossier d'un seul élément et d'un seul article stocké (fin de DOS520)
        await RepartitionAutomatiqueDb2.GenererAsync(cnx, tx, b, societe, numero, cle, ct);

        // Historique d'un dossier modifié après le jour de sa saisie (DOS040 « PA »)
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "PA", dateDossier, maintenant, ct);
    }

    // Texte vide envoyé en blanc (zones CHAR de l'AS400)
    private static object? Texte(object? v) => v is string s && s == "" ? " " : v;

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    // DOS520 R12 : nombre d'éléments à réserver / à commander, sauf si la société ne le propose pas (STO005.PSOPT3 = O)
    public async Task<PapierATraiter> PapierATraiterAsync(int societe, int numero, string cle, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT PSOPT3 FROM {Bib}.STO005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct) && rd.Texte(0) == "O") return new PapierATraiter(0, 0);
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT SUM(CASE WHEN F3WRES = 'O' AND F3RES = 0 THEN 1 ELSE 0 END), SUM(CASE WHEN F3WCDE = 'O' AND F3CDE = 0 THEN 1 ELSE 0 END)
            FROM {Bib}.AB003 WHERE RSOC = ? AND RDOSS = ? AND F3DCLE = ? AND F3PROV IN ('S', 'N') AND F3PAP NOT IN (0, 999999)
            """, ct, societe, numero, cle))
            return await rd.ReadAsync(ct) ? new PapierATraiter(rd.Entier(0), rd.Entier(1)) : new PapierATraiter(0, 0);
    }
}
