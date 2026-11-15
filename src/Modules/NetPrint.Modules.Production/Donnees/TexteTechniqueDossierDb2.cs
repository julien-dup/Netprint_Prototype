using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Texte technique d'un dossier (AB0011 : CCTXT1..8, CCIARC, CCIBL, CCIFAC), lu et enregistré en une transaction (DOS560)
internal sealed class TexteTechniqueDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private const string Colonnes = "CCTXT1, CCTXT2, CCTXT3, CCTXT4, CCTXT5, CCTXT6, CCTXT7, CCTXT8, CCIARC, CCIBL, CCIFAC";

    public async Task<TexteTechniqueLu?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        TexteTechniqueLu lu;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCTYPC, a.CCDES1, a.CCTAGS FROM {Bib}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            lu = new TexteTechniqueLu(numero, cle, rd.Texte(0) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple, rd.Texte(1), rd.Texte(2) != "",
                false, new TexteTechnique(), "");
        }
        return lu with { Texte = await TexteAsync(cnx, null, Bib, societe, numero, cle, ct) };
    }

    // Seuls les blancs de fin sont retirés (retrait gardé) ; indicateurs à blanc → N, comme DOS560 à l'ouverture
    private static async Task<TexteTechnique> TexteAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        await using var rd = await Db2Production.Lire(cnx, tx, $"SELECT {Colonnes} FROM {b}.AB0011 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
            ct, societe, numero, cle);
        if (!await rd.ReadAsync(ct)) return new TexteTechnique();
        return new TexteTechnique
        {
            Texte = [.. Enumerable.Range(0, TexteTechnique.Lignes).Select(i => Convert.ToString(rd.GetValue(i))?.TrimEnd() ?? "")],
            SurArc = rd.Texte(8) == "O", SurBl = rd.Texte(9) == "O", SurFacture = rd.Texte(10) == "O",
        };
    }

    public async Task EnregistrerAsync(int societe, string profil, int numero, string cle, TexteTechnique texte, string empreinte,
        Func<TexteTechnique, string> empreinteDe, int? representant, CancellationToken ct)
    {
        await Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, texte, empreinte, empreinteDe, DateTime.Now, ct, representant), ct);
    }

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        TexteTechnique t, string empreinte, Func<TexteTechnique, string> empreinteDe, DateTime maintenant, CancellationToken ct, int? representant = null)
    {
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "son texte technique ne peut plus être modifié", ct);
        var actuel = await TexteAsync(cnx, tx, b, societe, numero, cle, ct);
        if (empreinteDe(actuel) != empreinte)
            throw new RegleMetierException("Le texte technique a été modifié par un autre utilisateur depuis son ouverture : rechargez le dossier.");
        // Rien de changé (ou texte vide sans ligne AB0011) : rien n'est écrit, pas d'historique (comme la saisie des commandes)
        if (empreinteDe(t) == empreinte) return;

        static object Blanc(string v) => v == "" ? " " : v;
        var zones = new Dictionary<string, object?>();
        for (var i = 0; i < TexteTechnique.Lignes; i++) zones[$"CCTXT{i + 1}"] = Blanc(t.Texte[i]);
        (zones["CCIARC"], zones["CCIBL"], zones["CCIFAC"]) = (t.SurArc ? "O" : "N", t.SurBl ? "O" : "N", t.SurFacture ? "O" : "N");
        int modifiees;
        await using (var cmd = Db2Production.Commande(cnx, tx, $"""
            UPDATE {b}.AB0011 SET {string.Join(", ", zones.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, [.. zones.Values, societe, numero, cle]))
            modifiees = await cmd.ExecuteNonQueryAsync(ct);
        if (modifiees == 0)
            await TablesDb2.InsererAsync(cnx, tx, b, "AB0011",
                new Dictionary<string, object?>(zones) { ["RSOC"] = societe, ["RDOSS"] = numero, ["CCDCLE"] = cle }, ct);
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "TT", dateDossier, maintenant, ct);
    }
}
