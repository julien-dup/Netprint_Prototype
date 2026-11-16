using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// En-tête d'un dossier de fabrication (lot P2a, DOS500 option 02) : chargement, dossier introuvable, erreurs sous les zones,
// enregistrement et retour à la fiche, refus, droits et dossier soldé, facturation automatique pour une commande simple seulement.
public sealed class EcranEnteteDossierTests : ContexteEcran
{
    private readonly ISaisieEnteteDossier saisie = Substitute.For<ISaisieEnteteDossier>();
    private readonly IFacturationAutomatique facturation = Substitute.For<IFacturationAutomatique>();

    public EcranEnteteDossierTests()
    {
        Services.AddSingleton(saisie);
        Services.AddSingleton(facturation);
        Contexte();
    }

    private void Contexte(bool modifier = true) =>
        saisie.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteSaisieDossier(modifier, false, false,
            [new CodeLibelleDossier("CH", "Chèque")], [new CodeLibelleDossier("V01", "Vente")], [new CodeLibelleDossier("M", "Mille")],
            [new CodeLibelleDossier("OF", "Offset")]));

    private static EnteteDossierSaisie Entete(TypeDossier type = TypeDossier.Of, bool solde = false) => new()
    {
        Numero = 96334, Cle = "A", Type = type, CompteGeneral = 411100, CompteClient = 376, NomClient = "CLARINS", Categorie = "ET",
        SousCategorie = "01", DateDossier = new DateOnly(2026, 11, 2), Modele = 812, Solde = solde, Designation1 = "Étiquettes 50 x 30",
        Quantite = 12_000, ModeReglement = "CH",
    };

    private IRenderedComponent<PageEnteteDossier> Afficher(EnteteDossierSaisie? entete)
    {
        saisie.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(entete);
        var ecran = Render<PageEnteteDossier>(p => p.Add(x => x.Numero, 96334).Add(x => x.Cle, "A"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Chargement_affiche_l_identite_et_les_zones()
    {
        var ecran = Afficher(Entete());

        Assert.Equal("OF", ecran.Find(".sur-titre").TextContent);
        Assert.Equal("96334/A", ecran.Find(".code-titre").TextContent);
        Assert.Contains("CLARINS", ecran.Find(".titre-panneau").TextContent);
        Assert.Contains("dossier du 02/11/2026 · modèle 812", Texte(ecran.Find(".titre-panneau")));
        Assert.Equal("Étiquettes 50 x 30", ecran.Find("input[maxlength='40']").GetAttribute("value"));
        Assert.False(ecran.Find("fieldset.formulaire-entete").HasAttribute("disabled"));
        Assert.Empty(ecran.FindAll(".avertissement-saisie"));
    }

    // Revue du 16/11 : pas de conditions de règlement sur un OF
    [Theory]
    [InlineData(TypeDossier.Of, false)]
    [InlineData(TypeDossier.CommandeSimple, true)]
    public void Conditions_de_reglement_pour_une_commande_simple_seulement(TypeDossier type, bool affichees)
    {
        var ecran = Afficher(Entete(type));

        var titres = ecran.FindAll(".carte h3").Select(h => h.TextContent).ToList();
        Assert.Equal(affichees, titres.Contains("Conditions"));
        Assert.Equal(!affichees, titres.Contains("Options"));
        Assert.Equal(affichees, ecran.FindAll(".champ span").Any(x => x.TextContent == "Règlement"));
        Assert.Equal(affichees, ecran.FindAll(".champ span").Any(x => x.TextContent == "Facturation"));
    }

    [Fact]
    public async Task Devis_choisi_dans_les_devis_du_client()
    {
        var ecran = Afficher(Entete());
        var fenetres = Services.GetRequiredService<NetPrint.Web.Commun.FenetresChoix>();

        Clic(ecran.FindAll(".bouton-liste").Single(b => b.GetAttribute("title")!.StartsWith("Devis du client")));
        ecran.WaitForAssertion(() => Assert.Equal(NetPrint.Noyau.ListesDeChoix.ListeChoix.Devis, fenetres.Courante?.Liste));
        Assert.Equal("411100 376", fenetres.Courante!.Parent);
        await ecran.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(
            new NetPrint.Noyau.ListesDeChoix.LigneChoix(["45951", "0", "1"], ["45951", "0", "1", "COUV REF", "5000", "03/11/2026", ""])));

        ecran.WaitForAssertion(() => Assert.Equal("45951", ecran.Find("input.num6[type=number]").GetAttribute("value")));
        Assert.Equal("0", ecran.Find("input[title='Version']").GetAttribute("value"));
        Assert.Equal("1", ecran.Find("input[title='Hypothèse']").GetAttribute("value"));
    }

    // Revue du 16/11 : recherche (⋯ / F4) sur les zones codées ; coche « Édition des étiquettes » retirée (pas utilisée)
    [Fact]
    public void Recherches_sur_les_zones_codees()
    {
        var ecran = Afficher(Entete());

        var titres = ecran.FindAll(".bouton-liste").Select(b => b.GetAttribute("title")!.Replace(" (F4)", "")).ToList();
        Assert.Equal(["Devis du client", "Dossier précédent", "Dossier mère", "Contacts du client", "Machine principale", "Machine secondaire",
            "Norme", "Code stat. 1", "Code stat. 2", "Code stat. 3"], titres.Where(t => t is "Devis du client" or "Dossier précédent" or "Dossier mère"
                or "Contacts du client" or "Machine principale" or "Machine secondaire" or "Norme" or "Code stat. 1" or "Code stat. 2" or "Code stat. 3"));
        Assert.DoesNotContain("Édition des étiquettes", ecran.Markup);
    }

    [Theory]
    [InlineData("Dossier précédent", "Dossier", null)]
    [InlineData("Contacts du client", "Contact", "411100 376")]
    [InlineData("Code stat. 2", "CodeStatistique", "A2")]
    public async Task Recherche_ouvre_la_bonne_liste(string titre, string liste, string? parent)
    {
        var ecran = Afficher(Entete());
        var fenetres = Services.GetRequiredService<NetPrint.Web.Commun.FenetresChoix>();

        Clic(ecran.FindAll(".bouton-liste").Single(b => b.GetAttribute("title") == $"{titre} (F4)"));

        ecran.WaitForAssertion(() => Assert.Equal(liste, fenetres.Courante?.Liste.ToString()));
        Assert.Equal(parent, fenetres.Courante!.Parent);
        await ecran.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(null));
    }

    [Fact]
    public async Task Dossier_precedent_choisi_avec_sa_cle()
    {
        var ecran = Afficher(Entete());
        var fenetres = Services.GetRequiredService<NetPrint.Web.Commun.FenetresChoix>();

        Clic(ecran.FindAll(".bouton-liste").Single(b => b.GetAttribute("title") == "Dossier précédent (F4)"));
        ecran.WaitForAssertion(() => Assert.NotNull(fenetres.Courante));
        await ecran.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(
            new NetPrint.Noyau.ListesDeChoix.LigneChoix(["24637"], ["24637", "V", "COUV REF", "AUBADE", "03/10/2026", ""])));

        ecran.WaitForAssertion(() => Assert.Equal("V", ecran.FindAll("input.code-cle")[0].GetAttribute("value")));
        Assert.Equal("24637", ecran.FindAll("input.code-cle")[0].PreviousElementSibling!.GetAttribute("value"));
    }

    // Revue du 16/11 : libellés du type de produit (AA0002 de la société 11), nombre d'éléments, formats sur une ligne
    [Fact]
    public void Libelles_du_type_de_produit_et_nombre_d_elements()
    {
        var e = Entete();
        e.TypeProduit = new TypeProduitDossier("FORMAT FINI", "NBRE DE FORME IMPRIMANTES", "NBRE DE LIASSES", false, false, false, false);
        (e.LargeurFini, e.HauteurFini, e.NbElements) = (70m, 140m, 2);
        var ecran = Afficher(e);

        var libelles = ecran.FindAll(".champ > span:first-child").Select(x => x.TextContent).ToList();
        Assert.Contains("Format fini", libelles);
        Assert.Contains("Nbre de forme imprimantes", libelles);
        Assert.DoesNotContain("Format ouvert", libelles);          // TPOPT1 1er car. = N
        Assert.DoesNotContain("Nbre de liasses", libelles);        // ONNLC = N
        Assert.Equal(2, ecran.FindAll("input[aria-label^='Format fini']").Count);   // pas de 3e côté
        Assert.Equal("2", ecran.Find("input[title='Nbre de forme imprimantes']").GetAttribute("value"));
    }

    // Revue du 16/11 : pas de client facturé, de code vente ni d'adresse d'envoi de l'ARC sur un OF
    [Theory]
    [InlineData(TypeDossier.Of, false)]
    [InlineData(TypeDossier.CommandeSimple, true)]
    public void Facturation_et_ARC_pour_une_commande_simple_seulement(TypeDossier type, bool affiches)
    {
        var ecran = Afficher(Entete(type));

        var libelles = ecran.FindAll(".champ > span:first-child").Select(x => x.TextContent).ToList();
        Assert.Equal(affiches, libelles.Contains("Client facturé"));
        Assert.Equal(affiches, libelles.Contains("Code vente"));
        Assert.Equal(affiches, libelles.Contains("Adresse d'envoi ARC"));
    }

    [Fact]
    public void Dossier_introuvable_le_dit()
    {
        var ecran = Afficher(null);

        Assert.Contains("Le dossier 96334 n'existe pas ou ne vous est pas accessible.", ecran.Find(".carte-message").TextContent);
        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Enregistrer"));
    }

    [Fact]
    public async Task Enregistrement_revient_a_la_fiche_du_dossier()
    {
        saisie.ModifierAsync(Arg.Any<EnteteDossierSaisie>(), Arg.Any<CancellationToken>())
            .Returns(["La date de fin de fabrication de l'article 037625 est gardée."]);
        var ecran = Afficher(Entete());

        Changer(ecran.Find("input[maxlength='40']"), "Étiquettes 60 x 40");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A", Adresse));
        await saisie.Received(1).ModifierAsync(Arg.Is<EnteteDossierSaisie>(e => e.Designation1 == "Étiquettes 60 x 40"), Arg.Any<CancellationToken>());
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && n.Message == "En-tête du dossier 96334/A enregistré.");
        Assert.Contains(Notifications.Liste, n => n.Genre == "info" && n.Message.Contains("037625", StringComparison.Ordinal));
    }

    [Fact]
    public void Erreurs_de_controle_affichees_sous_les_zones()
    {
        saisie.ModifierAsync(Arg.Any<EnteteDossierSaisie>(), Arg.Any<CancellationToken>()).ThrowsAsync(new SaisieDossierInvalideException([
            new(nameof(EnteteDossierSaisie.Quantite), "La quantité est obligatoire."),
            new(nameof(EnteteDossierSaisie.ModeReglement), "Mode de règlement inconnu."),
        ]));
        var ecran = Afficher(Entete(TypeDossier.CommandeSimple));   // conditions de règlement : commande simple seulement

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Equal("2 zones à corriger.", ecran.Find(".erreur-saisie").TextContent));
        var erreurs = ecran.FindAll(".en-erreur .message-erreur").Select(e => e.TextContent).ToList();
        Assert.Equal(["La quantité est obligatoire.", "Mode de règlement inconnu."], erreurs);
        Assert.Equal("", Adresse);
        Assert.False(Bouton(ecran, "Enregistrer").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Refus_du_service_affiche_en_dialogue()
    {
        saisie.ModifierAsync(Arg.Any<EnteteDossierSaisie>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Le dossier a été modifié entre-temps."));
        var ecran = Afficher(Entete());

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Equal("Le dossier a été modifié entre-temps.", Dialogues.Courante?.Message));
        Assert.Equal("En-tête du dossier", Dialogues.Courante!.Titre);
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Assert.Equal("", Adresse);
    }

    [Fact]
    public void Sans_le_droit_de_modifier_la_saisie_est_fermee()
    {
        Contexte(modifier: false);
        var ecran = Afficher(Entete());

        Assert.Equal("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.", ecran.Find(".avertissement-saisie").TextContent);
        Assert.True(ecran.Find("fieldset.formulaire-entete").HasAttribute("disabled"));
        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Enregistrer"));
    }

    [Fact]
    public void Dossier_solde_non_modifiable()
    {
        var ecran = Afficher(Entete(solde: true));

        Assert.Equal("Le dossier est soldé : son en-tête ne peut plus être modifié.", ecran.Find(".avertissement-saisie").TextContent);
        Assert.True(ecran.Find("fieldset.formulaire-entete").HasAttribute("disabled"));
        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Enregistrer"));
    }

    [Fact]
    public void Retour_a_la_fiche_du_dossier()
    {
        var ecran = Afficher(Entete());

        Clic(Bouton(ecran, "Retour au dossier"));

        Assert.Equal("production/dossiers/96334/A", Adresse);
    }

    [Fact]
    public void Facturation_automatique_absente_pour_un_of()
    {
        var ecran = Afficher(Entete(TypeDossier.Of));

        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Facturation automatique"));
    }

    [Fact]
    public async Task Facturation_automatique_ouverte_pour_une_commande_simple()
    {
        facturation.LireAsync(new CleCommande(96334, "A"), Arg.Any<CancellationToken>()).Returns(new FacturationAutomatique { Automatique = true });
        var ecran = Afficher(Entete(TypeDossier.CommandeSimple));
        Assert.Contains("Commande simple", ecran.Find(".sur-titre").TextContent);

        Clic(Bouton(ecran, "Facturation automatique"));

        ecran.WaitForAssertion(() => Assert.Contains("dossier 96334/A", ecran.Find(".fenetre-facturation-auto .titre-fenetre").TextContent));
        await facturation.Received(1).LireAsync(new CleCommande(96334, "A"), Arg.Any<CancellationToken>());
        Clic(ecran.Find(".fenetre-facturation-auto .pied-fenetre button[type='button']"));
        Assert.Empty(ecran.FindAll(".fenetre-facturation-auto"));
    }
}
