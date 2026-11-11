using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Services;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Fenêtres de compléments du devis (revue du 09/11) : une erreur ne coupe plus la session, une saisie refusée n'est plus
// enregistrée en silence, pas d'abandon pendant l'enregistrement
public sealed class FenetresComplementsDevisTests : ContexteEcran
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");
    private readonly IDecompositionDevis decomposition = Substitute.For<IDecompositionDevis>();

    public FenetresComplementsDevisTests()
    {
        Services.AddSingleton(decomposition);
        decomposition.Calculer(Arg.Any<DecompositionDevis>(), Arg.Any<decimal>(), Arg.Any<string>())
            .Returns(ci => DecompositionDevisService.CalculerDecomposition(ci.Arg<DecompositionDevis>(), ci.ArgAt<decimal>(1), ci.ArgAt<string>(2)));
    }

    // ---------- Frais annexes ----------

    [Fact]
    public void Frais_annexes_une_erreur_de_base_a_la_validation_garde_la_fenetre_ouverte()
    {
        var fermee = false;
        var f = Render<FenetreFraisAnnexes>(p => p
            .Add(x => x.Lignes, [])
            .Add(x => x.OnValider, _ => Task.FromException<string?>(new InvalidOperationException("SQL0913 : enregistrement verrouillé")))
            .Add(x => x.OnFermer, () => fermee = true));

        Clic(f.Find("button.bouton-principal"));

        f.WaitForAssertion(() => Assert.Contains("Validation impossible : SQL0913", f.Markup));
        Assert.False(fermee);
    }

    [Fact]
    public void Frais_annexes_un_nombre_trop_grand_ne_coupe_pas_la_session()
    {
        var f = Render<FenetreFraisAnnexes>(p => p.Add(x => x.Lignes, []).Add(x => x.OnValider, _ => Task.FromResult<string?>(null)));

        Changer(f.FindAll("input[step='1']")[0], "3000000000");

        Assert.Equal(int.MaxValue.ToString(), f.FindAll("input[step='1']")[0].GetAttribute("value"));
    }

    // ---------- Décomposition ----------

    private static DecompositionDevis Donnees()
    {
        var zeros = Enumerable.Repeat(0, LimitesDecomposition.Chapitres).ToArray();
        var parametres = new ParametresDecomposition("A", 1000, 100, 120, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var entete = new EnteteComplement(Cle, true, "411000 1", "Client d'essai", "Dépliant", "");
        return new DecompositionDevis(entete, 150, "UM", [new UniteVente("UM", "Le mille", 1000)], [],
            [new LigneDecomposition(1, null, 0, NatureLigneDecomposition.Transport, "Transport", "",
                new CibleVentilation(TableVentilation.Transport, 0, [0]), 100, zeros, zeros)],
            parametres, "empreinte");
    }

    private IRenderedComponent<FenetreDecomposition> Decomposition(Action<PrixDevis?>? fermer = null)
    {
        decomposition.LireAsync(Cle, Arg.Any<CancellationToken>()).Returns(Donnees());
        var f = Render<FenetreDecomposition>(p => p.Add(x => x.Cle, Cle).Add(x => x.OnFermer, r => fermer?.Invoke(r)));
        f.WaitForAssertion(() => Assert.Empty(f.FindAll(".chargement")));
        return f;
    }

    // (Le texte tapé reste dans le navigateur sans la clé @key des cases : bUnit ne simule pas ce texte, seul le message
    // et la valeur gardée se vérifient ici)
    [Fact]
    public void Decomposition_une_valeur_refusee_garde_l_ancienne_valeur()
    {
        SaisieDecomposition? envoyee = null;
        decomposition.Controler(Arg.Any<IEnumerable<VentilationLigne>>()).Returns((ErreurDecomposition?)null);
        decomposition.ValiderAsync(Cle, Arg.Do<SaisieDecomposition>(s => envoyee = s), Arg.Any<CancellationToken>())
            .Returns(new PrixDevis(0, 0, 150, 1000, null));
        var f = Decomposition();

        Changer(f.FindAll("input.saisie-chapitre")[0], "ab");
        Assert.Contains("Saisissez un nombre de 1 à 99.", f.Markup);
        Clic(f.FindAll("button").Single(b => b.TextContent.Trim() == "Valider"));

        f.WaitForAssertion(() => Assert.NotNull(envoyee));
        Assert.Equal(0, envoyee!.Lignes[0].Valeurs[0]);
    }

    [Fact]
    public void Decomposition_pas_d_abandon_pendant_l_enregistrement_et_l_empreinte_est_renvoyee()
    {
        var retenue = new TaskCompletionSource<PrixDevis>();
        SaisieDecomposition? envoyee = null;
        decomposition.Controler(Arg.Any<IEnumerable<VentilationLigne>>()).Returns((ErreurDecomposition?)null);
        decomposition.ValiderAsync(Cle, Arg.Do<SaisieDecomposition>(s => envoyee = s), Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var fermetures = new List<PrixDevis?>();
        var f = Decomposition(fermetures.Add);

        Clic(f.FindAll("button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.True(f.FindAll("button").Single(b => b.TextContent.Trim() == "Annuler").HasAttribute("disabled"));
        Assert.Equal("empreinte", envoyee?.EmpreinteLue);
        retenue.SetResult(new PrixDevis(0, 0, 150, 1000, null));
        f.WaitForAssertion(() => Assert.Single(fermetures));
        Assert.NotNull(fermetures[0]);
    }
}
