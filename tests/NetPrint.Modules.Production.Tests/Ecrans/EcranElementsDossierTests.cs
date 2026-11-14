using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.ListesDeChoix;
using NetPrint.Socle;
using NetPrint.Web.Commun;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Éléments du dossier (DOS520, lot P3a) : liste, élément choisi, ajout (machine principale), suppression confirmée, papier
// choisi dans la liste, enregistrement, erreurs par élément, dossier soldé en lecture seule.
public sealed class EcranElementsDossierTests : ContexteEcran
{
    private readonly IElementsDossier service = Substitute.For<IElementsDossier>();

    public EcranElementsDossierTests() => Services.AddSingleton(service);

    private static ElementSaisi Element(int ligne, string designation) => new()
    {
        Ligne = ligne, Designation = designation, Sorte = "CB", SousSorte = "01", Papier = 1234, Grammage = 90, LargeurPapier = 640, HauteurPapier = 900,
        Machine = "H01", Poses = 8, CouleursRecto = 4, CouleursVerso = 1, Tours = 1300, QuantitePapier = 650.5m, Unite = "UN", Idem = 1, Pages = 1,
    };

    private static ElementSaisi AvecForme(ElementSaisi e)
    {
        e.Outil = 4567;
        return e;
    }

    private void Dossier(bool solde = false, bool modifiable = true, params ElementSaisi[] elements) =>
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new ElementsDossierLus(96334, "A", TypeDossier.Of, "Étiquettes", 12_000,
            "H02", solde, modifiable && !solde, elements.Length > 0 ? elements : [Element(1, "Étiquette"), Element(2, "Contre-étiquette")], "emp"));

    private IRenderedComponent<PageElementsDossier> Ouvrir()
    {
        var ecran = Render<PageElementsDossier>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Liste_et_premier_element_ouvert()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.Equal(2, ecran.FindAll(".grille-elements tbody tr").Count);
        Assert.Contains("1 300", Texte(ecran.Find(".grille-elements tbody tr")));
        Assert.Contains("Élément 1", ecran.Find(".formulaire-element h3").TextContent);
        Assert.Equal("Étiquette", ecran.Find(".formulaire-element input[maxlength='25']").GetAttribute("value"));
    }

    [Fact]
    public void Clic_sur_une_ligne_ouvre_l_element()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(ecran.FindAll(".grille-elements tbody tr")[1]);

        Assert.Contains("Élément 2", ecran.Find(".formulaire-element h3").TextContent);
    }

    [Fact]
    public async Task Modification_puis_enregistrement_de_tous_les_elements()
    {
        Dossier();
        var ecran = Ouvrir();

        Changer(ecran.Find(".formulaire-element input[title='Poses']"), "12");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<ElementSaisi>>(l => l.Count == 2 && l[0].Poses == 12 && l[1].Poses == 8),
            "emp", Arg.Any<CancellationToken>());
        await service.Received(2).LireAsync(96334, "A", Arg.Any<CancellationToken>());   // relu : tours recalculés
    }

    // DOS52006 : papier à réserver après l'enregistrement → réservations du dossier ; papier à commander → simple rappel
    [Fact]
    public async Task Papier_a_reserver_propose_apres_l_enregistrement()
    {
        Dossier();
        service.PapierATraiterAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new PapierATraiter(1, 1));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));
        ecran.WaitForAssertion(() => Assert.Contains("à réserver", Dialogues.Courante?.Message));
        Assert.Contains(Notifications.Liste, n => n.Message.Contains("à commander"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.EndsWith("/reservations", Adresse));
    }

    [Fact]
    public async Task Ajout_avec_la_machine_principale_du_dossier()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Ajouter un élément"));

        Assert.Equal(3, ecran.FindAll(".grille-elements tbody tr").Count);
        Assert.Contains("Nouvel élément", ecran.Find(".formulaire-element h3").TextContent);
        Assert.Equal("H02", ecran.Find(".formulaire-element input[title^='Machine']").GetAttribute("value"));
        Clic(Bouton(ecran, "Enregistrer"));
        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<ElementSaisi>>(l => l.Count == 3 && l[2].Ligne == 0 && l[2].Machine == "H02"),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Suppression_confirmee()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(ecran.FindAll(".grille-elements tbody tr")[1]);
        Clic(Bouton(ecran, "Supprimer l'élément"));
        ecran.WaitForAssertion(() => Assert.Contains("Supprimer élément 2", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll(".grille-elements tbody tr")));
        await service.DidNotReceiveWithAnyArgs().EnregistrerAsync(default, default!, default!, default!, default);
    }

    [Fact]
    public async Task Papier_choisi_dans_la_liste_reprend_sorte_grammage_et_format()
    {
        Dossier();
        var ecran = Ouvrir();
        var fenetres = Services.GetRequiredService<FenetresChoix>();

        Clic(ecran.FindAll(".formulaire-element .bouton-liste")[0]);
        ecran.WaitForAssertion(() => Assert.Equal(ListeChoix.Papier, fenetres.Courante?.Liste));
        await ecran.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(
            new LigneChoix(["5678"], ["5678", "CO", "02", "Couché mat", "135", "BL", "720", "1020"])));

        ecran.WaitForAssertion(() => Assert.Equal("5678", ecran.Find(".formulaire-element input[title^='Papier']").GetAttribute("value")));
        Assert.Equal("CO", ecran.Find(".formulaire-element input[title='Sorte']").GetAttribute("value"));
        Assert.Equal("135", ecran.Find(".formulaire-element input[title='Grammage']").GetAttribute("value"));
        Assert.Equal("1020", ecran.Find(".formulaire-element input[title^='Hauteur du papier']").GetAttribute("value"));
    }

    [Fact]
    public void Erreurs_affichees_sous_les_zones_de_l_element_en_cause()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieElementsInvalideException([new ErreurElement(1, "Machine", "Machine inconnue.")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("Élément 2", ecran.Find(".formulaire-element h3").TextContent));
        Assert.Contains("Machine inconnue.", ecran.Find(".formulaire-element .en-erreur .message-erreur").TextContent);
        Assert.Contains("1 zone à corriger", ecran.Find(".compteur").TextContent);
    }

    [Fact]
    public void Refus_affiche_en_dialogue()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new RegleMetierException("Les éléments ont été modifiés par un autre utilisateur depuis leur ouverture : rechargez le dossier."));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("modifiés par un autre utilisateur", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Dossier_solde_en_lecture_seule()
    {
        Dossier(solde: true);
        var ecran = Ouvrir();

        Assert.Contains("Dossier soldé", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("button.bouton-principal"));
        Assert.True(ecran.Find(".formulaire-element").HasAttribute("disabled"));
    }

    [Fact]
    public void Imposition_calculee_reportee_dans_le_formulaire()
    {
        Dossier();
        service.ImposerAsync(96334, "A", Arg.Any<ElementSaisi>(), Arg.Any<CancellationToken>())
            .Returns(c =>
            {
                var e = ((ElementSaisi)c[2]).Copier();
                e.Poses = 16;
                return new ImpositionCalculee(e, null, true);
            });
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Calculer l'imposition"));

        ecran.WaitForAssertion(() => Assert.Equal("16", ecran.Find(".formulaire-element input[title='Poses']").GetAttribute("value")));
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes");
    }

    [Fact]
    public void Imposition_refusee_affichee_sous_l_imposition()
    {
        Dossier();
        service.ImposerAsync(96334, "A", Arg.Any<ElementSaisi>(), Arg.Any<CancellationToken>())
            .Returns(c => new ImpositionCalculee((ElementSaisi)c[2], "Nombre de poses nul (805)", true));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Calculer l'imposition"));

        ecran.WaitForAssertion(() => Assert.Contains("(805)", ecran.Find(".formulaire-element .en-erreur .message-erreur").TextContent));
    }

    // Forme de découpe (FDD010) : une seule forme par élément, pas d'outils supplémentaires
    [Fact]
    public void Forme_de_decoupe_sans_outils_supplementaires()
    {
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new ElementsDossierLus(96334, "A", TypeDossier.Of, "Étiquettes", 12_000,
            "H02", false, true, [AvecForme(Element(1, "Étiquette"))], "emp", ControleOutil: "2"));
        var ecran = Ouvrir();

        Assert.Contains("Forme de découpe", ecran.Find(".formulaire-element").TextContent);
        Assert.Empty(ecran.FindAll(".formulaire-element input[title^='Outil supplémentaire']"));
    }

    [Fact]
    public void Retour_au_dossier()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Retour au dossier"));

        Assert.Equal("production/dossiers/96334/A", Adresse);
    }
}
