using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P4d : texte technique du dossier (DOS560)
public sealed class EcranTexteTechniqueTests : ContexteEcran
{
    private readonly ITexteTechniqueDossier service = Substitute.For<ITexteTechniqueDossier>();

    public EcranTexteTechniqueTests() => Services.AddSingleton(service);

    private void Dossier(bool solde = false)
    {
        var t = new TexteTechnique { SurArc = true };
        t.Texte[0] = "Vernis sélectif";
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new TexteTechniqueLu(96334, "A", TypeDossier.Of, "Étiquettes", solde, !solde, t, "emp"));
    }

    private IRenderedComponent<PageTexteTechnique> Ouvrir()
    {
        var ecran = Render<PageTexteTechnique>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public async Task Modification_puis_enregistrement()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.Equal(8, ecran.FindAll(".texte-technique > input").Count);
        Changer(ecran.Find("input[title='Ligne 2']"), "Pelliculage mat");
        Changer(ecran.FindAll(".texte-technique input[type=checkbox]")[1], true);
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<TexteTechnique>(t =>
            t.Texte[0] == "Vernis sélectif" && t.Texte[1] == "Pelliculage mat" && t.SurArc && t.SurBl && !t.SurFacture), "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Retour_avec_modifications_non_enregistrees_confirme()
    {
        Dossier();
        var ecran = Ouvrir();

        Changer(ecran.Find("input[title='Ligne 3']"), "Dorure");
        Clic(Bouton(ecran, "Retour au dossier"));
        ecran.WaitForAssertion(() => Assert.Contains("ne sont pas enregistrées", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A", Adresse));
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
