using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Edi;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Edi;
using NetPrint.Web.Commun;
using NSubstitute;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Tableau de bord EDI (lot 1) : rien chargé à l'ouverture, lignes et couleurs, pastilles de statut, double-clic vers la fiche ;
// fiche d'une ligne EDI (lignes rattachées, ligne inconnue)
public sealed class EcransEdiTests : ContexteEcran
{
    private readonly ITableauBordEdi tableauBord = Substitute.For<ITableauBordEdi>();
    private readonly IPreferencesGrilles preferences = Substitute.For<IPreferencesGrilles>();
    private readonly ITraitementAppelsEdi traitement = Substitute.For<ITraitementAppelsEdi>();
    private readonly IConfirmationEdi confirmation = Substitute.For<IConfirmationEdi>();
    private readonly IActionsEdi actions = Substitute.For<IActionsEdi>();
    private readonly IRattachementEdi rattachement = Substitute.For<IRattachementEdi>();
    private readonly IEditionsEdi editions = Substitute.For<IEditionsEdi>();
    private readonly NetPrint.Noyau.Evenements.IEvenements evenements = Substitute.For<NetPrint.Noyau.Evenements.IEvenements>();

    public EcransEdiTests()
    {
        Services.AddSingleton(tableauBord);
        Services.AddSingleton(preferences);
        Services.AddSingleton(traitement);
        Services.AddSingleton(confirmation);
        Services.AddSingleton(actions);
        Services.AddSingleton(rattachement);
        Services.AddSingleton(editions);
        Services.AddSingleton(evenements);
        Services.AddSingleton(Substitute.For<ISaisieCommandes>());
        Services.AddScoped<EtatTableauBordEdi>();
        preferences.LireAsync(Arg.Any<string>()).Returns(_ => new PreferencesGrille());
    }

