using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Texte libre d'un dossier (AB0014 : RSOC, RDOSS, F14CLE, F14LIG, F14TXT 74, F14DB), lu et réécrit en une transaction (DOS596)
internal sealed class TexteLibreDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<TexteLibreLu?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        TexteLibreLu? lu;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCTYPC, a.CCDES1, a.CCTAGS FROM {Bib}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            lu = new TexteLibreLu(numero, cle, rd.Texte(0) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple, rd.Texte(1), rd.Texte(2) != "",
                false, [], "");
        }
        return lu with { Lignes = await LignesAsync(cnx, null, Bib, societe, numero, cle, ct) };
    }

    private static async Task<List<LigneTexte>> LignesAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        var lignes = new List<LigneTexte>();
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT F14TXT, F14DB FROM {b}.AB0014 WHERE RSOC = ? AND RDOSS = ? AND F14CLE = ? ORDER BY F14LIG
            """, ct, societe, numero, cle);
        // Seuls les blancs de fin sont retirés : le retrait en début de ligne fait partie de la mise en page
        while (await rd.ReadAsync(ct)) lignes.Add(new LigneTexte(Convert.ToString(rd.GetValue(0))?.TrimEnd() ?? "", rd.Texte(1) == "O"));
        return lignes;
    }

    public async Task EnregistrerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<LigneTexte> lignes, string empreinte,
        Func<IEnumerable<LigneTexte>, string> empreinteDe, int? representant, CancellationToken ct)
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

    // Dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero,
        string cle, IReadOnlyList<LigneTexte> lignes, string empreinte, Func<IEnumerable<LigneTexte>, string> empreinteDe, DateTime maintenant,
        CancellationToken ct, int? representant = null)
    {
        int dateDossier, compteGeneral, compteClient;
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT a.CCTAGS, a.CCDATA * 10000 + a.CCDATM * 100 + a.CCDATJ, a.RGEN, a.RCLI FROM {b}.AB001 a
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)} WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
            if (rd.Texte(0) != "") throw new RegleMetierException("Le dossier est soldé : son texte libre ne peut plus être modifié.");
            (dateDossier, compteGeneral, compteClient) = (rd.Entier(1), rd.Entier(2), rd.Entier(3));
        }
        if (empreinteDe(await LignesAsync(cnx, tx, b, societe, numero, cle, ct)) != empreinte)
            throw new RegleMetierException("Le texte libre a été modifié par un autre utilisateur depuis son ouverture : rechargez le dossier.");

        await using (var cmd = Db2Production.Commande(cnx, tx, $"DELETE FROM {b}.AB0014 WHERE RSOC = ? AND RDOSS = ? AND F14CLE = ?",
                         [societe, numero, cle]))
            await cmd.ExecuteNonQueryAsync(ct);
        // Lignes insérées par paquets de 100 (un aller-retour par paquet, pendant que l'en-tête est verrouillé)
        foreach (var paquet in lignes.Select((l, i) => (Ligne: l, Numero: i + 1)).Chunk(100))
        {
            await using var cmd = Db2Production.Commande(cnx, tx, $"""
                INSERT INTO {b}.AB0014 (RSOC, RDOSS, F14CLE, F14LIG, F14TXT, F14DB) VALUES {string.Join(", ", paquet.Select(_ => "(?, ?, ?, ?, ?, ?)"))}
                """, [.. paquet.SelectMany(p => new object?[] { societe, numero, cle, p.Numero, p.Ligne.Texte == "" ? " " : p.Ligne.Texte,
                    p.Ligne.Gras ? "O" : "N" })]);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "TX", dateDossier, maintenant, ct);
    }
}
