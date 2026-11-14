using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P4a : texte libre du dossier (DOS596)
public sealed class EcranTexteLibreTests : ContexteEcran
{
    private readonly ITexteLibreDossier service = Substitute.For<ITexteLibreDossier>();

    public EcranTexteLibreTests() => Services.AddSingleton(service);

    private void Dossier(bool solde = false, TypeDossier type = TypeDossier.Of) =>
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new TexteLibreLu(96334, "A", type, "Étiquettes", solde, !solde,
            [new("VERNIS SELECTIF", true), new("Livrer en palettes filmées", false)], "emp"));

    private IRenderedComponent<PageTexteLibre> Ouvrir()
    {
        var ecran = Render<PageTexteLibre>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Lignes_et_gras()
    {
        Dossier();
        var ecran = Ouvrir();

        var lignes = ecran.FindAll(".grille-texte-libre tbody tr");
        Assert.Equal(2, lignes.Count);
        Assert.Contains("gras", lignes[0].ClassName);
        Assert.Equal("VERNIS SELECTIF", ecran.Find(".grille-texte-libre input").GetAttribute("value"));
    }

    [Fact]
    public async Task Modification_gras_insertion_puis_enregistrement()
    {
        Dossier();
        var ecran = Ouvrir();

        Changer(ecran.FindAll(".grille-texte-libre input")[1], "Livrer en cartons");
        Clic(ecran.FindAll(".grille-texte-libre button[title='Mettre en gras']")[0]);
        Clic(ecran.FindAll(".grille-texte-libre button[title='Insérer une ligne au-dessus']")[0]);
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<LigneTexte>>(l =>
            l.Count == 3 && l[0].Texte == "" && l[1] == new LigneTexte("VERNIS SELECTIF", true) && l[2] == new LigneTexte("Livrer en cartons", true)),
            "emp", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Texte_colle_ajoute_a_la_fin()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Coller un texte"));
        Changer(ecran.Find(".coller-texte textarea"), "Ligne A\nLigne B");
        Clic(Bouton(ecran, "Ajouter à la fin"));

        Assert.Equal(4, ecran.FindAll(".grille-texte-libre tbody tr").Count);
    }

    [Fact]
    public void Suppression_d_une_ligne()
    {
        Dossier();
        var ecran = Ouvrir();

        Clic(ecran.FindAll(".grille-texte-libre button[title='Supprimer la ligne']")[0]);

        Assert.Single(ecran.FindAll(".grille-texte-libre tbody tr"));
    }

    [Fact]
    public void Refus_affiche_en_dialogue()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new RegleMetierException("Le texte libre a été modifié par un autre utilisateur depuis son ouverture : rechargez le dossier."));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("modifié par un autre utilisateur", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Dossier_solde_en_lecture_seule()
    {
        Dossier(solde: true);
        var ecran = Ouvrir();

        Assert.Contains("Dossier soldé", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("button.bouton-principal"));
        Assert.Empty(ecran.FindAll(".actions-ligne"));
    }

    // Lot P4e : F17 corps de l'ARC, confirmé avant de remplacer le texte, à enregistrer ensuite
    [Fact]
    public async Task Corps_de_l_arc_remplace_le_texte_apres_confirmation()
    {
        Dossier(type: TypeDossier.CommandeSimple);
        service.CorpsArcAsync(96334, "A", Arg.Any<CancellationToken>()).Returns([new LigneTexte("Nous accusons réception de votre commande", true)]);
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Corps de l'ARC"));
        ecran.WaitForAssertion(() => Assert.Contains("remplace le texte libre", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<LigneTexte>>(l => l.Count == 1 && l[0].Gras
            && l[0].Texte.StartsWith("Nous accusons")), "emp", Arg.Any<CancellationToken>());
    }

    // F18 sans offre : rien ne change, sans question
    [Fact]
    public void Corps_de_l_offre_vide_ne_change_rien()
    {
        Dossier();
        service.CorpsOffreAsync(96334, "A", Arg.Any<CancellationToken>()).Returns([]);
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Corps de l'offre"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Message.Contains("Pas de texte")));
        Assert.Null(Dialogues.Courante);
        Assert.Contains("VERNIS SELECTIF", ecran.Markup);
    }

    // L'ARC ne concerne que les fabrications simples : pas de « Corps de l'ARC » sur un OF
    [Fact]
    public void Pas_de_corps_de_l_arc_sur_un_of()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.DoesNotContain(ecran.FindAll("button"), b => b.TextContent.Contains("Corps de l'ARC"));
        Assert.Contains(ecran.FindAll("button"), b => b.TextContent.Contains("Corps de l'offre"));
    }

    // Lot P4f : dossier sans texte libre, texte proposé (devis ou canevas du chapitre 9) affiché sans être écrit
    private void DossierSansTexte(PropositionTexte? proposition) =>
        service.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new TexteLibreLu(96334, "A", TypeDossier.Of, "Étiquettes", false, true,
            [], "", proposition));

    [Fact]
    public async Task Texte_propose_affiche_puis_enregistre()
    {
        DossierSansTexte(new PropositionTexte(OrigineProposition.Canevas, [new("*****  CARACTERISTIQUES *****", true), new("FORMAT OUVERT : 21 x 29,7", false)]));
        var ecran = Ouvrir();

        Assert.Contains("canevas du chapitre 9", ecran.Find(".proposition-texte").TextContent);
        Assert.Equal(2, ecran.FindAll(".grille-texte-libre tbody tr").Count);
        await service.DidNotReceiveWithAnyArgs().EnregistrerAsync(default, default!, default!, default!, default);

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<LigneTexte>>(l => l.Count == 2 && l[0].Gras
            && l[1].Texte == "FORMAT OUVERT : 21 x 29,7"), "", Arg.Any<CancellationToken>());
    }

    // Retour sans rien changer à la proposition : pas de question
    [Fact]
    public void Proposition_non_modifiee_retour_sans_question()
    {
        DossierSansTexte(new PropositionTexte(OrigineProposition.Devis, [new("VERNIS SELECTIF", false)]));
        var ecran = Ouvrir();

        Assert.Contains("texte libre du devis", ecran.Find(".proposition-texte").TextContent);
        Clic(Bouton(ecran, "Retour au dossier"));

        Assert.Null(Dialogues.Courante);
    }

    [Fact]
    public void Sans_proposition_texte_vide()
    {
        DossierSansTexte(null);
        var ecran = Ouvrir();

        Assert.Empty(ecran.FindAll(".proposition-texte"));
        Assert.Contains("Aucun texte libre", ecran.Markup);
    }

    // F13 : la proposition remplace le texte saisi après confirmation
    [Fact]
    public async Task Reprendre_le_canevas_remplace_le_texte_apres_confirmation()
    {
        Dossier();
        service.PropositionAsync(96334, "A", Arg.Any<CancellationToken>())
            .Returns(new PropositionTexte(OrigineProposition.Canevas, [new("Notre commande n°", false)]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Reprendre le canevas"));
        ecran.WaitForAssertion(() => Assert.Contains("remplace le texte libre", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll(".grille-texte-libre tbody tr")));
        Assert.Equal("Notre commande n°", ecran.Find(".grille-texte-libre input").GetAttribute("value"));
        await service.DidNotReceiveWithAnyArgs().EnregistrerAsync(default, default!, default!, default!, default);
    }

    [Fact]
    public void Reprendre_le_canevas_sans_canevas_ne_change_rien()
    {
        Dossier();
        service.PropositionAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new PropositionTexte(OrigineProposition.Aucune, []));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Reprendre le canevas"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Message.Contains("Ni texte libre du devis")));
        Assert.Null(Dialogues.Courante);
        Assert.Equal(2, ecran.FindAll(".grille-texte-libre tbody tr").Count);
    }
}