    private IRenderedComponent<PageTableauBordEdi> Rechercher()
    {
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Rien_n_est_charge_a_l_ouverture()
    {
        var ecran = Render<PageTableauBordEdi>();

        Assert.Empty(tableauBord.ReceivedCalls());
        Assert.Contains("Choisissez les critères", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("table"));
    }

    [Fact]
    public void Lignes_affichees_avec_couleurs_et_pastilles_de_statut()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
        [
            TableauBordEdiTests.Ligne(1, "AT"),
            TableauBordEdiTests.Ligne(2, "SU", contrat: ""),
            TableauBordEdiTests.Ligne(3, "CO", liees: 1, qteLiee: 500, qteLivree: 200),
        ], false));
        var ecran = Rechercher();

        Assert.Contains("3 lignes EDI", Texte(ecran.Find(".compteur")));
        var lignes = ecran.FindAll("table.grille-edi tbody tr[title]");
        Assert.Equal(3, lignes.Count);
        Assert.Contains("En attente", Texte(lignes[0]));
        Assert.Contains("Appel", Texte(lignes[0]));
        Assert.Contains("edi-supprimee", lignes[1].ClassName);
        Assert.Contains("Cde ferme", Texte(lignes[1]));
        Assert.Contains("edi-partielle", lignes[2].ClassName);

        // Pastille « Confirmée » : seule la ligne confirmée reste
        Clic(ecran.FindAll(".pastille-etat").Single(b => b.TextContent.Contains("Confirmée")));
        Assert.Single(ecran.FindAll("table.grille-edi tbody tr[title]"));
    }

    [Fact]
    public void Double_clic_ouvre_la_fiche_de_la_ligne()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatTableauBordEdi([TableauBordEdiTests.Ligne(8361)], false));
        var ecran = Rechercher();

        DoubleClic(ecran.Find("table.grille-edi tbody tr[title]"));

        Assert.Equal("ventes/edi/8361", Adresse);
    }

    [Fact]
    public void Criteres_incoherents_signales()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>())
            .Returns<ResultatTableauBordEdi>(_ => throw new NetPrint.Socle.RegleMetierException("Saisissez le compte général du client."));
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal("Saisissez le compte général du client.", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Fiche_avec_lignes_rattachees_et_livraisons()
    {
        var ligne = TableauBordEdiTests.Ligne(8361, "CO", liees: 1, qteLiee: 500, qteLivree: 500);
        tableauBord.LireAsync(8361, Arg.Any<CancellationToken>()).Returns(new FicheLigneEdi(ligne, 3, ["PARFUMS DIOR", "RUE X", "45800 SAINT-JEAN-DE-BRAYE"],
            "F1", "M1", "G1", "G2", [],
            [new LigneRattacheeEdi(8361, 96334, "8", 12, 4, "4302458036-10", "398688", "", 500, 500, new DateOnly(2026, 4, 2), true, 979m, "LM", 3)],
            [new LivraisonLigneEdi(29379, new DateOnly(2026, 4, 2), 96334, "8", 12, 500)], []));

        var ecran = Render<PageLigneEdi>(p => p.Add(x => x.Id, 8361L));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));

        Assert.Contains("Appel 4302458036 · poste 00010", Texte(ecran.Find("h1")));
        Assert.Contains("Livrée", Texte(ecran.Find("h1")));
        Assert.Contains("4302458036-10", Texte(ecran.Find(".entete-edi")));
        var tables = ecran.FindAll("table.grille");
        Assert.Equal(2, tables.Count);
        Assert.Contains("96334/8", Texte(tables[0]));
        Assert.Contains("29379", Texte(tables[1]));
        Assert.Contains("SAINT-JEAN-DE-BRAYE", Texte(ecran.Find(".cartes-edi")));
    }

    [Fact]
    public void Fiche_d_une_ligne_inconnue()
    {
        tableauBord.LireAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns((FicheLigneEdi?)null);

        var ecran = Render<PageLigneEdi>(p => p.Add(x => x.Id, 5L));
        ecran.WaitForAssertion(() => Assert.Contains("n'existe pas", ecran.Find(".avertissement").TextContent));
    }

    [Fact]
    public void Analyse_automatique_des_lignes_de_l_assistante_avec_rapport()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
        [
            TableauBordEdiTests.Ligne(1, "AT"),
            TableauBordEdiTests.Ligne(2, "VA"),
            TableauBordEdiTests.Ligne(3, "NC"),
        ], false));
        IReadOnlyList<long>? ids = null;
        traitement.AnalyserAsync("CD", Arg.Any<IReadOnlyList<long>>(), Arg.Any<CancellationToken>()).Returns(x =>
        {
            ids = x.Arg<IReadOnlyList<long>>();
            return (IReadOnlyList<ResultatAnalyseEdi>)[new(1, "4302458036", "00010", "398688", true, "1 appel créé pour le 02/12/2026.")];
        });
        var ecran = Render<PageTableauBordEdi>();
        Changer(ecran.FindAll("input").First(i => i.GetAttribute("title")?.StartsWith("Initiales") == true), "CD");
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.Contains("(2)", ecran.FindAll("button").Single(b => b.TextContent.Contains("Analyse automatique")).TextContent));

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Analyse automatique")));
        ecran.WaitForAssertion(() => Assert.Contains("2 lignes", Dialogues.Courante?.Message));
        Dialogues.Repondre(true);

        ecran.WaitForAssertion(() => Assert.Contains("1 appel créé", Dialogues.Courante?.Message));
        Assert.Equal([1L, 3L], ids);
    }

    [Fact]
    public void Confirmation_des_lignes_validees_cochees_avec_rapport()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
        [
            TableauBordEdiTests.Ligne(1, "VA", liees: 1, qteLiee: 500),
            TableauBordEdiTests.Ligne(2, "AT"),
            TableauBordEdiTests.Ligne(3, "VM", liees: 1, qteLiee: 500) with { Commande = "4302458099" },
            TableauBordEdiTests.Ligne(5, "VA"),   // sans ligne rattachée : pas proposée
            TableauBordEdiTests.Ligne(4, "CO"),
        ], false));
        IReadOnlyList<long>? ids = null;
        confirmation.ConfirmerAsync(Arg.Any<IReadOnlyList<long>>(), false, Arg.Any<CancellationToken>()).Returns(x =>
        {
            ids = x.Arg<IReadOnlyList<long>>();
            return (IReadOnlyList<ResultatConfirmationEdi>)[new(3, "4302458099", "00010", true, "confirmée avec modification (ordrsp-DIOR.edi).")];
        });
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.Contains("(2)", ecran.FindAll("button").Single(b => b.TextContent.Contains("Confirmer")).TextContent));

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Confirmer")));
        var fenetre = ecran.Find(".fenetre-selection-edi");
        Assert.Equal(2, fenetre.QuerySelectorAll("tbody tr").Length);   // seulement les lignes validées
        Assert.True(fenetre.QuerySelectorAll("button").Single(b => b.TextContent.Trim().StartsWith("Confirmer")).HasAttribute("disabled"));   // rien de coché au départ

        ecran.Find("input[aria-label='Choisir 4302458099-00010']").Change(true);
        Clic(ecran.Find(".fenetre-selection-edi").QuerySelectorAll("button").Single(b => b.TextContent.Contains("Confirmer (1)")));

        ecran.WaitForAssertion(() => Assert.Contains("confirmée avec modification", Dialogues.Courante?.Message));
        Assert.Equal([3L], ids);
        Assert.Empty(ecran.FindAll(".fenetre-selection-edi"));
    }

    [Fact]
    public void Reemission_proposee_pour_les_lignes_confirmees_non_livrees()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
        [
            TableauBordEdiTests.Ligne(1, "CO", liees: 1, qteLiee: 500),
            TableauBordEdiTests.Ligne(2, "CM", liees: 1, qteLiee: 500, qteLivree: 500),
            TableauBordEdiTests.Ligne(3, "VA"),
        ], false));
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.NotEmpty(ecran.FindAll("button").Where(b => b.TextContent.Contains("Réémettre"))));

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Réémettre")));
        Assert.Single(ecran.Find(".fenetre-selection-edi").QuerySelectorAll("tbody tr"));
    }

    [Fact]
    public void Suppression_demande_s_il_faut_aussi_supprimer_les_appels()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
        [
            TableauBordEdiTests.Ligne(1, "NC"),
            TableauBordEdiTests.Ligne(2, "VA"),
        ], false));
        actions.AppelsAsync(Arg.Any<IReadOnlyList<long>>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<AppelsLigneEdi>)[new(1, 2, 1)]);
        actions.SupprimerAsync(Arg.Any<IReadOnlyList<long>>(), true, Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ResultatActionEdi>)[new(1, "4302458036", "00010", true, "supprimée avec 2 appels NetPrint.")]);
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.Contains("(1)", ecran.FindAll("button").Single(b => b.TextContent.Contains("Supprimer…")).TextContent));

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Supprimer…")));
        ecran.Find("input[aria-label='Choisir 4302458036-00010']").Change(true);
        Clic(ecran.Find(".fenetre-selection-edi").QuerySelectorAll("button").Single(b => b.TextContent.Contains("Supprimer (1)")));

        ecran.WaitForAssertion(() => Assert.Contains("Supprimer 1 ligne EDI. Ces lignes ont 2 appels NetPrint qui peuvent être supprimés avec elles (1 autre reste", Dialogues.Courante?.Message));
        Dialogues.Repondre(true);

        ecran.WaitForAssertion(() => Assert.Contains("supprimée avec 2 appels", Dialogues.Courante?.Message));
        actions.Received(1).SupprimerAsync(Arg.Is<IReadOnlyList<long>>(x => x.SequenceEqual(new long[] { 1 })), true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Changement_d_assistante_des_lignes_cochees()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
            [TableauBordEdiTests.Ligne(1, "VA")], false));
        actions.ChangerAssistanteAsync(Arg.Any<IReadOnlyList<long>>(), "ADR", Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ResultatActionEdi>)[new(1, "4302458036", "00010", true, "attribuée à ADR.")]);
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.NotEmpty(ecran.FindAll("button").Where(b => b.TextContent.Contains("Changer d'assistante"))));

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Changer d'assistante")));
        ecran.Find("input[aria-label='Choisir 4302458036-00010']").Change(true);
        var attribuer = () => ecran.Find(".fenetre-selection-edi").QuerySelectorAll("button").Single(b => b.TextContent.Contains("Attribuer"));
        Assert.True(attribuer().HasAttribute("disabled"));   // assistante pas encore saisie
        ecran.Find(".fenetre-selection-edi input.code").Input("adr");
        Clic(attribuer());

        ecran.WaitForAssertion(() => Assert.Contains("attribuée à ADR", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Suppression_abandonnee_a_la_question_des_appels()
    {
        tableauBord.RechercherAsync(Arg.Any<CriteresEdi>(), Arg.Any<CancellationToken>()).Returns(new ResultatTableauBordEdi(
            [TableauBordEdiTests.Ligne(1, "NC")], false));
        actions.AppelsAsync(Arg.Any<IReadOnlyList<long>>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<AppelsLigneEdi>)[new(1, 1, 0)]);
        var ecran = Render<PageTableauBordEdi>();
        Soumettre(ecran.Find("form"));
        ecran.WaitForAssertion(() => Assert.NotEmpty(ecran.FindAll("button").Where(b => b.TextContent.Contains("Supprimer…"))));
        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Supprimer…")));
        ecran.Find("input[aria-label='Choisir 4302458036-00010']").Change(true);
        Clic(ecran.Find(".fenetre-selection-edi").QuerySelectorAll("button").Single(b => b.TextContent.Contains("Supprimer (1)")));

        ecran.WaitForAssertion(() => Assert.Contains("Supprimer aussi ces appels", Dialogues.Courante?.Message));
        Dialogues.Repondre(false);
        ecran.WaitForAssertion(() => Assert.Contains("en gardant les appels", Dialogues.Courante?.Message));
        Dialogues.Repondre(false);   // abandon : rien n'est supprimé

        actions.DidNotReceive().SupprimerAsync(Arg.Any<IReadOnlyList<long>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    // ---------- Rattachement sans Analyse (lot 6) ----------

    [Fact]
    public void Rattachement_des_lignes_d_une_commande_ferme()
    {
        var l = TableauBordEdiTests.Ligne(7, "AT", contrat: "");   // 500 pour le 02/04/2026
        rattachement.PreparerAsync(7, Arg.Any<CancellationToken>()).Returns(new PreparationRattachementEdi(l, null,
        [
            new(90001, "9", 1, 0, "398688", "", 300, 0, new DateOnly(2026, 4, 2), false, false),
            new(90001, "9", 2, 0, "398688", "", 200, 0, new DateOnly(2026, 4, 9), false, false),
        ]));
        SaisieRattachementEdi? saisie = null;
        rattachement.EnregistrerAsync(7, Arg.Any<SaisieRattachementEdi>(), Arg.Any<CancellationToken>()).Returns(x =>
        {
            saisie = x.Arg<SaisieRattachementEdi>();
            return new ResultatRattachementEdi(2, "VA", 500, new DateOnly(2026, 4, 2));
        });
        var ecran = Render<RattachementLignesEdi>(p => p.Add(x => x.Id, 7L));

        // Toutes les lignes au n° d'appel cochées au départ (comme le WinDev) : 500 à partir du 02/04, pas d'écart
        ecran.WaitForAssertion(() => Assert.Equal(2, ecran.FindAll("tbody input[type=checkbox][checked]").Count));
        Assert.DoesNotContain("écart avec la demande", ecran.Markup);
        // En décocher une : écart signalé, « Avec écart » coché, réponse exigée par le service
        ecran.Find("input[aria-label='Rattacher 90001/9 ligne 2']").Change(false);
        Assert.Contains("écart avec la demande", ecran.Markup);
        ecran.Find("input[aria-label='Rattacher 90001/9 ligne 2']").Change(true);

        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Rattacher et valider")));
        ecran.WaitForAssertion(() => Assert.NotNull(saisie));
        Assert.Equal(["90001/9/1", "90001/9/2"], saisie!.Lignes.Order());
        Assert.False(saisie.AvecEcart);
    }

    [Fact]
    public void Rattachement_bloque_par_un_stock_negatif()
    {
        var l = TableauBordEdiTests.Ligne(8, "AT", contrat: "");
        rattachement.PreparerAsync(8, Arg.Any<CancellationToken>()).Returns(new PreparationRattachementEdi(l, null,
            [new(90001, "9", 1, 0, "398688", "", 500, 0, new DateOnly(2026, 4, 2), false, false)],
            RegleRattachementEdi.MessageStockNegatif(l, (new DateOnly(2026, 4, 9), -50m))));
        var ecran = Render<RattachementLignesEdi>(p => p.Add(x => x.Id, 8L));

        ecran.WaitForAssertion(() => Assert.Contains("Stock négatif au 09/04/2026", ecran.Markup));
        Assert.True(ecran.FindAll("button").Single(b => b.TextContent.Contains("Rattacher et valider")).HasAttribute("disabled"));
    }

    // ---------- Réponse à un appel (lot 2) ----------

    private static readonly CleCommande Cde = new(90002, "9");

    private static TraitementAppelEdi Preparation(params ReponseEdi[] reponses) => new(TableauBordEdiTests.Ligne(8361), ModeTraitementEdi.Reponse, null,
        [new BlocAppelEdi("B1", 90002, "X", Cde, 1, "DIOR", 10m, "PC", 100,
            0, [new MouvementBlocEdi(new DateOnly(2026, 12, 5), "Commande client", 7, -60, 40, false)], reponses)], []);

    private IRenderedComponent<ReponseAppelEdi> Reponse(TraitementAppelEdi prep)
    {
        traitement.PreparerAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(prep);
        var ecran = Render<ReponseAppelEdi>(p => p.Add(x => x.Id, 8361L));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Reponse_affiche_le_bloc_et_les_appels_existants()
    {
        var ecran = Reponse(Preparation(new ReponseEdi(Cde, 3, 20, new DateOnly(2026, 12, 1), 0, false, 0),
            new ReponseEdi(Cde, 4, 30, new DateOnly(2026, 12, 2), 30, false, 0)));

        Assert.Contains("OF 90002/X", Texte(ecran.Find(".entete-bloc-edi")));
        Assert.Contains("40", Texte(ecran.Find(".bloc-edi table")));
        var reponses = ecran.FindAll(".reponse-edi");
        Assert.Equal(3, reponses.Count);   // 2 appels + une ligne vide
        Assert.Contains("Appel ligne 3", Texte(reponses[0]));
        Assert.Equal("20", reponses[0].QuerySelector("input[type=number]")!.GetAttribute("value"));
        Assert.True(reponses[1].QuerySelector("input[type=number]")!.HasAttribute("disabled"));   // livré
        Assert.Contains("livré 30", Texte(reponses[1]));
        Assert.Contains("Nouvel appel", Texte(reponses[2]));
        Assert.Empty(reponses[2].QuerySelectorAll("button[title^='Événements']"));   // pas d'événements avant l'appel

        // 💬 d'un appel : ses événements (PREP…) de ligne de commande, en lecture sans le droit de modifier
        evenements.ListerAsync(Arg.Any<NetPrint.Noyau.Evenements.ObjetEvenements>(), Arg.Any<CancellationToken>())
            .Returns(new NetPrint.Socle.ResultatRecherche<NetPrint.Noyau.Evenements.Evenement>([], false));
        Clic(reponses[0].QuerySelector("button[title^='Événements']")!);
        ecran.WaitForAssertion(() => Assert.Contains("Ligne 3 de la commande 90002/9", ecran.Find(".fenetre-commentaires .titre-fenetre").TextContent));
        Assert.DoesNotContain(ecran.FindAll(".fenetre-commentaires button"), x => x.TextContent.Contains("Nouvel"));
        evenements.Received().ListerAsync(Arg.Is<NetPrint.Noyau.Evenements.ObjetEvenements>(o => o.LigneCommande == 3 && o.Commande == 90002), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Avertissements_acceptes_puis_enregistrement_relance()
    {
        var ecran = Reponse(Preparation());
        var appels = new List<HashSet<string>>();
        traitement.EnregistrerAsync(8361, Arg.Any<SaisieTraitementEdi>(), Arg.Any<CancellationToken>()).Returns(x =>
        {
            var s = x.Arg<SaisieTraitementEdi>();
            appels.Add([.. s.AvertissementsAcceptes]);
            if (!s.AvertissementsAcceptes.Contains("date-passee"))
                throw new SaisieInvalideException([new ErreurSaisie("date-passee", "La date est passée.")]) { Forcable = true };
            return new ResultatTraitementEdi(1, 0, 0, "VA");
        });

        Changer(ecran.Find(".reponse-edi input[type=number]"), "20");
        Changer(ecran.Find(".reponse-edi input[type=date]"), "2026-12-01");
        Clic(ecran.FindAll("button").Single(b => b.TextContent.Contains("Valider")));
        ecran.WaitForAssertion(() => Assert.Contains("La date est passée.", Dialogues.Courante?.Message));
        Dialogues.Repondre(true);

        ecran.WaitForAssertion(() => Assert.Equal(2, appels.Count));
        Assert.Contains("date-passee", appels[1]);
    }

    [Fact]
    public void Prix_de_la_ligne_a_la_demande_different_du_prix_EDI()
    {
        var prep = Preparation();
        prep = prep with { Blocs = [prep.Blocs[0] with { PrixDifferent = true }] };
        var ecran = Reponse(prep);

        Assert.Contains("texte-anomalie", ecran.Find(".entete-bloc-edi span[title]").ClassName);
        Assert.Contains("« Prix incorrect » sera ajouté", ecran.Markup);
        Assert.Single(ecran.FindAll("button"), b => b.TextContent.Contains("Modifier le prix"));
    }

    // ---------- Éditions (lot 8) ----------

    [Fact]
    public void Edition_a_fabriquer_par_produit_avec_total()
    {
        var l = TableauBordEdiTests.Ligne(8361) with { Produit = 123, Quantite = 500, QuantiteRepondue = 200 };
        CriteresEditionEdi? lus = null;
        editions.LireAsync(Arg.Do<CriteresEditionEdi>(c => lus = c), Arg.Any<CancellationToken>()).Returns(new ResultatEditionEdi(TypeEditionEdi.AFabriquer,
            [new GroupeEditionEdi(123, [new LigneEditionEdi(l, "COL-1", "Remplacé", "Nouvelle maquette", "DIOR ORLEANS")], 300)], false));
        var ecran = Render<PageEditionsEdi>();
        Assert.Empty(ecran.FindAll("table"));   // rien chargé à l'ouverture

        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll("tr.ligne-total")));
        Assert.Equal(TypeEditionEdi.AFabriquer, lus!.Type);
        var ligne = Texte(ecran.Find("table.grille tbody tr"));
        Assert.Contains("4302458036-10", ligne);
        Assert.Equal("300", ecran.Find("table.grille tbody tr td:nth-child(7)").TextContent.Trim());   // à fabriquer = 500 − 200
        Assert.Contains("Remplacé", ligne);
        Assert.Contains("300", Texte(ecran.Find("tr.ligne-total")));
    }

    [Fact]
    public void Refus_affiche_sans_formulaire()
    {
        var ecran = Reponse(new TraitementAppelEdi(TableauBordEdiTests.Ligne(contrat: ""), ModeTraitementEdi.Reponse, "Commande ferme : …", [], []));

        Assert.Contains("Commande ferme", ecran.Markup);
        Assert.Empty(ecran.FindAll("input"));
    }

    [Fact]
    public void Resume_du_traitement()
    {
        Assert.Equal("1 appel créé, 2 modifiés · ligne EDI validée.", ReponseAppelEdi.Resume(new(1, 2, 0, "VA")));
        Assert.Equal("Ligne EDI enregistrée : En attente.", ReponseAppelEdi.Resume(new(0, 0, 0, "AT")));
    }
}
