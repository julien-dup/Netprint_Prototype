using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P4c : matières du dossier (DOS530)
public sealed class EcranMatieresTests : ContexteEcran
{
    private readonly IMatieresDossier service = Substitute.For<IMatieresDossier>();

    public EcranMatieresTests() => Services.AddSingleton(service);

    private void Dossier() =>
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new MatieresDossierLues(96334, "A", TypeDossier.Of, "Étiquettes", false, true,
        [
            new LigneMatiereDossier { Ligne = 1, Matiere = 1234, Libelle = "Encre UV noire", Quantite = 2, Unite = "KG" },
            new LigneMatiereDossier { Ligne = 2, Matiere = 5678, Libelle = "Vernis", Quantite = 1, Unite = "KG", Reservee = true },
        ], "emp"));

    private IRenderedComponent<PageMatieres> Ouvrir()
    {
        var ecran = Render<PageMatieres>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Lignes_et_ligne_reservee_verrouillee()
    {
        Dossier();
        var ecran = Ouvrir();

        var lignes = ecran.FindAll(".grille-matieres tbody tr");
        Assert.Equal(2, lignes.Count);
        Assert.Contains("Encre UV noire", lignes[0].TextContent);
        Assert.Contains("réservée", lignes[1].TextContent);
        Assert.True(lignes[1].QuerySelector("input[title='Quantité']")!.HasAttribute("disabled"));
        Assert.Empty(lignes[1].QuerySelectorAll("button[title='Supprimer la ligne']"));
    }

    [Fact]
    public async Task Ajout_d_une_matiere_non_codee_puis_enregistrement()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Ajouter une matière"));
        var nouvelle = ecran.FindAll(".grille-matieres tbody tr")[2];
        Changer(nouvelle.QuerySelector("input[title='Matière']")!, "999999");
        nouvelle = ecran.FindAll(".grille-matieres tbody tr")[2];
        Changer(nouvelle.QuerySelector("input[title='Libellé de la matière non codée']")!, "Adhésif");
        Changer(ecran.FindAll(".grille-matieres tbody tr")[2].QuerySelector("input[title='Quantité']")!, "3");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<LigneMatiereDossier>>(l =>
            l.Count == 3 && l[2].Ligne == 0 && l[2].Matiere == 999999 && l[2].Libelle == "Adhésif" && l[2].Quantite == 3), "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreurs_par_ligne()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieMatieresInvalideException([new ErreurMatiere(0, "Quantite", "Quantité positive obligatoire (moins de 10 000 000).")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("Quantité positive", ecran.Find(".grille-matieres .en-erreur .message-erreur").TextContent));
    }

    [Fact]
    public void Ajout_et_suppression_d_un_texte()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Ajouter un texte"));
        Assert.Single(ecran.FindAll(".grille-matieres input[title='Texte']"));
        Clic(ecran.FindAll(".grille-matieres button[title='Supprimer la ligne']")[^1]);
        Assert.Equal(2, ecran.FindAll(".grille-matieres tbody tr").Count);
    }
}
