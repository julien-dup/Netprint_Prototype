using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P7b : BAG d'un article sur un dossier (DOS595)
public sealed class EcranBagTests : ContexteEcran
{
    private readonly IBagDossier service = Substitute.For<IBagDossier>();

    public EcranBagTests() => Services.AddSingleton(service);

    private void Bag()
    {
        var s = new SaisieBag { Observation1 = "Couleur Pantone", Interlocuteur = "M. Martin" };
        s.Cycles.Add(new CycleBag { Ligne = 1, EnvoiReel = new DateOnly(2026, 11, 3) });
        service.LireAsync(24728, "V", "031936", "_", Arg.Any<CancellationToken>()).Returns(new BagLu(24728, "V", TypeDossier.Of, "Étuis",
            "031936", "", "Étui 50", "REF-1", ["Obs article"], false, true, "martin@client.fr", "", s, "emp"));
    }

    private IRenderedComponent<PageBag> Ouvrir()
    {
        var ecran = Render<PageBag>(p => p.Add(x => x.Numero, 24728).Add(x => x.Cle, "V").Add(x => x.Article, "031936").Add(x => x.Indice, "_"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public async Task Retour_saisi_et_nouveau_cycle()
    {
        Bag();
        var ecran = Ouvrir();

        Assert.Contains("article 031936", ecran.Find("h2").TextContent);
        Changer(ecran.Find("input[title='Retour, cycle 1']"), "2026-11-05");
        Changer(ecran.Find("select[title='Action, cycle 1']"), "M");
        Clic(Bouton(ecran, "Ajouter un cycle"));
        Changer(ecran.Find("input[title='Envoi prévu, cycle 2']"), "2026-11-20");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(24728, "V", "031936", "_", Arg.Is<SaisieBag>(s => s.Cycles.Count == 2
            && s.Cycles[0].Retour == new DateOnly(2026, 11, 5) && s.Cycles[0].Action == "M" && s.Cycles[1].EnvoiPrevu == new DateOnly(2026, 11, 20)),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreur_affichee_sous_le_cycle()
    {
        Bag();
        service.EnregistrerAsync(default, default!, default!, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieBagInvalideException([new ErreurBag(0, "Action", 0, "Un retour demande une action (O validé ou M modification).")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("demande une action", ecran.Find(".grille-bag .message-erreur").TextContent));
    }
}
