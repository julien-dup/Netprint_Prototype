using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Matières d'un dossier (AB002, libellés C000F, fournisseurs B500F), lues et enregistrées en une transaction (DOS530)
internal sealed class MatieresDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<MatieresDossierLues?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        MatieresDossierLues lu;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCTYPC, a.CCDES1, a.CCTAGS FROM {Bib}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            lu = new MatieresDossierLues(numero, cle, rd.Texte(0) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple, rd.Texte(1), rd.Texte(2) != "",
                false, [], "");
        }
        return lu with { Lignes = await LignesAsync(cnx, null, Bib, societe, numero, cle, ct) };
    }

    private static async Task<List<LigneMatiereDossier>> LignesAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var lignes = new List<LigneMatiereDossier>();
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT m.F2LIG, m.F2LTXT, m.F2MAT, m.F2LIB, m.F2FRN, m.F2QTE, m.F2TXT, m.F2RES, COALESCE(c.GNOM, ''), COALESCE(c.GUS, ''),
                   COALESCE(f.PRS, '')
            FROM {b}.AB002 m
            LEFT OUTER JOIN {b}.C000F c ON c.RSOC = m.RSOC AND c.RMATIE = m.F2MAT AND m.F2MAT NOT IN (0, 999999)
            LEFT OUTER JOIN {b}.B500F f ON f.RSOC = m.RSOC AND f.RFOURN = m.F2FRN AND m.F2FRN <> 0
            WHERE m.RSOC = ? AND m.RDOSS = ? AND m.F2DCLE = ? ORDER BY m.F2LIG
            """, ct, societe, numero, cle);
        while (await rd.ReadAsync(ct))
        {
            var texte = rd.Texte(1) == "O";
            var matiere = rd.Entier(2);
            lignes.Add(new LigneMatiereDossier
            {
                Ligne = rd.Entier(0), Texte = texte, Matiere = texte || matiere == 0 ? null : matiere,
                Libelle = matiere is MatieresDossierService.NonCodee or 0 ? rd.Texte(3) : rd.Texte(8), Fournisseur = rd.Entier(4) is var f && f != 0 ? f : null,
                Quantite = texte ? null : rd.Nombre(5), Commentaire = texte ? rd.Texte(6) : "", Reservee = rd.Entier(7) != 0, Unite = rd.Texte(9),
                NomFournisseur = rd.Texte(10),
            });
        }
        return lignes;
    }

    // Existence des matières codées (C000F) et des fournisseurs (B500F) de chaque ligne
    public async Task<IReadOnlyList<ReferencesMatiere>> VerifierAsync(int societe, IReadOnlyList<LigneMatiereDossier> lignes, CancellationToken ct)
    {
        var b = Bib;
        var matieres = lignes.Where(l => l.Matiere is > 0 and < MatieresDossierService.NonCodee).Select(l => l.Matiere!.Value).Distinct().ToList();
        var fournisseurs = lignes.Where(l => l.Fournisseur is > 0 and <= 999).Select(l => l.Fournisseur!.Value).Distinct().ToList();
        var matieresConnues = new HashSet<int>();
        var fournisseursConnus = new HashSet<int>();
        if (matieres.Count + fournisseurs.Count > 0)
        {
            await using var cnx = BaseDb2.Connexion(config);
            await cnx.OpenAsync(ct);
            async Task Lire(string sql, List<int> codes, HashSet<int> connus)
            {
                foreach (var paquet in codes.Chunk(100))
                {
                    await using var rd = await Db2Production.Lire(cnx, null, string.Format(sql, string.Join(", ", paquet.Select(_ => "?"))), ct,
                        [societe, .. paquet.Cast<object?>()]);
                    while (await rd.ReadAsync(ct)) connus.Add(rd.Entier(0));
                }
            }
            await Lire($"SELECT RMATIE FROM {b}.C000F WHERE RSOC = ? AND RMATIE IN ({{0}})", matieres, matieresConnues);
            await Lire($"SELECT RFOURN FROM {b}.B500F WHERE RSOC = ? AND RFOURN IN ({{0}})", fournisseurs, fournisseursConnus);
        }
        return [.. lignes.Select(l => new ReferencesMatiere(
            l.Matiere is not (> 0 and < MatieresDossierService.NonCodee) || matieresConnues.Contains(l.Matiere.Value),
            l.Fournisseur is not (> 0 and <= 999) || fournisseursConnus.Contains(l.Fournisseur.Value)))];
    }

    public async Task EnregistrerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<LigneMatiereDossier> lignes, string empreinte,
        Func<IEnumerable<LigneMatiereDossier>, string> empreinteDe, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var valide = false;
        try
        {
            await EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, lignes, empreinte, empreinteDe, DateTime.Now, ct, representant);
            await tx.CommitAsync(ct);
            valide = true;
        }
        finally
        {
            if (!valide) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        IReadOnlyList<LigneMatiereDossier> lignes, string empreinte, Func<IEnumerable<LigneMatiereDossier>, string> empreinteDe, DateTime maintenant,
        CancellationToken ct, int? representant = null)
    {
        async Task Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "ses matières ne peuvent plus être modifiées", ct);
        var actuelles = await LignesAsync(cnx, tx, b, societe, numero, cle, ct);
        if (empreinteDe(actuelles) != empreinte)
            throw new RegleMetierException("Les matières ont été modifiées par un autre utilisateur depuis leur ouverture : rechargez le dossier.");
        var lues = actuelles.ToDictionary(l => l.Ligne);

        // Lignes retirées : refus si réservées
        var gardees = lignes.Where(l => l.Ligne > 0).Select(l => l.Ligne).ToHashSet();
        foreach (var retiree in actuelles.Where(a => !gardees.Contains(a.Ligne)))
        {
            if (retiree.Reservee)
                throw new RegleMetierException($"La ligne {retiree.Ligne} ({retiree.Libelle}) est réservée en stock : elle ne peut pas être supprimée.");
            await Executer($"DELETE FROM {b}.AB002 WHERE RSOC = ? AND RDOSS = ? AND F2DCLE = ? AND F2LIG = ?", societe, numero, cle, retiree.Ligne);
        }

        static object Blanc(string v) => v == "" ? " " : v;
        var pris = actuelles.Select(a => a.Ligne).Where(n => gardees.Contains(n)).ToHashSet();
        var suivant = actuelles.Select(a => a.Ligne).DefaultIfEmpty(0).Max();
        int NumeroLibre()
        {
            // n° suivant le plus grand ; au-delà de 999 (n° jamais réutilisés), premier n° libre
            var n = suivant < MatieresDossierService.MaximumLignes ? ++suivant : Enumerable.Range(1, MatieresDossierService.MaximumLignes).FirstOrDefault(i => !pris.Contains(i));
            if (n == 0) throw new RegleMetierException($"Un dossier a au plus {MatieresDossierService.MaximumLignes} lignes de matières.");
            pris.Add(n);
            return n;
        }
        foreach (var l in lignes)
        {
            // Seules les zones du type de ligne sont écrites : le commentaire d'une matière et le libellé d'une matière codée,
            // écrits par d'autres programmes, sont gardés
            var zones = new Dictionary<string, object?> { ["F2LTXT"] = l.Texte ? "O" : "N" };
            if (l.Texte) zones["F2TXT"] = Blanc(l.Commentaire);
            else
            {
                (zones["F2MAT"], zones["F2FRN"], zones["F2QTE"]) = (l.Matiere ?? 0, l.Fournisseur ?? 0, l.Quantite ?? 0m);
                if (l.Matiere == MatieresDossierService.NonCodee) zones["F2LIB"] = Blanc(l.Libelle);
            }
            if (l.Ligne > 0 && lues.TryGetValue(l.Ligne, out var avant))
            {
                if (empreinteDe([MatieresDossierService.Normaliser(avant)]) == empreinteDe([l])) continue;   // inchangée
                if (avant.Reservee && (avant.Texte != l.Texte || avant.Matiere != l.Matiere || avant.Quantite != l.Quantite))
                    throw new RegleMetierException($"La ligne {l.Ligne} est réservée en stock : sa matière et sa quantité ne se modifient plus.");
                if (!avant.Reservee) zones["F2WRES"] = MatieresDossierService.AReserver(l);
                var noms = zones.Keys.ToList();
                await Executer($"""
                    UPDATE {b}.AB002 SET {string.Join(", ", noms.Select(n => n + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND F2DCLE = ? AND F2LIG = ?
                    """, [.. noms.Select(n => zones[n]), societe, numero, cle, l.Ligne]);
            }
            else
            {
                zones["F2WRES"] = MatieresDossierService.AReserver(l);
                await TablesDb2.InsererAsync(cnx, tx, b, "AB002",
                    new Dictionary<string, object?>(zones) { ["RSOC"] = societe, ["RDOSS"] = numero, ["F2DCLE"] = cle, ["F2LIG"] = NumeroLibre(), ["F2TSTO"] = " " }, ct);
            }
        }
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "MA", dateDossier, maintenant, ct);
    }
}
