using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P7a : outillage d'un dossier (DOSAFC)
public sealed class EcranOutillageTests : ContexteEcran
{
    private readonly IOutillageDossier service = Substitute.For<IOutillageDossier>();

    public EcranOutillageTests() => Services.AddSingleton(service);

    private void Dossier(bool modifiable = true, bool ficheExiste = true)
    {
        var l = new LigneOutillage { Ligne = 1, Article = "395411", Designation = "HER 1243", Fiche = 37, FicheExiste = ficheExiste, Historique = true, Box = "B12" };
        l.Fers[0] = "E00739";
        var s = new SaisieOutillage { Lignes = [l] };
        service.LireAsync(69265, "1", Arg.Any<CancellationToken>()).Returns(new OutillageLu(69265, "1", "HER 1243", false, modifiable, false,
            "contact@client.fr", s.Emails, new Dictionary<string, string> { ["E00739"] = "Fer logo HER" }, s, "emp"));
    }

    private IRenderedComponent<PageOutillage> Ouvrir()
    {
        var ecran = Render<PageOutillage>(p => p.Add(x => x.Numero, 69265).Add(x => x.Cle, "1"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public async Task Outils_affiches_et_enregistres()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.Equal("E00739", ecran.Find("input[title='Fers à dorer 1']").GetAttribute("value"));
        Assert.Contains("Fer logo HER", ecran.Find(".designation-outil").TextContent);
        Assert.Equal("contact@client.fr", ecran.Find("input[title='E-mail du contact du dossier']").GetAttribute("value"));
        Changer(ecran.Find("input[title='Gaufrages 2']"), "e00049");
        Changer(ecran.Find("input[title=\"E-mail 1 d'envoi du BAG\"]"), "bag@client.fr");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(69265, "1", Arg.Is<SaisieOutillage>(s => s.Lignes[0].Gaufrages[1] == "e00049"
            && s.Lignes[0].Fers[0] == "E00739" && s.Emails[0] == "bag@client.fr"), "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreurs_sur_l_outil_et_fiche_absente_en_rouge()
    {
        Dossier(ficheExiste: false);
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieOutillageInvalideException([new ErreurOutillage(0, "Fers", 0, "L'outil E00739 (fer à dorer 1) n'est pas destiné à la dorure.")]));
        var ecran = Ouvrir();

        Assert.Contains("Fiche 37", ecran.Find("span.message-erreur").TextContent);
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("en-erreur", ecran.Find("input[title='Fers à dorer 1']").ClassName));
        Assert.Contains(ecran.FindAll(".message-erreur"), e => e.TextContent.Contains("destiné à la dorure"));
    }

    [Fact]
    public void Lecture_seule_sans_droit()
    {
        Dossier(modifiable: false);
        var ecran = Ouvrir();

        Assert.Empty(ecran.FindAll("button.bouton-principal"));
        Assert.True(ecran.Find("fieldset.sans-cadre").HasAttribute("disabled"));
    }
}
