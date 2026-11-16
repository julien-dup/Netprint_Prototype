using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P7e : fiche de composition (AFC010)
public sealed class EcranFicheCompositionTests : ContexteEcran
{
    private readonly IFicheComposition service = Substitute.For<IFicheComposition>();

    public EcranFicheCompositionTests() => Services.AddSingleton(service);

    [Fact]
    public async Task Nouvelle_fiche_proposee_et_enregistree()
    {
        var s = new SaisieFicheComposition { CompteGeneral = 411100, CompteClient = 1267, Statut = "PA", CtpRectoFichier = "001234_48040A_R" };
        service.LireAsync(48040, "A", "395411", "_", Arg.Any<CancellationToken>()).Returns(new FicheCompositionLue(1234, "395411", "", "HER 1243",
            false, false, true, true, "A3", "GRAPHIDECOR", s, "emp"));
        var ecran = Render<PageFicheComposition>(p => p.Add(x => x.Numero, 48040).Add(x => x.Cle, "A").Add(x => x.Article, "395411").Add(x => x.Indice, "_"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Assert.Contains("Nouvelle fiche", ecran.Find(".compteur").TextContent);
        Assert.Equal("001234_48040A_R", ecran.Find("input[title='Nom du CTP recto']").GetAttribute("value"));
        Changer(ecran.Find("input[title='Observation 1']"), "Vernis sélectif");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(48040, "A", "395411", "_", 1234, Arg.Is<SaisieFicheComposition>(x => x.Observation[0] == "Vernis sélectif"
            && x.Statut == "PA"), "emp", Arg.Any<CancellationToken>());
    }
}
