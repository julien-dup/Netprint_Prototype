using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P4a : texte libre d'un dossier (DOS596, AB0014)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class TexteLibreDossierTests
{
    [Fact]
    public void Texte_colle_decoupe_en_lignes_de_74_aux_espaces()
    {
        var mots = string.Join(" ", Enumerable.Repeat("étiquette", 20));   // 199 caractères
        var lignes = TexteLibreDossierService.Decouper($"Titre\r\n\r\n{mots}").ToList();
        Assert.Equal("Titre", lignes[0]);
        Assert.Equal("", lignes[1]);
        Assert.All(lignes, l => Assert.True(l.Length <= 74));
        Assert.Equal(mots, string.Join(" ", lignes.Skip(2)));
        Assert.Equal(74, TexteLibreDossierService.Decouper(new string('x', 100)).First().Length);   // sans espace : coupé net
        Assert.Equal(["   " + new string('x', 71), new string('x', 9)], TexteLibreDossierService.Decouper("   " + new string('x', 80)));   // retrait gardé
        Assert.Equal(["un", "deux"], TexteLibreDossierService.Decouper("un\u0085deux"));
    }

    [Fact]
    public void Lignes_vides_de_la_fin_retirees_et_gras_garde()
    {
        var n = TexteLibreDossierService.Normaliser([new("Haut", true), new("  ", false), new("Bas  ", false), new("", false), new(" ", true)]);
        Assert.Equal([new LigneTexte("Haut", true), new LigneTexte("", false), new LigneTexte("Bas", false)], n);
    }

    // F18 : corps de l'offre coupé aux fins de ligne puis à 74 caractères, morceaux d'un caractère ou moins ignorés (SPOFR)
    [Fact]
    public void Corps_de_l_offre_en_lignes()
    {
        var lignes = TexteLibreDossierService.LignesOffre("Madame, Monsieur,\n\nVoici notre offre.\r\n" + new string('x', 80));
        Assert.Equal(["Madame, Monsieur,", "Voici notre offre.", new string('x', 74), "xxxxxx"], lignes.Select(l => l.Texte));
        Assert.Empty(TexteLibreDossierService.LignesOffre(""));
        Assert.Equal(["Ligne"], TexteLibreDossierService.LignesOffre("-" + (char)10 + "Ligne").Select(l => l.Texte));
    }

    // Dossier récent de la société 22 avec un texte libre : une ligne modifiée, une ajoutée en gras, dans une transaction annulée

    [FactDb2Ecriture]
    public async Task Texte_reecrit_et_historique_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a WHERE a.RSOC = 22 AND a.CCTYPC = '2' AND a.CCTAGS = ' ' AND a.CCDATA >= 2025
              AND (SELECT COUNT(*) FROM {b}.AB0014 t WHERE t.RSOC = a.RSOC AND t.RDOSS = a.RDOSS AND t.F14CLE = a.CCDCLE) BETWEEN 2 AND 40
            ORDER BY a.CCDATA, a.CCDATM, a.CCDATJ FETCH FIRST 1 ROW ONLY
            """, []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var lu = await new TexteLibreDossierDb2(BaseDeTest.Configuration).LireAsync(22, numero, cle, null, default);
        Assert.NotNull(lu);
        var empreinte = TexteLibreDossierService.Empreinte(lu.Lignes);
        var saisies = lu.Lignes.ToList();
        saisies[0] = saisies[0] with { Texte = "ESSAI P4A" };
        saisies.Add(new LigneTexte("LIGNE AJOUTEE", true));
        saisies = TexteLibreDossierService.Normaliser(saisies);

        async Task<int> Compter(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string dossier = "RSOC = 22 AND RDOSS = ? AND F14CLE = ?";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await TexteLibreDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, "ESSAI", numero, cle, saisies, empreinte, TexteLibreDossierService.Empreinte,
                DateTime.Now, default);
            Assert.Equal(saisies.Count, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0014 WHERE {dossier}", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0014 WHERE {dossier} AND F14LIG = 1 AND F14TXT = 'ESSAI P4A'", numero, cle));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB0014 WHERE {dossier} AND F14LIG = ? AND F14DB = 'O'", numero, cle, saisies.Count));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DOS040 WHERE RSOC = 22 AND RDOSS = ? AND HICLE = ? AND HITYPM = 'TX' AND HIINAM = 'ESS'", numero, cle));

            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => TexteLibreDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, "ESSAI", numero, cle,
                saisies, empreinte, TexteLibreDossierService.Empreinte, DateTime.Now, default));
            Assert.Contains("modifié par un autre utilisateur", ex.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB0014 WHERE {dossier} AND F14TXT = 'ESSAI P4A'", numero, cle));
        Assert.Equal(lu.Lignes.Count, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB0014 WHERE {dossier}", numero, cle));
    }
}
