using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Sous-traitances d'un dossier (AB006 ; fournisseurs B500F, opérations D000F, liens AZ00F), lues et enregistrées en une
// transaction (DOS540)
internal sealed class SousTraitancesDossierDb2(IConfiguration config)
{
    private const int NonCode = SousTraitancesDossierService.NonCode;
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<SousTraitancesLues?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        string designation;
        bool solde;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT TRIM(a.CCDES1), a.CCTAGS FROM {Bib}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (designation, solde) = (rd.Texte(0), rd.Texte(1) != "");
        }
        return new SousTraitancesLues(numero, cle, designation, solde, false, await LignesAsync(cnx, null, Bib, societe, numero, cle, ct), "");
    }

    // Libellé stocké, sinon celui du référentiel (R1 : fournisseur B500F.PRS, opération du lien AZ00F.HLIB, sinon D000F.OLIB) ;
    // sous-requêtes à une ligne : AZ00F peut avoir plusieurs lignes par fournisseur et opération (tarifs datés)
    private static async Task<List<LigneSousTraitanceDossier>> LignesAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var lignes = new List<LigneSousTraitanceDossier>();
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT s.F6LIG, s.F6LTXT, s.F6FRN, s.F6OPE, TRIM(s.F6LBF), TRIM(s.F6LBO), TRIM(s.F6TXT), s.F6QTE,
                   COALESCE(TRIM(f.PRS), ''),
                   COALESCE((SELECT TRIM(z.HLIB) FROM {b}.AZ00F z WHERE z.RSOC = s.RSOC AND z.RFOURN = s.F6FRN AND z.ROPE = s.F6OPE
                             AND s.F6FRN NOT IN (0, 999) AND z.HTAG <> '*' FETCH FIRST 1 ROW ONLY),
                            (SELECT TRIM(o.OLIB) FROM {b}.D000F o WHERE o.RSOC = s.RSOC AND o.ROPE = s.F6OPE AND s.F6OPE NOT IN (0, 999)), '')
            FROM {b}.AB006 s
            LEFT OUTER JOIN {b}.B500F f ON f.RSOC = s.RSOC AND f.RFOURN = s.F6FRN AND s.F6FRN NOT IN (0, 999)
            WHERE s.RSOC = ? AND s.RDOSS = ? AND s.F6DCLE = ? ORDER BY s.F6LIG
            """, ct, societe, numero, cle);
        while (await rd.ReadAsync(ct))
        {
            var texte = rd.Texte(1) == "O";
            lignes.Add(new LigneSousTraitanceDossier
            {
                Ligne = rd.Entier(0), Texte = texte, Fournisseur = texte || rd.Entier(2) == 0 ? null : rd.Entier(2),
                Operation = texte || rd.Entier(3) == 0 ? null : rd.Entier(3),
                LibelleFournisseur = rd.Texte(4) != "" ? rd.Texte(4) : rd.Texte(8), LibelleOperation = rd.Texte(5) != "" ? rd.Texte(5) : rd.Texte(9),
                Commentaire = texte ? rd.Texte(6) : "", Quantite = texte ? null : (long)rd.Nombre(7),
            });
        }
        return lignes;
    }

    // Libellés des fournisseurs (B500F) et des opérations codés : celui du lien AZ00F s'il existe, sinon D000F (R5)
    public async Task<IReadOnlyList<ReferencesSousTraitance>> VerifierAsync(int societe, IReadOnlyList<LigneSousTraitanceDossier> lignes, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        async Task<Dictionary<int, string>> Libelles(string sql, IEnumerable<int> codes)
        {
            var libelles = new Dictionary<int, string>();
            foreach (var paquet in codes.Distinct().Chunk(100))
            {
                await using var rd = await Db2Production.Lire(cnx, null, string.Format(sql, string.Join(", ", paquet.Select(_ => "?"))), ct,
                    [societe, .. paquet.Cast<object?>()]);
                while (await rd.ReadAsync(ct)) libelles[rd.Entier(0)] = rd.Texte(1);
            }
            return libelles;
        }
        var lignesCodees = lignes.Where(l => !l.Texte).ToList();
        var fournisseurs = await Libelles($"SELECT RFOURN, TRIM(PRS) FROM {b}.B500F WHERE RSOC = ? AND PTAG <> '*' AND RFOURN IN ({{0}})",
            lignesCodees.Where(l => l.Fournisseur is > 0 and < NonCode).Select(l => l.Fournisseur!.Value));
        var operations = await Libelles($"SELECT ROPE, TRIM(OLIB) FROM {b}.D000F WHERE RSOC = ? AND ROPE IN ({{0}})",
            lignesCodees.Where(l => l.Operation is > 0 and < NonCode).Select(l => l.Operation!.Value));
        var liens = new Dictionary<(int, int), string>();
        foreach (var (f, o) in lignesCodees.Where(l => l.Fournisseur is > 0 and < NonCode && l.Operation is > 0 and < NonCode)
                     .Select(l => (l.Fournisseur!.Value, l.Operation!.Value)).Distinct())
        {
            await using var rd = await Db2Production.Lire(cnx, null, $"SELECT TRIM(HLIB) FROM {b}.AZ00F WHERE RSOC = ? AND RFOURN = ? AND ROPE = ? AND HTAG <> '*' FETCH FIRST 1 ROW ONLY", ct,
                societe, f, o);
            if (await rd.ReadAsync(ct)) liens[(f, o)] = rd.Texte(0);
        }
        return [.. lignes.Select(l =>
        {
            if (l.Texte) return new ReferencesSousTraitance(null, null, false);
            var fournisseur = l.Fournisseur is { } f && fournisseurs.TryGetValue(f, out var nf) ? nf : null;
            var lien = l.Fournisseur is { } f2 && l.Operation is { } o2 && liens.TryGetValue((f2, o2), out var hl) ? hl : null;
            var operation = lien ?? (l.Operation is { } o && operations.TryGetValue(o, out var lo) ? lo : null);
            return new ReferencesSousTraitance(fournisseur, operation, lien is not null);
        })];
    }

    public Task EnregistrerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<LigneSousTraitanceDossier> lignes, string empreinte,
        Func<IEnumerable<LigneSousTraitanceDossier>, string> empreinteDe, int? representant, CancellationToken ct) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, lignes, empreinte,
            empreinteDe, DateTime.Now, representant, ct), ct);

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        IReadOnlyList<LigneSousTraitanceDossier> lignes, string empreinte, Func<IEnumerable<LigneSousTraitanceDossier>, string> empreinteDe, DateTime maintenant,
        int? representant, CancellationToken ct)
    {
        async Task Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "ses sous-traitances ne peuvent plus être modifiées", ct);
        var actuelles = await LignesAsync(cnx, tx, b, societe, numero, cle, ct);
        if (empreinteDe(actuelles) != empreinte)
            throw new RegleMetierException("Les sous-traitances ont été modifiées par un autre utilisateur depuis leur ouverture : rechargez le dossier.");
        if (empreinteDe(lignes) == empreinte) return;                      // rien de changé : rien d'écrit
        var lues = actuelles.ToDictionary(l => l.Ligne);

        var gardees = lignes.Where(l => l.Ligne > 0).Select(l => l.Ligne).ToHashSet();
        foreach (var retiree in actuelles.Where(a => !gardees.Contains(a.Ligne)))
            await Executer($"DELETE FROM {b}.AB006 WHERE RSOC = ? AND RDOSS = ? AND F6DCLE = ? AND F6LIG = ?", societe, numero, cle, retiree.Ligne);

        static object Blanc(string v) => v == "" ? " " : v;
        var pris = actuelles.Select(a => a.Ligne).Where(gardees.Contains).ToHashSet();
        var suivant = actuelles.Select(a => a.Ligne).DefaultIfEmpty(0).Max();
        int NumeroLibre()
        {
            var n = suivant < SousTraitancesDossierService.MaximumLignes ? ++suivant
                : Enumerable.Range(1, SousTraitancesDossierService.MaximumLignes).FirstOrDefault(i => !pris.Contains(i));
            if (n == 0) throw new RegleMetierException($"Un dossier a au plus {SousTraitancesDossierService.MaximumLignes} lignes de sous-traitance.");
            pris.Add(n);
            return n;
        }
        foreach (var l in lignes)
        {
            // Seules les zones du type de ligne sont écrites (comme les matières) : le texte d'une sous-traitance, écrit par
            // d'autres programmes, est gardé ; une ligne nouvelle reçoit toutes les zones
            var zones = new Dictionary<string, object?> { ["F6LTXT"] = l.Texte ? "O" : " " };
            if (l.Texte) zones["F6TXT"] = Blanc(l.Commentaire);
            else
                (zones["F6FRN"], zones["F6OPE"], zones["F6LBF"], zones["F6LBO"], zones["F6QTE"]) =
                    (l.Fournisseur ?? 0, l.Operation ?? 0, Blanc(l.LibelleFournisseur), Blanc(l.LibelleOperation), l.Quantite ?? 0);
            if (l.Ligne > 0 && lues.TryGetValue(l.Ligne, out var avant))
            {
                if (empreinteDe([SousTraitancesDossierService.Normaliser(avant)]) == empreinteDe([l])) continue;   // inchangée : libellés figés gardés
                await Executer($"""
                    UPDATE {b}.AB006 SET {string.Join(", ", zones.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND F6DCLE = ? AND F6LIG = ?
                    """, [.. zones.Values, societe, numero, cle, l.Ligne]);
            }
            else
                await TablesDb2.InsererAsync(cnx, tx, b, "AB006",
                    new Dictionary<string, object?>(zones) { ["RSOC"] = societe, ["RDOSS"] = numero, ["F6DCLE"] = cle, ["F6LIG"] = NumeroLibre() }, ct);
        }
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "ST", dateDossier, maintenant, ct);
    }
}
