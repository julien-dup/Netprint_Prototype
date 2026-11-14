using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P7d : sous-traitances d'un dossier (DOS540)
public sealed class EcranSousTraitancesTests : ContexteEcran
{
    private readonly ISousTraitancesDossier service = Substitute.For<ISousTraitancesDossier>();

    public EcranSousTraitancesTests()
    {
        Services.AddSingleton(service);
        service.LireAsync(48040, "1", Arg.Any<CancellationToken>()).Returns(new SousTraitancesLues(48040, "1", "Étuis", false, true,
            [new LigneSousTraitanceDossier { Ligne = 1, Fournisseur = 12, LibelleFournisseur = "ATELIER", Operation = 7, LibelleOperation = "Dorure", Quantite = 500 }],
            "emp"));
    }

    private IRenderedComponent<PageSousTraitances> Ouvrir()
    {
        var ecran = Render<PageSousTraitances>(p => p.Add(x => x.Numero, 48040).Add(x => x.Cle, "1"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public async Task Sous_traitance_non_codee_ajoutee()
    {
        var ecran = Ouvrir();

        Assert.Contains("ATELIER", ecran.Find("tbody").TextContent);
        Clic(Bouton(ecran, "Ajouter une sous-traitance"));
        Changer(ecran.FindAll("input[title='Fournisseur']")[1], "999");
        Changer(ecran.Find("input[title='Nom du fournisseur non codé']"), "Doreur");
        Changer(ecran.FindAll("input[title='Opération']")[1], "999");
        Changer(ecran.Find("input[title=\"Libellé de l'opération non codée\"]"), "Gaufrage");
        Changer(ecran.FindAll("input[title='Quantité']")[1], "250");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(48040, "1", Arg.Is<IReadOnlyList<LigneSousTraitanceDossier>>(l => l.Count == 2
            && l[1].Fournisseur == 999 && l[1].LibelleFournisseur == "Doreur" && l[1].LibelleOperation == "Gaufrage" && l[1].Quantite == 250),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreur_sur_l_operation()
    {
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(new SaisieSousTraitancesInvalideException(
            [new ErreurSousTraitance(0, "Operation", "Ce fournisseur ne fait pas cette opération (lien fournisseur-opération).")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(ecran.FindAll("td .message-erreur"), e => e.TextContent.Contains("ne fait pas cette opération")));
    }
}
