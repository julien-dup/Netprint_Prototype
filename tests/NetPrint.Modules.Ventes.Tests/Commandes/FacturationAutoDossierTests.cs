using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Facturation automatique d'une commande simple (dossier de fabrication de type 1, F13 de DOS500) : même service que les
// commandes, en-tête et accès donnés par le module Production
public sealed class FacturationAutoDossierTests
{
    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private readonly ISaisieCommandes saisie = Substitute.For<ISaisieCommandes>();
    private readonly IDossiersFabrication dossiers = Substitute.For<IDossiersFabrication>();

    private FacturationAutomatiqueService Service() =>
        new(new FacturationAutomatiqueDb2(BaseDeTest.Configuration), saisie, new ConsultationCommandesDb2(BaseDeTest.Configuration),
            new Utilisateur(), dossiers);

    // Client réel du dossier d'essai 62400/1 (société 8)
    private static async Task<(int, int)> ClientDuDossierAsync()
    {
        await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT RGEN, RCLI FROM {NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(BaseDeTest.Configuration)}.AB001 "
            + "WHERE RSOC = 8 AND RDOSS = 62400 AND CCDCLE = '1'";
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (Convert.ToInt32(rd.GetValue(0)), Convert.ToInt32(rd.GetValue(1)));
    }

    [FactDb2]
    public async Task Une_commande_simple_lit_sa_facturation_automatique()
    {
        var (gen, cli) = await ClientDuDossierAsync();
        saisie.LireAsync(Arg.Any<CleCommande>(), Arg.Any<CancellationToken>()).Returns((EnteteSaisie?)null);
        dossiers.EnteteFacturationAsync(new CommandeOrigine(62400, "1"), Arg.Any<CancellationToken>())
            .Returns(new EnteteFacturationDossier(gen, cli, false, false));
        Assert.NotNull(await Service().LireAsync(new CleCommande(62400, "1")));
    }

    [FactDb2]
    public async Task Commande_simple_sous_traitee_non_modifiable()
    {
        var (gen, cli) = await ClientDuDossierAsync();
        saisie.LireAsync(Arg.Any<CleCommande>(), Arg.Any<CancellationToken>()).Returns((EnteteSaisie?)null);
        dossiers.EnteteFacturationAsync(Arg.Any<CommandeOrigine>(), Arg.Any<CancellationToken>())
            .Returns(new EnteteFacturationDossier(gen, cli, false, true));
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Service().EnregistrerAsync(new CleCommande(62400, "1"), new FacturationAutomatique()));
        Assert.Contains("sous-traité", ex.Message);
    }

    [FactDb2]
    public async Task Ni_commande_ni_commande_simple_rien_a_lire_ni_a_enregistrer()
    {
        saisie.LireAsync(Arg.Any<CleCommande>(), Arg.Any<CancellationToken>()).Returns((EnteteSaisie?)null);
        dossiers.EnteteFacturationAsync(Arg.Any<CommandeOrigine>(), Arg.Any<CancellationToken>()).Returns((EnteteFacturationDossier?)null);
        Assert.Null(await Service().LireAsync(new CleCommande(62400, "1")));
        await Assert.ThrowsAsync<RegleMetierException>(() => Service().EnregistrerAsync(new CleCommande(62400, "1"), new FacturationAutomatique()));
    }

    [FactDb2]
    public async Task Commande_simple_soldee_non_modifiable()
    {
        saisie.LireAsync(Arg.Any<CleCommande>(), Arg.Any<CancellationToken>()).Returns((EnteteSaisie?)null);
        dossiers.EnteteFacturationAsync(Arg.Any<CommandeOrigine>(), Arg.Any<CancellationToken>())
            .Returns(new EnteteFacturationDossier(BaseDeTest.CompteGeneral, 376, true, false));
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Service().EnregistrerAsync(new CleCommande(62400, "1"), new FacturationAutomatique()));
        Assert.Contains("soldé", ex.Message);
    }
}
