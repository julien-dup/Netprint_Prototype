using System.Data.Odbc;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Tests;

// Écrit dans NP11F (tables de test PRTENT*) : NETPRINT_TESTS_ECRITURE=1. Nettoie ses propres lignes.
public class CorrespondancesEntraDb2Tests
{
    private const string Tenant = "00000000-0000-0000-0000-00000000e2e2";
    private const string Objet = "00000000-0000-0000-0000-00000000e2e3";
    private const string Auteur = "ESSAIENTRA";

    [FactDb2Ecriture]
    public async Task Ajout_doublon_lecture_modification_suppression_et_historique()
    {
        var config = BaseDeTest.Configuration;
        var bib = BaseDb2.Bibliotheque(config);
        var service = new CorrespondancesEntraDb2(config);
        try
        {
            await Nettoyer(config, bib);
            await service.EnregistrerOrganisationAsync(new OrganisationEntra(Tenant, "Organisation d'essai", true), Auteur);
            Assert.Equal("Organisation d'essai", (await service.OrganisationAsync(Tenant))!.Nom);

            var ligne = new CorrespondanceEntra(Tenant, Objet.ToUpperInvariant(), 8, "dlp", "Essai", DateTime.Now, Auteur, null);
            Assert.Null(await service.AjouterAsync(ligne, Auteur));
            Assert.Equal("Cet utilisateur a déjà un profil pour cette société.", await service.AjouterAsync(ligne, Auteur));

            var lues = await service.LignesAsync(Tenant, Objet);
            var lue = Assert.Single(lues);
            Assert.Equal((8, "DLP"), (lue.Societe, lue.Profil));
            Assert.Single(await service.RechercherAsync(new CriteresCorrespondances(Tenant, "dl", "ESS", 8)));

            Assert.Null(await service.ModifierAsync(lue, 0, "DLP2", Auteur));
            lue = Assert.Single(await service.LignesAsync(Tenant, Objet));
            Assert.Equal((0, "DLP2"), (lue.Societe, lue.Profil));
            Assert.Equal("DLP2", ResolutionProfil.Profil([lue], 31));

            await service.MarquerUtilisationAsync(Tenant, Objet, 0);
            Assert.NotNull(Assert.Single(await service.LignesAsync(Tenant, Objet)).UtiliseLe);

            await service.SupprimerAsync(lue, Auteur);
            Assert.Empty(await service.LignesAsync(Tenant, Objet));

            Assert.Equal(["A", "M", "O", "S"], await Actions(config, bib));
        }
        finally { await Nettoyer(config, bib); }
    }

    private static async Task<List<string>> Actions(Microsoft.Extensions.Configuration.IConfiguration config, string bib)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT DISTINCT HACTION FROM {bib}.PRTENTH WHERE HPROF = ? ORDER BY HACTION";
        cmd.Parameters.Valeur(Auteur);
        var liste = new List<string>();
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync()) liste.Add(rd.Texte(0));
        return liste;
    }

    private static async Task Nettoyer(Microsoft.Extensions.Configuration.IConfiguration config, string bib)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync();
        foreach (var (sql, valeur) in new[]
        {
            ($"DELETE FROM {bib}.PRTENTU WHERE ETID = ?", Tenant),
            ($"DELETE FROM {bib}.PRTENTT WHERE ETID = ?", Tenant),
            ($"DELETE FROM {bib}.PRTENTH WHERE HPROF = ?", Auteur),
        })
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.Valeur(valeur);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}