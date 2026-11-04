using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Recherche d'articles de la ligne de commande contre SPF010 (lecture seule) : chaque critère ne ramène que des articles
// qui le respectent, et retrouve un article choisi au hasard par son client, son format et sa référence imprimée
public class RechercheArticlesDb2Tests
{
    [FactDb2]
    public async Task Criteres_client_reference_imprimee_et_format()
    {
        // Un article avec client, référence imprimée et format complets
        (string Article, string Indice, string Ref, decimal L, decimal H, decimal C, int Gen, int Cli) cible;
        await using (var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2")))
        {
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = """
                SELECT AARTIC, AINDIC, ARFIMP, ALRFF, AHAFF, A3COTE, AGEN, ACLI FROM NP11F.SPF010
                WHERE RSOC = ? AND ACLI <> 0 AND ARFIMP <> '' AND ALRFF > 0 AND AHAFF > 0 AND A3COTE > 0 AND AREMPL NOT IN ('C', 'O')
                ORDER BY AARTIC FETCH FIRST 1 ROW ONLY
                """;
            cmd.Parameters.AddWithValue("a", BaseDeTest.Societe);
            await using var rd = await cmd.ExecuteReaderAsync();
            Assert.True(await rd.ReadAsync(), "aucun article d'essai avec client, référence imprimée et format");
            cible = (rd.GetString(0).Trim(), rd.GetString(1).Trim(), rd.GetString(2).Trim(), rd.GetDecimal(3), rd.GetDecimal(4),
                rd.GetDecimal(5), Convert.ToInt32(rd.GetValue(6)), Convert.ToInt32(rd.GetValue(7)));
        }
        var donnees = new LignesCommandeDb2(BaseDeTest.Configuration);

        // Client seul : rien que ses articles
        var duClient = await donnees.RechercherArticlesAsync(BaseDeTest.Societe, new CriteresArticles(cible.Gen, cible.Cli), default);
        Assert.Contains(duClient.Lignes, a => a.Article == cible.Article && a.Indice == cible.Indice);
        Assert.All(duClient.Lignes, a => Assert.True(a.CompteGeneral == cible.Gen && a.CompteClient == cible.Cli));
        Assert.All(duClient.Lignes, a => Assert.False(a.Remplace));

        // Format exact : les trois cotes
        var format = await donnees.RechercherArticlesAsync(BaseDeTest.Societe,
            new CriteresArticles(Largeur: cible.L, Hauteur: cible.H, TroisiemeCote: cible.C), default);
        Assert.Contains(format.Lignes, a => a.Article == cible.Article);
        Assert.All(format.Lignes, a => Assert.True(a.Largeur == cible.L && a.Hauteur == cible.H && a.TroisiemeCote == cible.C));

        // Référence imprimée (mots, casse indifférente) et début du code article
        var reference = await donnees.RechercherArticlesAsync(BaseDeTest.Societe,
            new CriteresArticles(ReferenceImprime: cible.Ref.ToLowerInvariant(), Article: cible.Article[..Math.Min(3, cible.Article.Length)]), default);
        Assert.Contains(reference.Lignes, a => a.Article == cible.Article);
        Assert.All(reference.Lignes, a => Assert.StartsWith(cible.Article[..Math.Min(3, cible.Article.Length)], a.Article));
    }
}
