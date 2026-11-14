using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P4c : matières d'un dossier (DOS530, AB002)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class MatieresDossierTests
{
    private static List<string> Zones(params LigneMatiereDossier[] lignes)
    {
        var n = lignes.Select(MatieresDossierService.Normaliser).ToList();
        return [.. MatieresDossierService.Controler(n, [.. n.Select(_ => new ReferencesMatiere(false, false))]).Select(e => $"{e.Index}:{e.Zone}")];
    }

    [Fact]
    public void Controles_de_SPCTL() =>
        Assert.Equal(["0:Matiere", "0:Quantite", "1:Libelle", "1:Fournisseur", "2:Commentaire"], Zones(
            new LigneMatiereDossier { Matiere = 1234 },                                                        // matière inconnue, pas de quantité
            new LigneMatiereDossier { Matiere = 999999, Fournisseur = 12, Quantite = 5 },                      // non codée sans libellé, fournisseur inconnu
            new LigneMatiereDossier { Texte = true, Commentaire = "  " }));                                     // texte vide

    [Fact]
    public void Non_codee_avec_libelle_acceptee() =>
        Assert.Empty(Zones(new LigneMatiereDossier { Matiere = 999999, Libelle = "Adhésif double face", Quantite = 2.5m }));

    // Dossier récent de la société 22 avec des matières non réservées : quantité modifiée, matière non codée et texte ajoutés,
    // dernière ligne supprimée, dans une transaction annulée
    [FactDb2Ecriture]
    public async Task Matieres_enregistrees_et_historique_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null, $"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a WHERE a.RSOC = 22 AND a.CCTAGS = ' ' AND a.CCDATA >= 2025
              AND (SELECT COUNT(*) FROM {b}.AB002 m WHERE m.RSOC = a.RSOC AND m.RDOSS = a.RDOSS AND m.F2DCLE = a.CCDCLE AND m.F2RES = 0 AND m.F2LTXT <> 'O') >= 2
              AND (SELECT COUNT(*) FROM {b}.AB002 m WHERE m.RSOC = a.RSOC AND m.RDOSS = a.RDOSS AND m.F2DCLE = a.CCDCLE AND m.F2RES <> 0) = 0
            ORDER BY a.CCDATA, a.CCDATM FETCH FIRST 1 ROW ONLY
            """, []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var lu = await new MatieresDossierDb2(BaseDeTest.Configuration).LireAsync(22, numero, cle, null, default);
        Assert.NotNull(lu);
        var empreinte = MatieresDossierService.Empreinte(lu.Lignes);
        var maximum = lu.Lignes.Max(l => l.Ligne);
        var saisies = lu.Lignes.Take(lu.Lignes.Count - 1).Select(l => l.Copier()).ToList();
        var modifiee = saisies.First(l => !l.Texte);
        modifiee.Quantite = 4321;
        saisies.Add(new LigneMatiereDossier { Matiere = 999999, Libelle = "ESSAI P4C", Quantite = 3 });
        saisies.Add(new LigneMatiereDossier { Texte = true, Commentaire = "TEXTE P4C" });
        saisies = [.. saisies.Select(MatieresDossierService.Normaliser)];

        async Task<int> Compter(OdbcTransaction? tx, string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string dossier = "RSOC = 22 AND RDOSS = ? AND F2DCLE = ?";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await MatieresDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, "ESSAI", numero, cle, saisies, empreinte, MatieresDossierService.Empreinte,
                DateTime.Now, default);
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {dossier} AND F2LIG = ? AND F2QTE = 4321", numero, cle, modifiee.Ligne));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {dossier} AND F2LIG = ?", numero, cle, lu.Lignes[^1].Ligne));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {dossier} AND F2LIG = ? AND F2MAT = 999999 AND F2LIB = 'ESSAI P4C' AND F2WRES = 'N'",
                numero, cle, maximum + 1));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {dossier} AND F2LIG = ? AND F2LTXT = 'O' AND F2TXT = 'TEXTE P4C'",
                numero, cle, maximum + 2));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DOS040 WHERE RSOC = 22 AND RDOSS = ? AND HICLE = ? AND HITYPM = 'MA'", numero, cle));

            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => MatieresDossierDb2.EnregistrerDansAsync(cnx, tx, b, 22, "ESSAI", numero, cle,
                saisies, empreinte, MatieresDossierService.Empreinte, DateTime.Now, default));
            Assert.Contains("modifiées par un autre utilisateur", ex.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(lu.Lignes.Count, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB002 WHERE {dossier}", numero, cle));
    }
}
