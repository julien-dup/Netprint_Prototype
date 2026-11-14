using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P4b : données de fabrication (DOS570)
public sealed class EcranDonneesFabricationTests : ContexteEcran
{
    private readonly IDonneesFabrication service = Substitute.For<IDonneesFabrication>();

    public EcranDonneesFabricationTests() => Services.AddSingleton(service);

    private void Dossier(bool solde = false)
    {
        var s = new DonneesFabricationSaisie { CartonsPar = 500 };
        s.Variables[0] = "OUI";
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new DonneesFabricationLues(96334, "A", TypeDossier.Of, "Étiquettes", solde,
            !solde, "etiquettes", [new(1, "Luminescent", true), new(5, "Maxi BOBINE", false)], s, "emp"));
    }

    private IRenderedComponent<PageDonneesFabrication> Ouvrir()
    {
        var ecran = Render<PageDonneesFabrication>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Variables_de_la_nature_et_emballage()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.Equal(2, ecran.FindAll(".variables-fabrication input").Count);
        Assert.Contains("Luminescent *", ecran.Find(".variables-fabrication").TextContent);
        Assert.Equal("500", ecran.Find("input[title='Emballage cartons par']").GetAttribute("value"));
    }

    [Fact]
    public async Task Modification_puis_enregistrement()
    {
        Dossier();
        var ecran = Ouvrir();

        Changer(ecran.Find("input[title='Maxi BOBINE']"), "300");
        Changer(ecran.Find("input[title='Emballage cartons par']"), "250");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<DonneesFabricationSaisie>(s => s.CartonsPar == 250 && s.Variables[4] == "300" && s.Variables[0] == "OUI"),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreurs_sous_les_zones()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieDonneesFabricationInvalideException(new Dictionary<string, string> { ["Variable1"] = "« Luminescent » est obligatoire." }));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("obligatoire", ecran.Find(".en-erreur .message-erreur").TextContent));
    }

    [Fact]
    public void Dossier_solde_en_lecture_seule()
    {
        Dossier(solde: true);
        var ecran = Ouvrir();

        Assert.Empty(ecran.FindAll("button.bouton-principal"));
        Assert.True(ecran.Find("fieldset.formulaire-entete").HasAttribute("disabled"));
    }
}
