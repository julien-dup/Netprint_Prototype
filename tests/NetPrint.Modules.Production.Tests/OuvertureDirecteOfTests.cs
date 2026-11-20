using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests;

// OF automatique (NEG510 F10) ouvert dans la foulée : source proposée par la demande, sinon l'OF reste à ouvrir avec la raison
public sealed class OuvertureDirecteOfTests
{
    private static readonly NumeroOf Of = new(67227, "M");
    private readonly IOuvertureOf ouverture = Substitute.For<IOuvertureOf>();

    private InitialisationProductionService Service()
    {
        var config = new ConfigurationBuilder().Build();
        return new(new DemandesOfDb2(config), new ReferencesProductionDb2(config), Substitute.For<IUtilisateurCourant>(),
            NullLogger<InitialisationProductionService>.Instance, ouverture);
    }

    private static OfAOuvrir Demande(DevisSource? devis = null, DossierPrecedentSource? precedent = null, int modele = 0, DateOnly? date = null) =>
        new(Of.Numero, Of.Cle, 411100, 376, "CLARINS", "ÉTUIS", 2500, new(2026, 11, 20), date ?? new(2026, 12, 4), devis, precedent, modele,
            new CommandeOrigine(68916, "9"), 1);

    private void Demandes(params OfAOuvrir[] d) => ouverture.DemandesAsync(Of.Numero, Arg.Any<CancellationToken>()).Returns(d);

    [Fact]
    public void Source_proposee_devis_puis_dossier_precedent_puis_modele()
    {
        var devis = new DevisSource(12865, 0, 1);
        var precedent = new DossierPrecedentSource(66000, "2");
        Assert.Equal(devis, InitialisationProductionService.SourceProposee(Demande(devis, precedent, 55)));
        Assert.Equal(precedent, InitialisationProductionService.SourceProposee(Demande(null, precedent, 55)));
        Assert.Equal(new ModeleSource(55), InitialisationProductionService.SourceProposee(Demande(modele: 55)));
        Assert.Null(InitialisationProductionService.SourceProposee(Demande()));
    }

    [Fact]
    public async Task Ouverture_avec_la_source_et_la_date_de_la_demande()
    {
        Demandes(Demande(new DevisSource(12865, 0, 1)));
        var r = await Service().OuvrirDemandeAsync(Of);
        Assert.Equal((true, "devis 12865 / 0 / 1", (string?)null), (r.Ouvert, r.Source, r.Raison));
        await ouverture.Received(1).OuvrirAsync(67227, "M", new DevisSource(12865, 0, 1), new DateOnly(2026, 12, 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sans_source_l_OF_reste_a_ouvrir()
    {
        Demandes(Demande());
        var r = await Service().OuvrirDemandeAsync(Of);
        Assert.False(r.Ouvert);
        Assert.Contains("choisissez la source", r.Raison);
        await ouverture.DidNotReceiveWithAnyArgs().OuvrirAsync(default, default!, default!, default, default);
    }

    [Fact]
    public async Task Refus_de_l_ouverture_rendu_comme_raison()
    {
        Demandes(Demande(modele: 55));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Aucun dossier pour le modèle 55."));
        var r = await Service().OuvrirDemandeAsync(Of);
        Assert.Equal((false, "dernier dossier du modèle 55", "Aucun dossier pour le modèle 55."), (r.Ouvert, r.Source, r.Raison));
    }

    [Fact]
    public async Task Demande_disparue_ou_sans_date()
    {
        Demandes();
        Assert.Equal("L'OF 67227/M n'est plus à ouvrir.", (await Service().OuvrirDemandeAsync(Of)).Raison);
        Demandes(Demande(new DevisSource(1, 0, 1)) with { DateLivraison = null });
        Assert.Equal("La demande n'a pas de date de mise à disposition.", (await Service().OuvrirDemandeAsync(Of)).Raison);
    }
}
