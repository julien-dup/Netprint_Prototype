using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Facturation automatique d'une commande simple (F13 de DOS500, AB001FA), service du module Ventes : affichage,
// enregistrement puis fermeture, erreurs sous les zones, lecture seule, dossier introuvable.
public sealed class FenetreFacturationAutoTests : ContexteEcran
{
    private static readonly CleCommande Commande = new(96334, "A");
    private readonly IFacturationAutomatique facturation = Substitute.For<IFacturationAutomatique>();
    private int fermetures;

    public FenetreFacturationAutoTests() => Services.AddSingleton(facturation);

    private IRenderedComponent<FenetreFacturationAuto> Afficher(FacturationAutomatique? lue, bool modifiable = true)
    {
        facturation.LireAsync(Commande, Arg.Any<CancellationToken>()).Returns(lue);
        return Render<FenetreFacturationAuto>(p => p.Add(x => x.Commande, Commande).Add(x => x.Modifiable, modifiable)
            .Add(x => x.OnFermer, () => fermetures++));
    }

    private static FacturationAutomatique Lue() => new()
    {
        Automatique = true, NumeroAdresse = 2, OrigineTechnique = "IMP", Acompte = 150m, AdresseSpecialeClient = true,
    };

    [Fact]
    public void Affiche_les_parametres_lus()
    {
        var ecran = Afficher(Lue());

        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        Assert.Contains("dossier 96334/A", ecran.Find(".titre-fenetre").TextContent);
        Assert.True(ecran.Find("input[type='checkbox']").HasAttribute("checked"));
        Assert.Equal("2", ecran.Find("input.num6").GetAttribute("value"));
        Assert.Equal("IMP", ecran.Find("input[maxlength='3']").GetAttribute("value"));
        Assert.Contains("adresse spéciale de facturation", ecran.Find(".aide").TextContent);
        Assert.False(ecran.Find("fieldset").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Enregistrement_puis_fermeture()
    {
        var ecran = Afficher(Lue());
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Changer(ecran.Find("input[type='checkbox']"), false);
        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal(1, fermetures));
        await facturation.Received(1).EnregistrerAsync(Commande, Arg.Is<FacturationAutomatique>(f => !f.Automatique && f.NumeroAdresse == 2),
            Arg.Any<CancellationToken>());
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && n.Message == "Paramètres de facturation automatique enregistrés.");
    }

    [Fact]
    public void Erreurs_affichees_sous_les_zones_sans_fermer()
    {
        facturation.EnregistrerAsync(Commande, Arg.Any<FacturationAutomatique>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new(nameof(FacturationAutomatique.OrigineTechnique), "Origine technique inconnue.")]));
        var ecran = Afficher(Lue());
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal("Origine technique inconnue.", ecran.Find(".message-erreur").TextContent));
        Assert.Single(ecran.FindAll(".en-erreur"));
        Assert.Equal(0, fermetures);
    }

    [Fact]
    public async Task Refus_du_service_affiche_en_dialogue()
    {
        facturation.EnregistrerAsync(Commande, Arg.Any<FacturationAutomatique>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Commande soldée."));
        var ecran = Afficher(Lue());
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal("Commande soldée.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Assert.Equal(0, fermetures);
    }

    [Fact]
    public async Task En_lecture_seule_rien_ne_s_enregistre()
    {
        var ecran = Afficher(Lue(), modifiable: false);
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Assert.True(ecran.Find("fieldset").HasAttribute("disabled"));
        Assert.Empty(ecran.FindAll("button[type='submit']"));
        Soumettre(ecran.Find("form"));
        await facturation.DidNotReceiveWithAnyArgs().EnregistrerAsync(default!, default!, default);

        Clic(Bouton(ecran, "Fermer"));
        Assert.Equal(1, fermetures);
    }

    [Fact]
    public async Task Dossier_introuvable_alerte_puis_ferme()
    {
        var ecran = Afficher(null);

        ecran.WaitForAssertion(() => Assert.Equal("Ce dossier n'existe pas ou ne vous est pas accessible.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        ecran.WaitForAssertion(() => Assert.Equal(1, fermetures));
    }
}
