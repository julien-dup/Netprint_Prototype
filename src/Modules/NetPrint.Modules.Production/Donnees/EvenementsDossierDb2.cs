using System.Data.Odbc;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Événement d'un dossier (AB0019), écrit comme TRTMSG : n° de ligne suivant du dossier, date du jour, profil, FAPGM = O.
// Les e-mails que TRTMSG envoie ensuite (destinataires DOS030) : MessagesEvenements, après la transaction.
internal static class EvenementsDossierDb2
{
    public static async Task AjouterAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle, string type,
        string texte1, string texte2, string profil, DateTime maintenant, CancellationToken ct, ICollection<EvenementDossier>? ecrits = null)
    {
        static object Blanc(string v, int n) => v == "" ? " " : v.Length > n ? v[..n] : v;
        var ligne = 1;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT COALESCE(MAX(FALIG), 0) + 1 FROM {b}.AB0019 WHERE RSOC = ? AND RDOSS = ? AND FADCLE = ?",
                         ct, societe, numero, cle))
            if (await rd.ReadAsync(ct)) ligne = rd.Entier(0);
        await TablesDb2.InsererAsync(cnx, tx, b, "AB0019", new Dictionary<string, object?>
        {
            ["RSOC"] = societe, ["RDOSS"] = numero, ["FADCLE"] = cle, ["FALIG"] = ligne, ["FATE"] = type,
            ["FADATE"] = BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant)), ["FATXT1"] = Blanc(texte1, 50), ["FATXT2"] = Blanc(texte2, 200),
            ["FAPROF"] = Blanc(profil.ToUpperInvariant(), 10), ["FAPGM"] = "O", ["FAMATR"] = 0,
        }, ct);
        ecrits?.Add(new EvenementDossier(type, texte1, texte2));                 // écrit : e-mails internes après la validation
    }
}
