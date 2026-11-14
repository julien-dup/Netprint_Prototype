using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P7c : maquettes d'un dossier (DOSMAQ)
public sealed class EcranMaquettesTests : ContexteEcran
{
    private readonly IMaquettesDossier service = Substitute.For<IMaquettesDossier>();

    public EcranMaquettesTests() => Services.AddSingleton(service);

    private void Dossier(bool prevue = true)
    {
        Maquette[] m = [new() { Ligne = 1, Envoi = new DateOnly(2026, 11, 3), Retour = new DateOnly(2026, 11, 5) }];
        service.LireAsync(48040, "1", Arg.Any<CancellationToken>()).Returns(new MaquettesLues(48040, "1", "Étuis", false, prevue, prevue, m, "emp"));
    }

    private IRenderedComponent<PageMaquettes> Ouvrir()
    {
        var ecran = Render<PageMaquettes>(p => p.Add(x => x.Numero, 48040).Add(x => x.Cle, "1"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public async Task Maquette_retournee_figee_et_nouvelle_envoyee()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.True(ecran.Find("input[title='Envoi de la maquette 1']").HasAttribute("disabled"));
        Clic(Bouton(ecran, "Ajouter une maquette"));
        Changer(ecran.Find("input[title='Envoi de la maquette 2']"), "2026-11-12");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(48040, "1", Arg.Is<IReadOnlyList<Maquette>>(l => l.Count == 2 && l[1].Envoi == new DateOnly(2026, 11, 12)),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Sans_maquette_prevue_lecture_seule()
    {
        Dossier(prevue: false);
        var ecran = Ouvrir();

        Assert.Contains("ne prévoit pas de maquette", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("button.bouton-principal"));
    }
}
