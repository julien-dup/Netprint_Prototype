using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Modules.Ventes.Tests.MoteurDevis;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Clients;

// Suppression des documents (devis, clients, prospects) par le service unique IDroits : droit documents.supprimer
// (traduction : option Total de PCDOCUMENT). Les lectures de la base de test sont en lecture seule : le refus précède l'écriture.
public sealed class DroitsDocumentsTests
{
    //                                       Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
    private static readonly string[] TotalInterdit = ["**", "", "", "", "", "", "", ""];
    private const string MessageRefus = "Vous n'êtes pas autorisé à supprimer des documents.";

    private static readonly UtilisateurConnecte Essai = new("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral);
    private static readonly CleTiers Clarins = CleTiers.Client(BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(Essai);
    }

    private static ITiers TiersAccessible()
    {
        var tiers = Substitute.For<ITiers>();
        tiers.EstAccessibleAsync(Arg.Any<CleTiers>(), Arg.Any<CancellationToken>()).Returns(true);
        return tiers;
    }

    // ---------- Clients et prospects ----------
    private static DocumentsTiersService ServiceTiers(IDroits droits, DocumentsTiersDb2? donnees = null) =>
        new(donnees!, TiersAccessible(), new Utilisateur(), droits);

    [Fact]
    public async Task Supprimer_un_document_de_tiers_sans_le_droit_leve_AccesRefuse()
    {
        // Le contrôle précède toute lecture : la source de données n'est pas utilisée
        var service = ServiceTiers(new DroitsSimules(new Utilisateur()) { Options = TotalInterdit });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.SupprimerAsync(Clarins, 1));

        Assert.Equal(MessageRefus, ex.Message);
    }

    [FactDb2]
    public async Task Le_bouton_supprimer_des_tiers_suit_le_droit()
    {
        var donnees = new DocumentsTiersDb2(BaseDeTest.Configuration);

        Assert.False((await ServiceTiers(new DroitsSimules(new Utilisateur()) { Options = TotalInterdit }, donnees).LireAsync(Clarins))!.PeutSupprimer);
        Assert.True((await ServiceTiers(new DroitsSimules(new Utilisateur()), donnees).LireAsync(Clarins))!.PeutSupprimer);
    }

    // ---------- Devis ----------
    private static ComplementsDevisService ServiceDevis(IDroits droits) =>
        new(new ComplementsDevisDb2(BaseDeTest.Configuration), new Utilisateur(), null!,
            new DroitsDevis(new DroitsSimules(new Utilisateur())), droits);

    [FactDb2]
    public async Task Supprimer_un_document_de_devis_sans_le_droit_leve_AccesRefuse()
    {
        var cle = ChargementDevisDb2Tests.DevisRecents(1)[0];
        var service = ServiceDevis(new DroitsRefuses(DroitsVentesCatalogue.SupprimerDocuments));

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.SupprimerDocumentAsync(cle, 1));

        Assert.Equal(MessageRefus, ex.Message);
    }

    [FactDb2]
    public async Task Le_bouton_supprimer_des_devis_suit_le_droit()
    {
        var cle = ChargementDevisDb2Tests.DevisRecents(1)[0];

        Assert.False((await ServiceDevis(new DroitsRefuses(DroitsVentesCatalogue.SupprimerDocuments)).LireDocumentsAsync(cle))!.PeutSupprimer);
        Assert.True((await ServiceDevis(new DroitsRefuses()).LireDocumentsAsync(cle))!.PeutSupprimer);
    }
}
