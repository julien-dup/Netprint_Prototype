using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Historique des modifications d'un dossier (DOS040), écrit par chaque programme de saisie d'un chapitre quand le dossier date
// d'avant le jour (DATDOS < DATSYS) : PA éléments (DOS520), TX texte libre (DOS596), FA données de fabrication (DOS570),
// MA matières (DOS530), TT texte technique (DOS560)… Auteur : initiales du profil (AI00F.ACINI, PINAT du RPG), sinon ses
// 3 premiers caractères. Clé de DOS040 : société, dossier, clé, date, heure (sans le type) :
// déjà une ligne de ce type à cette seconde → rien ; une ligne d'un autre type → seconde suivante libre (jusqu'à 5 essais).
// =====================================================================
internal static class HistoriqueDossierDb2
{
    public static async Task AjouterAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        int compteGeneral, int compteClient, string profil, string type, int dateDossier, DateTime maintenant, CancellationToken ct)
    {
        if (BaseDb2.DateAAAAMMJJ(dateDossier) is not { } dd || dd >= DateOnly.FromDateTime(maintenant)) return;
        for (var essai = 0; essai < 5; essai++)
        {
            var t = maintenant.AddSeconds(essai);
            if (t.Date != maintenant.Date) return;
            var heure = t.Hour * 10000 + t.Minute * 100 + t.Second;
            string? present = null;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT HITYPM FROM {b}.DOS040 WHERE RSOC = ? AND RDOSS = ? AND HICLE = ? AND HIDTMA = ? AND HIDTMM = ? AND HIDTMJ = ? AND HIHEUR = ?
                """, ct, societe, numero, cle, t.Year, t.Month, t.Day, heure))
                if (await rd.ReadAsync(ct)) present = rd.Texte(0);
            if (present == type) return;
            if (present is not null) continue;
            await Inserer(t, heure);
            return;
        }

        async Task Inserer(DateTime maintenant, int heure)
        {
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            INSERT INTO {b}.DOS040 (RSOC, RDOSS, HICLE, HIGEN, HICLI, HIINAM, HITYPM, HIDTMA, HIDTMM, HIDTMJ, HIHEUR)
            SELECT CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), CAST(? AS NUMERIC(6, 0)), CAST(? AS NUMERIC(7, 0)),
                   COALESCE((SELECT MIN(i.ACINI) FROM {b}.AI00F i WHERE i.RPRF = ?), CAST(? AS CHAR(3))), CAST(? AS CHAR(2)), CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(2, 0)), CAST(? AS NUMERIC(2, 0)),
                   CAST(? AS NUMERIC(6, 0))
            FROM SYSIBM.SYSDUMMY1
            WHERE NOT EXISTS (SELECT 1 FROM {b}.DOS040 WHERE RSOC = ? AND RDOSS = ? AND HICLE = ? AND HIDTMA = ? AND HIDTMM = ?
                              AND HIDTMJ = ? AND HIHEUR = ?)
            """, [societe, numero, cle, compteGeneral, compteClient, profil, profil.Length > 3 ? profil[..3] : profil, type, maintenant.Year, maintenant.Month,
                maintenant.Day, heure, societe, numero, cle, maintenant.Year, maintenant.Month, maintenant.Day, heure]);
        await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
