using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Clients;

// Documents d'un tiers (FEN_Documents, PRT059F) sur NP11F de test : client d'essai Clarins seulement, document supprimé à la fin
public class DocumentsTiersTests
{
    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static DocumentsTiersService Service()
    {
        var u = new Utilisateur();
        return new(new DocumentsTiersDb2(BaseDeTest.Configuration),
            new TiersService(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u)), u, new DroitsSimules(u));
    }

    private static readonly CleTiers Clarins = CleTiers.Client(BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);

    // Un document déposé ne s'exécute jamais dans le navigateur : HTML, SVG… sont téléchargés
    [Theory]
    [InlineData("bon.pdf", "inline", "application/pdf")]
    [InlineData("photo.jpg", "inline", "image/jpeg")]
    [InlineData("note.txt", "inline", "text/plain")]
    [InlineData("offre.html", "attachment", "application/octet-stream")]
    [InlineData("logo.svg", "attachment", "application/octet-stream")]
    [InlineData("devis.xlsx", "attachment", "application/octet-stream")]
    public async Task Ouverture_en_ligne_ou_telechargement(string nom, string disposition, string type)
    {
        var http = new DefaultHttpContext { RequestServices = ServicesMinimaux() };
        http.Response.Body = new MemoryStream();
        await VentesModule.Fichier(http, new FichierDocument(nom, [1, 2, 3])).ExecuteAsync(http);
        Assert.StartsWith(disposition, http.Response.Headers.ContentDisposition.ToString());
        Assert.Equal(type, http.Response.ContentType);
        Assert.Equal("nosniff", http.Response.Headers.XContentTypeOptions.ToString());
    }

    private static IServiceProvider ServicesMinimaux() =>
        new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();

    [FactDb2]
    public async Task Tiers_inexistant_ni_lu_ni_modifie()
    {
        Assert.Null(await Service().LireAsync(CleTiers.Client(999_999, 1)));
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Service().AjouterAsync(CleTiers.Client(999_999, 1), "a.txt", [1]));
        Assert.Equal("Le client 999999 1 n'existe pas ou ne vous est pas accessible.", ex.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            Service().AjouterAsync(Clarins, "gros.pdf", new byte[LimitesDocuments.TailleMaximum + 1]));
    }

    [FactDb2Ecriture]
    public async Task Ajout_ouverture_et_suppression_d_un_document()
    {
        var contenu = Encoding.UTF8.GetBytes("Essai NetPrint : document d'un client");
        var service = Service();
        var ajoute = await service.AjouterAsync(Clarins, @"C:\temp\essai: netprint?.txt", contenu);
        try
        {
            Assert.Equal("essai  netprint .txt", ajoute.Nom);
            var documents = await service.LireAsync(Clarins);
            Assert.NotNull(documents);
            Assert.Contains(documents.Documents, d => d.Id == ajoute.Id && d.Nom == ajoute.Nom);

            var fichier = await service.LireFichierAsync(ajoute.Id);
            Assert.NotNull(fichier);
            Assert.Equal(contenu, fichier.Contenu);

            await service.SupprimerAsync(Clarins, ajoute.Id);
            Assert.DoesNotContain((await service.LireAsync(Clarins))!.Documents, d => d.Id == ajoute.Id);
            Assert.Null(await service.LireFichierAsync(ajoute.Id));
        }
        finally
        {
            // Nettoyage si une assertion a échoué avant la suppression
            await new DocumentsTiersDb2(BaseDeTest.Configuration).SupprimerAsync(BaseDeTest.Societe, Clarins, ajoute.Id, default);
        }
    }
}
