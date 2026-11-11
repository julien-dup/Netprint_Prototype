using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Fenêtres de la consultation des devis (revue du 09/11, défauts 3 et 4) : documents, échec, tags, reprise d'un devis
// dans une commande. Une lecture impossible ne remet pas le compteur de documents à 0 ; pendant une écriture, pas de
// second lancement ni de fermeture.
public sealed class FenetresConsultationDevisTests : ContexteEcran
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");
    private static readonly EnteteComplement Entete = new(Cle, true, "411100 376", "CLARINS", "Dépliant", "");
    private readonly IComplementsDevis complements = Substitute.For<IComplementsDevis>();
    private readonly ISaisieLignesCommande lignes = Substitute.For<ISaisieLignesCommande>();

    public FenetresConsultationDevisTests()
    {
        Services.AddSingleton(complements);
        Services.AddSingleton(lignes);
    }

    private static IElement Bouton<T>(IRenderedComponent<T> f, string texte) where T : IComponent =>
        f.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private static void Charge<T>(IRenderedComponent<T> f) where T : IComponent =>
        f.WaitForAssertion(() => Assert.Empty(f.FindAll(".chargement")));

    // ---------- Documents ----------

    private IRenderedComponent<FenetreDocuments> Documents(List<int?> fermetures)
    {
        var f = Render<FenetreDocuments>(p => p.Add(x => x.Cle, Cle).Add(x => x.OnFermer, n => fermetures.Add(n)));
        Charge(f);
        return f;
    }

    [Fact]
    public void Documents_lecture_impossible_le_compteur_de_la_liste_ne_change_pas()
    {
        complements.LireDocumentsAsync(Cle, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("SQL0913"));
        var fermetures = new List<int?>();
        var f = Documents(fermetures);

        Clic(Bouton(f, "Fermer"));

        Assert.Contains(Notifications.Liste, n => n.Message == "Lecture des documents impossible : SQL0913");
        Assert.Equal([null], fermetures);
    }

    [Fact]
    public void Documents_suppression_en_cours_ni_relance_ni_fermeture()
    {
        var doc = new DocumentDevis(7, "bat.pdf", null);
        complements.LireDocumentsAsync(Cle, Arg.Any<CancellationToken>()).Returns(new DocumentsDevis(Entete, [doc], true));
        var retenue = new TaskCompletionSource();
        complements.SupprimerDocumentAsync(Cle, 7, Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var fermetures = new List<int?>();
        var f = Documents(fermetures);

        Clic(f.Find("button[title='Supprimer ce document']"));
        f.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        Assert.True(Bouton(f, "Fermer").HasAttribute("disabled"));   // déjà pendant la confirmation
        f.InvokeAsync(() => Dialogues.Repondre(true));
        Traiter();

        Assert.True(f.Find("button[title='Supprimer ce document']").HasAttribute("disabled"));
        Clic(f.Find(".voile"));
        Assert.Empty(fermetures);

        f.InvokeAsync(() => retenue.SetResult());
        f.WaitForAssertion(() => Assert.False(Bouton(f, "Fermer").HasAttribute("disabled")));
        Clic(Bouton(f, "Fermer"));
        Assert.Equal([0], fermetures);
        complements.Received(1).SupprimerDocumentAsync(Cle, 7, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Documents_suppression_abandonnee_rend_la_main()
    {
        complements.LireDocumentsAsync(Cle, Arg.Any<CancellationToken>())
            .Returns(new DocumentsDevis(Entete, [new DocumentDevis(7, "bat.pdf", null)], true));
        var fermetures = new List<int?>();
        var f = Documents(fermetures);

        Clic(f.Find("button[title='Supprimer ce document']"));
        f.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        f.InvokeAsync(() => Dialogues.Repondre(false));
        Traiter();

        Assert.False(Bouton(f, "Fermer").HasAttribute("disabled"));
        complements.DidNotReceive().SupprimerDocumentAsync(Arg.Any<CleDevis>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    // ---------- Échec ----------

    [Fact]
    public void Echec_pas_de_fermeture_pendant_la_suppression()
    {
        complements.LireEchecAsync(Cle, Arg.Any<CancellationToken>())
            .Returns(new EchecDevis(Entete, true, "PX", new DateOnly(2026, 11, 5), "", [new CodeLibelle("PX", "Prix")]));
        var retenue = new TaskCompletionSource();
        complements.SupprimerEchecAsync(Cle, Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var fermetures = new List<FenetreEchec.Resultat?>();
        var f = Render<FenetreEchec>(p => p.Add(x => x.Cle, Cle).Add(x => x.OnFermer, r => fermetures.Add(r)));
        Charge(f);

        Clic(Bouton(f, "Supprimer l'échec"));
        f.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        f.InvokeAsync(() => Dialogues.Repondre(true));
        Traiter();

        Assert.True(Bouton(f, "Annuler").HasAttribute("disabled"));
        Clic(f.Find(".voile"));
        f.Find("form").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        Traiter();
        Assert.Empty(fermetures);

        f.InvokeAsync(() => retenue.SetResult());
        f.WaitForAssertion(() => Assert.Single(fermetures));
        Assert.Equal("", fermetures[0]?.Motif);
    }

    // ---------- Tags ----------

    [Fact]
    public void Tags_pas_de_fermeture_pendant_l_enregistrement()
    {
        complements.LireTagsAsync(Cle, Arg.Any<CancellationToken>())
            .Returns(new TagsDevis(Entete, [new TagDevis(1, "URGENT")], [1]));
        var retenue = new TaskCompletionSource();
        complements.EnregistrerTagsAsync(Cle, Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var fermetures = 0;
        var f = Render<FenetreTags>(p => p.Add(x => x.Cle, Cle).Add(x => x.OnFermer, () => fermetures++));
        Charge(f);

        Clic(Bouton(f, "Enregistrer"));

        Assert.True(Bouton(f, "Annuler").HasAttribute("disabled"));
        Clic(f.Find(".voile"));
        Assert.Equal(0, fermetures);

        f.InvokeAsync(() => retenue.SetResult());
        f.WaitForAssertion(() => Assert.Equal(1, fermetures));
        complements.Received(1).EnregistrerTagsAsync(Cle, Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>());
    }

    // ---------- Reprise d'un devis dans une commande ----------

    [Fact]
    public void Reprise_recherche_sans_critere_une_seule_confirmation_et_une_seule_recherche()
    {
        var commande = new CleCommande(70001, "1");
        lignes.DevisAReprendreAsync(commande, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatRecherche<DevisAReprendre>([], false));
        var f = Render<FenetreRepriseDevis>(p => p.Add(x => x.Commande, commande));

        Soumettre(f.Find("form"));
        f.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        Soumettre(f.Find("form"));                                 // second lancement pendant la confirmation
        f.InvokeAsync(() => Dialogues.Repondre(true));

        f.WaitForAssertion(() => Assert.Contains("Aucun devis chiffré pour ce client", f.Markup));
        lignes.Received(1).DevisAReprendreAsync(commande, Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    // La fenêtre n'écrit rien : Annuler reste possible pendant la préparation de la ligne, qui n'est alors pas ouverte
    [Fact]
    public void Reprise_annulee_pendant_la_preparation_n_ouvre_pas_la_ligne()
    {
        var commande = new CleCommande(70001, "1");
        var devis = new DevisAReprendre(new ReferenceDevis(14119, 0, 1), null, "Dépliant", "", 1000, "UM", 120m, false, 1);
        lignes.DevisAReprendreAsync(commande, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatRecherche<DevisAReprendre>([devis], false));
        var retenue = new TaskCompletionSource<LigneSaisie>();
        lignes.NouvelleDepuisDevisAsync(commande, devis.Devis, null, Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var fermetures = new List<LigneSaisie?>();
        var f = Render<FenetreRepriseDevis>(p => p.Add(x => x.Commande, commande).Add(x => x.OnFermer, l => fermetures.Add(l)));
        f.Find("input").Change("14119");
        Soumettre(f.Find("form"));
        f.WaitForAssertion(() => Assert.NotEmpty(f.FindAll("button.bouton-ligne")));

        Clic(f.Find("button.bouton-ligne"));
        Clic(Bouton(f, "Annuler"));
        f.InvokeAsync(() => retenue.SetResult(new LigneSaisie()));
        Traiter();

        Assert.Equal([null], fermetures);
    }
}
