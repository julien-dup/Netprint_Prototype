using NetPrint.Modules.Production.Donnees;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P3e : papier des éléments à réserver / commander après l'enregistrement (DOS520 R12)
public sealed class PapierATraiterTests
{
    // Dossier dont un élément en provenance S ou N attend sa réservation : compté (sauf société en STO005.PSOPT3 = O)
    [FactDb2]
    public async Task Elements_a_reserver_comptes()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int societe, numero; string cle, option;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT e.RSOC, e.RDOSS, e.F3DCLE, COALESCE((SELECT MAX(s.PSOPT3) FROM {b}.STO005 s WHERE s.RSOC = e.RSOC), ' ')
            FROM {b}.AB003 e WHERE e.F3PROV IN ('S', 'N') AND e.F3WRES = 'O' AND e.F3RES = 0 AND e.F3PAP NOT IN (0, 999999) ORDER BY e.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (societe, numero, cle, option) = (rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3));
        }
        var papier = await new ElementsDossierDb2(BaseDeTest.Configuration).PapierATraiterAsync(societe, numero, cle, default);
        if (option == "O") Assert.True(papier.Rien);
        else Assert.True(papier.AReserver >= 1);
    }
}
