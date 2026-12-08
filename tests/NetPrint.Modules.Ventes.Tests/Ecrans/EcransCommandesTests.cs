using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NetPrint.Web.Commun;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static NetPrint.Modules.Ventes.Tests.Ecrans.DonneesCommandes;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Écrans des commandes : liste (rien chargé à l'ouverture, client et représentant de la session, droits, filtres d'état, retour
// d'une commande modifiée) et fiche (actions selon l'état et les droits, confirmations, refus, suppression).
// Services simulés par NSubstitute : un appel non configuré rend une valeur vide.
public sealed class EcransCommandesTests : ContexteEcran
{
    private readonly IConsultationCommandes consultation = Substitute.For<IConsultationCommandes>();
    private readonly IUtilisateurCourant utilisateur = Substitute.For<IUtilisateurCourant>();
    private readonly IPreferencesGrilles preferences = Substitute.For<IPreferencesGrilles>();
    private readonly ISaisieLignesCommande lignes = Substitute.For<ISaisieLignesCommande>();
    private readonly ISaisieCommandes saisie = Substitute.For<ISaisieCommandes>();
    private readonly IActionsCommande actions = Substitute.For<IActionsCommande>();
    private readonly IEditionArc arc = Substitute.For<IEditionArc>();
    private readonly NetPrint.Modules.Production.Contrats.IDossiersFabrication dossiersFabrication =
        Substitute.For<NetPrint.Modules.Production.Contrats.IDossiersFabrication>();

    public EcransCommandesTests()
    {
        foreach (var (type, service) in new (Type, object)[]
                 {
                     (typeof(IConsultationCommandes), consultation), (typeof(IUtilisateurCourant), utilisateur),
                     (typeof(IPreferencesGrilles), preferences), (typeof(ISaisieLignesCommande), lignes), (typeof(ISaisieCommandes), saisie),
                     (typeof(IActionsCommande), actions), (typeof(IEditionArc), arc),
                     (typeof(NetPrint.Modules.Production.Contrats.IDossiersFabrication), dossiersFabrication),
                 })
            Services.AddSingleton(type, service);
        Services.AddScoped<EtatListeCommandes>();

        utilisateur.LireAsync().Returns(new UtilisateurConnecte("DLP", 8, "Essai", 411100));
        preferences.LireAsync(Arg.Any<string>()).Returns(_ => new PreferencesGrille());
        consultation.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteCommandes(null, DroitsCommandes.Tous));
        arc.LireEnvoisAsync(Arg.Any<CleCommande>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<EnvoiArcTrace>());
    }

    private EtatListeCommandes Etat => Services.GetRequiredService<EtatListeCommandes>();

    private static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private static IElement Entree<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("li").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private static bool Inactive(IElement entree) => entree.ClassList.Contains("inactif");

    // Barre d'outils de la fiche grisée en entier (fieldset désactivé) pendant une action
    private static bool BarreGrisee<T>(IRenderedComponent<T> ecran) where T : IComponent =>
        ecran.Find("fieldset.barre-outils").HasAttribute("disabled");

    private static IRenderedComponent<T> Charge<T>(IRenderedComponent<T> ecran) where T : IComponent
    {
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    private void Resultat(params CommandeListe[] commandes) =>
        consultation.RechercherAsync(Arg.Any<CriteresCommandes>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { await Task.Yield(); return new ResultatRechercheCommandes(commandes, false); });

    private IRenderedComponent<ListeCommandes> Rechercher(IRenderedComponent<ListeCommandes> ecran)
    {
        Soumettre(ecran.Find("form"));
        return Charge(ecran);
    }

    // ---------- Liste ----------

    [Fact]
    public void Liste_ne_cherche_rien_a_l_ouverture_et_reprend_le_client_de_la_session()
    {
        var ecran = Render<ListeCommandes>();

        consultation.DidNotReceive().RechercherAsync(Arg.Any<CriteresCommandes>(), Arg.Any<CancellationToken>());
        Assert.Contains("Saisissez au moins un critère", ecran.Find(".compteur").TextContent);
        Assert.Equal(411100, Etat.Criteres.CompteGeneral);
        Assert.Null(Etat.Criteres.CompteClient);
    }

    [Fact]
    public void Representant_impose_est_fixe_et_non_modifiable()
    {
        consultation.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteCommandes(12, DroitsCommandes.Tous));
        var ecran = Render<ListeCommandes>();

        Assert.Equal(12, Etat.Criteres.Representant);
        var zone = ecran.FindAll("input").Single(i => i.GetAttribute("title") == "Vous ne voyez que vos commandes");
        Assert.True(zone.HasAttribute("disabled"));
    }

    [Fact]
    public void Sans_droit_de_creation_ni_d_edition_les_boutons_sont_grises()
    {
        consultation.LireContexteAsync(Arg.Any<CancellationToken>())
            .Returns(new ContexteCommandes(null, new DroitsCommandes(Creer: false, Modifier: true, Supprimer: true, Editer: false, Solder: true)));
        Resultat(Commande(1));
        var ecran = Rechercher(Render<ListeCommandes>());

        Assert.True(Bouton(ecran, "Nouvelle commande").HasAttribute("disabled"));
        var envoi = Bouton(ecran, "Envoyer les ARC");
        Assert.True(envoi.HasAttribute("disabled"));
        Assert.Equal("Vous n'êtes pas autorisé à éditer les commandes", envoi.GetAttribute("title"));
    }

    // Remarque de David (13/11) : comme EnvoiARC, l'envoi des ARC se fait sans recherche préalable : client et période
    [Fact]
    public void Envoi_des_arc_par_client_et_periode_sans_recherche_prealable()
    {
        var criteres = new List<CriteresCommandes>();
        consultation.RechercherAsync(Arg.Do<CriteresCommandes>(c => criteres.Add(c.Copier())), Arg.Any<CancellationToken>())
            .Returns(new ResultatRechercheCommandes([Commande(1), Commande(2)], false));
        var ecran = Charge(Render<ListeCommandes>());

        Clic(Bouton(ecran, "Envoyer les ARC"));
        var choix = ecran.Find("form.choix-envoi-arc");
        Assert.Empty(choix.QuerySelectorAll("input[type=radio]"));     // rien d'affiché : client et période seulement
        Changer(choix.QuerySelectorAll("input[type=number]")[1], "376");
        Soumettre(ecran.Find("form.choix-envoi-arc"));

        // La fenêtre de l'ARC s'ouvre avec les commandes trouvées (elle lit leurs options d'envoi)
        ecran.WaitForAssertion(() => arc.Received(1).LireOptionsAsync(Arg.Is<IReadOnlyList<CleCommande>>(l => l.Count == 2)));
        var c = Assert.Single(criteres);
        Assert.Equal((411100, 376, true), (c.CompteGeneral, c.CompteClient, c.AvecSoldees));
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), c.DateAu);
        Assert.Empty(ecran.FindAll("form.choix-envoi-arc"));
    }

    [Fact]
    public void Envoi_des_arc_client_obligatoire()
    {
        var ecran = Charge(Render<ListeCommandes>());
        Etat.Criteres.CompteGeneral = null;

        Clic(Bouton(ecran, "Envoyer les ARC"));
        Soumettre(ecran.Find("form.choix-envoi-arc"));

        Assert.Equal("⚠ Le client doit être renseigné.", ecran.Find("form.choix-envoi-arc p.erreur").TextContent.Trim());
        consultation.DidNotReceive().RechercherAsync(Arg.Any<CriteresCommandes>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Recherche_affiche_compteurs_et_pastilles_d_etat()
    {
        Resultat(Commande(1), Commande(2, lignes: 2), Commande(3, EtatCommande.Livree));
        var ecran = Rechercher(Render<ListeCommandes>());

        Assert.Contains("3 commandes · 4 lignes · valeur 480,00", Texte(ecran.Find(".compteur")));
        var pastilles = ecran.FindAll(".pastille-etat").Select(Texte);
        Assert.Equal(["Toutes 3", "En cours 2", "Livrée 1"], pastilles);

        Clic(ecran.FindAll(".pastille-etat").Single(p => p.TextContent.Contains("Livrée")));

        Assert.Contains("1 commande · 1 ligne", Texte(ecran.Find(".compteur")));
    }

    [Fact]
    public void Une_seule_commande_trouvee_est_depliee()
    {
        Resultat(Commande(1, lignes: 2));
        Rechercher(Render<ListeCommandes>());

        Assert.Contains(new CleCommande(1, "1"), Etat.Depliees);
    }

    [Fact]
    public void Recherche_refusee_affiche_la_regle()
    {
        consultation.RechercherAsync(Arg.Any<CriteresCommandes>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Saisissez au moins un critère principal."));
        var ecran = Render<ListeCommandes>();

        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal("Saisissez au moins un critère principal.", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Ouvrir_la_commande_demande_une_selection()
    {
        Resultat(Commande(1), Commande(2));
        var ecran = Rechercher(Render<ListeCommandes>());
        Assert.True(Bouton(ecran, "Ouvrir la commande").HasAttribute("disabled"));

        Etat.Selection = new CleCommande(2, "1");
        ecran.Render();
        Clic(Bouton(ecran, "Ouvrir la commande"));

        Assert.Equal("ventes/commandes/2/1", Adresse);
    }

    [Fact]
    public void Lien_vers_les_commandes_d_un_client_lance_la_recherche()
    {
        Resultat(Commande(1));
        Services.GetRequiredService<NavigationManager>().NavigateTo("ventes/commandes?gen=411100&cli=376");

        var ecran = Charge(Render<ListeCommandes>());

        consultation.Received(1).RechercherAsync(Arg.Is<CriteresCommandes>(c => c.CompteGeneral == 411100 && c.CompteClient == 376),
            Arg.Any<CancellationToken>());
        Assert.Equal("ventes/commandes", Adresse);
        Assert.Contains("1 commande", Texte(ecran.Find(".compteur")));
    }

    [Fact]
    public void Retour_d_une_commande_modifiee_relit_la_meme_recherche()
    {
        Resultat(Commande(1), Commande(2));
        Etat.Criteres.ReferenceCommandeClient = "REF";
        Etat.Resultat = new ResultatRechercheCommandes([Commande(1)], false);
        Etat.APerimer = true;

        var ecran = Charge(Render<ListeCommandes>());

        consultation.Received(1).RechercherAsync(Arg.Is<CriteresCommandes>(c => c.ReferenceCommandeClient == "REF"), Arg.Any<CancellationToken>());
        Assert.False(Etat.APerimer);
        Assert.Contains("2 commandes", Texte(ecran.Find(".compteur")));
    }

    [Fact]
    public void Effacer_garde_le_compte_general_et_le_representant_impose()
    {
        consultation.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteCommandes(12, DroitsCommandes.Tous));
        Resultat(Commande(1));
        var ecran = Rechercher(Render<ListeCommandes>());
        Etat.Criteres.ReferenceCommandeClient = "REF";

        Clic(Bouton(ecran, "Effacer"));

        Assert.Equal((411100, 12, (string?)null), (Etat.Criteres.CompteGeneral, Etat.Criteres.Representant, Etat.Criteres.ReferenceCommandeClient));
        Assert.Null(Etat.Resultat);
    }

    // ---------- Fiche ----------

    private IRenderedComponent<PageCommande> Ouvrir(FicheCommande? fiche)
    {
        consultation.LireAsync(Cle, Arg.Any<CancellationToken>()).Returns(async _ => { await Task.Yield(); return fiche; });
        return Charge(Render<PageCommande>(p => p.Add(x => x.Numero, Cle.Numero).Add(x => x.Cle, Cle.Cle)));
    }

    private IRenderedComponent<PageCommande> MenuPlus(IRenderedComponent<PageCommande> ecran)
    {
        Clic(Bouton(ecran, "Plus"));
        return ecran;
    }

    [Fact]
    public void Commande_inconnue_le_dit_et_grise_les_actions()
    {
        var ecran = Ouvrir(null);

        Assert.Contains("La commande 68916/9 n'existe pas ou ne vous est pas accessible.", ecran.Markup);
        foreach (var b in new[] { "Modifier l'en-tête", "Ajouter une ligne", "Lancement", "Plus", "🖨 ARC" })
            Assert.True(Bouton(ecran, b).HasAttribute("disabled"), b);
    }

    [Fact]
    public void Lecture_impossible_notifie_l_erreur()
    {
        consultation.LireAsync(Cle, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("SQL0913"));
        var ecran = Charge(Render<PageCommande>(p => p.Add(x => x.Numero, Cle.Numero).Add(x => x.Cle, Cle.Cle)));

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("SQL0913"));
        Assert.Contains("n'existe pas ou ne vous est pas accessible", ecran.Markup);
    }

    [Fact]
    public void Commande_en_cours_modifiable()
    {
        var ecran = Ouvrir(Fiche(lignes: [Ligne(1), Ligne(2, soldee: true)]));

        Assert.False(Bouton(ecran, "Modifier l'en-tête").HasAttribute("disabled"));
        Assert.False(Bouton(ecran, "Ajouter une ligne").HasAttribute("disabled"));
        var actionsLignes = ecran.FindAll("tbody tr").Select(tr => tr.QuerySelectorAll(".col-actions button").Select(b => b.GetAttribute("title")).ToList()).ToList();
        Assert.Equal(["Modifier la ligne", "Solder la ligne", "Dupliquer la ligne (option 3 de NEG520)", "Supprimer la ligne"], actionsLignes[0]);
        Assert.Equal(["Dupliquer la ligne (option 3 de NEG520)", "Supprimer la ligne", "Réactiver la ligne"], actionsLignes[1]);
        Clic(Bouton(ecran, "Modifier l'en-tête"));
        Assert.Equal("ventes/commandes/68916/9/entete", Adresse);
    }

    [Theory]
    [InlineData("soldee", "Commande soldée")]
    [InlineData("soustraitee", "Commande sous-traitée : modification impossible")]
    [InlineData("droit", "Vous n'êtes pas autorisé à modifier les commandes")]
    public void Commande_non_modifiable_dit_pourquoi(string cas, string raison)
    {
        var ecran = Ouvrir(Fiche(cas == "soldee" ? EtatCommande.Soldee : EtatCommande.EnCours, nonModifiable: cas == "soustraitee",
            droits: cas == "droit" ? DroitsCommandes.Tous with { Modifier = false } : null, Ligne(1)));

        foreach (var b in new[] { "Modifier l'en-tête", "Ajouter une ligne" })
        {
            Assert.True(Bouton(ecran, b).HasAttribute("disabled"), b);
            Assert.Equal(raison, Bouton(ecran, b).GetAttribute("title"));
        }
        Assert.Empty(ecran.FindAll(".col-actions button[title='Modifier la ligne']"));
        MenuPlus(ecran);
        Assert.True(Inactive(Entree(ecran, "Reporter des dates")));
        Assert.Equal(raison, Entree(ecran, "Changer le client").GetAttribute("title"));
    }

    [Fact]
    public void Menu_propose_solder_ou_reactiver_selon_l_etat()
    {
        var ecran = MenuPlus(Ouvrir(Fiche(lignes: Ligne(1))));
        Assert.False(Inactive(Entree(ecran, "Solder la commande")));
        Assert.Empty(ecran.FindAll("li").Where(l => l.TextContent.Contains("Réactiver la commande")));

        var soldee = MenuPlus(Ouvrir(Fiche(EtatCommande.Soldee, lignes: Ligne(1, soldee: true))));
        Assert.False(Inactive(Entree(soldee, "Réactiver la commande")));
    }

    // Solder et réactiver suivent le droit « commandes.solder », plus celui de créer
    [Fact]
    public void Solder_et_reactiver_suivent_le_droit_solder()
    {
        var sansSolder = MenuPlus(Ouvrir(Fiche(droits: DroitsCommandes.Tous with { Solder = false }, lignes: Ligne(1))));
        Assert.True(Inactive(Entree(sansSolder, "Solder la commande")));
        Assert.False(Inactive(Entree(sansSolder, "Copier la commande")));

        var soldee = MenuPlus(Ouvrir(Fiche(EtatCommande.Soldee, droits: DroitsCommandes.Tous with { Solder = false },
            lignes: Ligne(1, soldee: true))));
        Assert.True(Inactive(Entree(soldee, "Réactiver la commande")));

        var sansCreer = MenuPlus(Ouvrir(Fiche(droits: DroitsCommandes.Tous with { Creer = false }, lignes: Ligne(1))));
        Assert.False(Inactive(Entree(sansCreer, "Solder la commande")));
        Assert.True(Inactive(Entree(sansCreer, "Copier la commande")));
    }

    [Fact]
    public void Sans_droit_de_suppression_ni_d_edition()
    {
        var ecran = MenuPlus(Ouvrir(Fiche(droits: DroitsCommandes.Tous with { Supprimer = false, Editer = false }, lignes: Ligne(1))));

        Assert.True(Inactive(Entree(ecran, "Supprimer la commande")));
        Assert.True(Bouton(ecran, "🖨 ARC").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Suppression_confirmee_retire_la_commande_de_la_liste_et_y_revient()
    {
        Etat.Resultat = new ResultatRechercheCommandes([Commande(1) with { Cle = Cle }, Commande(2)], false);
        var ecran = MenuPlus(Ouvrir(Fiche(lignes: Ligne(1))));

        Clic(Entree(ecran, "Supprimer la commande"));
        Assert.Equal("Supprimer définitivement la commande 68916/9 et ses lignes ?", Dialogues.Courante?.Message);
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes", Adresse));
        await actions.Received(1).SupprimerAsync(Cle, Arg.Any<CancellationToken>());
        Assert.Equal([new CleCommande(2, "1")], Etat.Resultat!.Commandes.Select(c => c.Cle));
        Assert.Contains(Notifications.Liste, n => n.Message == "Commande 68916/9 supprimée.");
    }

    [Fact]
    public async Task Suppression_annulee_ne_fait_rien()
    {
        var ecran = MenuPlus(Ouvrir(Fiche(lignes: Ligne(1))));

        Clic(Entree(ecran, "Supprimer la commande"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(false));

        await actions.DidNotReceive().SupprimerAsync(Arg.Any<CleCommande>(), Arg.Any<CancellationToken>());
        Assert.Equal("", Adresse);
    }

    [Fact]
    public async Task Solde_de_la_commande_relit_la_fiche()
    {
        var ecran = MenuPlus(Ouvrir(Fiche(lignes: Ligne(1))));
        consultation.LireAsync(Cle, Arg.Any<CancellationToken>()).Returns(Fiche(EtatCommande.Soldee, lignes: Ligne(1, soldee: true)));

        Clic(Entree(ecran, "Solder la commande"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Contains("Soldée le 05/11/2026", ecran.Find(".entete-commande").TextContent));
        await actions.Received(1).SolderAsync(Cle, Arg.Any<CancellationToken>());
        Assert.True(Etat.APerimer, "la liste conservée doit être relue au retour");
    }

    // Un refus de droit (AccesRefuseException, IDroits) s'affiche dans l'écran, comme une règle métier
    [Fact]
    public async Task Solde_de_la_commande_refuse_par_les_droits_affiche_le_message()
    {
        actions.SolderAsync(Cle, Arg.Any<CancellationToken>())
            .ThrowsAsync(new AccesRefuseException("Vous n'êtes pas autorisé à faire cette opération sur les commandes."));
        var ecran = MenuPlus(Ouvrir(Fiche(lignes: Ligne(1))));

        Clic(Entree(ecran, "Solder la commande"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() =>
            Assert.Equal("Vous n'êtes pas autorisé à faire cette opération sur les commandes.", Dialogues.Courante?.Message));
        Assert.DoesNotContain(Notifications.Liste, n => n.Genre == "succes");
    }

    [Fact]
    public async Task Actions_grisees_pendant_le_solde_de_la_commande()
    {
        var retenue = new TaskCompletionSource();
        actions.SolderAsync(Cle, Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var ecran = MenuPlus(Ouvrir(Fiche(lignes: Ligne(1))));

        Clic(Entree(ecran, "Solder la commande"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.True(BarreGrisee(ecran)));
        Assert.All(ecran.FindAll(".col-actions button"), b => Assert.True(b.HasAttribute("disabled"), b.GetAttribute("title")));
        retenue.SetResult();
        ecran.WaitForAssertion(() => Assert.False(BarreGrisee(ecran)));
    }

    [Fact]
    public async Task Actions_grisees_pendant_la_suppression_d_une_ligne()
    {
        var retenue = new TaskCompletionSource();
        lignes.SupprimerAsync(Cle, 1, Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var ecran = Ouvrir(Fiche(lignes: [Ligne(1), Ligne(2)]));

        Clic(ecran.Find(".col-actions button[title='Supprimer la ligne']"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.All(ecran.FindAll(".col-actions button"), b => Assert.True(b.HasAttribute("disabled"), b.GetAttribute("title"))));
        Assert.True(BarreGrisee(ecran));
        // Double-clic sur une ligne pendant la suppression : la fenêtre de la ligne ne s'ouvre pas
        DoubleClic(ecran.Find("tbody tr"));
        await saisie.DidNotReceive().LireContexteAsync(Arg.Any<CancellationToken>());
        retenue.SetResult();
        ecran.WaitForAssertion(() => Assert.False(BarreGrisee(ecran)));
        Assert.Contains(Notifications.Liste, n => n.Message == "Ligne 1 supprimée.");
    }

    [Fact]
    public async Task Solde_d_une_ligne_refuse_affiche_la_raison()
    {
        lignes.SolderAsync(Cle, 1, Arg.Any<CancellationToken>()).ThrowsAsync(new RegleMetierException("La ligne 1 a un BL non facturé."));
        var ecran = Ouvrir(Fiche(lignes: Ligne(1)));

        Clic(ecran.Find(".col-actions button[title='Solder la ligne']"));
        Assert.Equal("Solder la ligne 1 (402172, Étiquette 1) ?", Dialogues.Courante?.Message);
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("La ligne 1 a un BL non facturé.", Dialogues.Courante?.Message));
        Assert.DoesNotContain(Notifications.Liste, n => n.Genre == "succes");
    }

    [Fact]
    public void Onglets_comptent_les_elements()
    {
        var ecran = Ouvrir(Fiche(lignes: [Ligne(1), Ligne(2)]));

        var onglets = ecran.FindAll(".onglets button").Select(Texte);
        Assert.Equal(["Lignes 2", "Livraisons 0", "Factures 0", "Journal des lignes 0", "Envois ARC 0", "Événements", "Historique 0"], onglets);
        Assert.Contains("240,00", Texte(ecran.Find("tr.ligne-total")));
    }
}
