using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static NetPrint.Modules.Ventes.Tests.Ecrans.DonneesCommandes;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Saisie de l'en-tête d'une commande (EditionEntete, DOS505) : droits à l'ouverture, étape 1 (client de la session, enseigne
// unique, qualité client à confirmer, erreurs sous les zones), étape 2 (création, modification, erreurs, valeurs du mode « à livrer »).
public sealed class EcranEnteteCommandeTests : ContexteEcran
{
    private readonly ISaisieCommandes saisie = Substitute.For<ISaisieCommandes>();
    private readonly IUtilisateurCourant utilisateur = Substitute.For<IUtilisateurCourant>();
    private readonly ICopieCommande copie = Substitute.For<ICopieCommande>();

    public EcranEnteteCommandeTests()
    {
        Services.AddSingleton(saisie);
        Services.AddSingleton(utilisateur);
        Services.AddSingleton(copie);
        Services.AddScoped<EtatListeCommandes>();
        utilisateur.LireAsync().Returns(new UtilisateurConnecte("DLP", 8, "Essai", 411100));
        Contexte();
    }

    private void Contexte(DroitsCommandes? droits = null, params CodeLibelle[] enseignes) => Contexte(droits, false, enseignes);

    private void Contexte(DroitsCommandes? droits, bool forcerEncours, params CodeLibelle[] enseignes) =>
        saisie.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteSaisieCommande(enseignes.Length > 0, false, enseignes,
            [new CodeLibelle("CH", "Chèque")], [new CodeLibelle("V01", "Vente")], [new CodeLibelle("M", "Mille")], droits ?? DroitsCommandes.Tous)
            { PeutForcerEncours = forcerEncours });

    private static EnteteSaisie Entete(bool avecLignes = false, bool soldee = false, bool bloquee = false) => new()
    {
        CompteGeneral = 411100, CompteClient = 376, NomClient = "CLARINS", DateDossier = new DateOnly(2026, 11, 2),
        TypeCommande = TypesCommande.Negoce, Designation1 = "Étiquettes", ModeReglement = "CH", AvecLignes = avecLignes, Soldee = soldee,
        Bloquee = bloquee,
    };

    private EtatListeCommandes Etat => Services.GetRequiredService<EtatListeCommandes>();

    private IRenderedComponent<EditionEntete> Creation()
    {
        var ecran = Render<EditionEntete>();
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    private IRenderedComponent<EditionEntete> Modification(EnteteSaisie? entete)
    {
        saisie.LireAsync(Cle, Arg.Any<CancellationToken>()).Returns(entete);
        return Render<EditionEntete>(p => p.Add(x => x.Numero, Cle.Numero).Add(x => x.Cle, Cle.Cle));
    }

    private static AngleSharp.Dom.IElement Bouton(IRenderedComponent<EditionEntete> ecran, string texte) =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private IRenderedComponent<EditionEntete> Continuer(IRenderedComponent<EditionEntete> ecran)
    {
        Soumettre(ecran.Find("form.etape-client"));
        return ecran;
    }

    // ---------- Ouverture ----------

    [Fact]
    public async Task Creation_refusee_sans_le_droit()
    {
        Contexte(DroitsCommandes.Tous with { Creer = false });
        var ecran = Render<EditionEntete>();

        ecran.WaitForAssertion(() => Assert.Equal("Vous n'êtes pas autorisé à créer des commandes.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        ecran.WaitForAssertion(() => Assert.Contains("Saisie indisponible.", ecran.Markup));
    }

    [Fact]
    public void Creation_reprend_le_client_de_la_session_et_l_enseigne_unique()
    {
        utilisateur.LireAsync().Returns(new UtilisateurConnecte("DLP", 8, "Essai", 411100, 376));
        Contexte(null, new CodeLibelle("E", "Enseigne unique"));
        var ecran = Continuer(Creation());

        saisie.Received(1).PreparerAsync(Arg.Is<DebutCommande>(d => d.CompteGeneral == 411100 && d.CompteClient == 376 && d.Enseigne == "E"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, false, "Option impossible, dossier soldé.")]
    [InlineData(false, true, "Commande sous-traitée. Modification impossible.")]
    public async Task Modification_refusee_ramene_a_la_commande(bool soldee, bool bloquee, string message)
    {
        var ecran = Modification(Entete(soldee: soldee, bloquee: bloquee));

        ecran.WaitForAssertion(() => Assert.Equal(message, Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/68916/9", Adresse));
    }

    [Fact]
    public async Task Modification_refusee_sans_le_droit()
    {
        Contexte(DroitsCommandes.Tous with { Modifier = false });
        var ecran = Modification(Entete());

        ecran.WaitForAssertion(() => Assert.Equal("Vous n'êtes pas autorisé à modifier les commandes.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/68916/9", Adresse));
    }

    [Fact]
    public void Commande_inconnue_le_dit()
    {
        var ecran = Modification(null);

        ecran.WaitForAssertion(() => Assert.Contains("La commande 68916/9 n'existe pas ou ne vous est pas accessible.", ecran.Markup));
        Assert.Empty(ecran.FindAll("button.bouton-principal"));
    }

    // ---------- Étape 1 ----------

    [Fact]
    public void Client_refuse_affiche_l_erreur_sous_la_zone()
    {
        saisie.PreparerAsync(Arg.Any<DebutCommande>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new(nameof(DebutCommande.CompteClient), "Client inexistant.")]));
        var ecran = Continuer(Creation());

        ecran.WaitForAssertion(() => Assert.Equal("Client inexistant.", ecran.Find(".en-erreur .message-erreur").TextContent));
        Assert.False(Bouton(ecran, "Continuer →").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Client_sous_surveillance_confirme_puis_continue()
    {
        saisie.PreparerAsync(Arg.Is<DebutCommande>(d => !d.ForcerQualite), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new(nameof(DebutCommande.CompteClient), "Client en qualité 5.")]) { Forcable = true });
        saisie.PreparerAsync(Arg.Is<DebutCommande>(d => d.ForcerQualite), Arg.Any<CancellationToken>()).Returns(Entete());
        var ecran = Continuer(Creation());

        ecran.WaitForAssertion(() => Assert.Equal("Client sous surveillance", Dialogues.Courante?.Titre));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Contains("Créer la commande", ecran.Markup));
        Assert.Contains("CLARINS", ecran.Find(".entete-commande").TextContent);
    }

    [Fact]
    public async Task Client_sous_surveillance_refuse_reste_a_l_etape_1()
    {
        saisie.PreparerAsync(Arg.Any<DebutCommande>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new(nameof(DebutCommande.CompteClient), "Client en qualité 5.")]) { Forcable = true });
        var ecran = Continuer(Creation());

        ecran.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await ecran.InvokeAsync(() => Dialogues.Repondre(false));

        await saisie.Received(1).PreparerAsync(Arg.Any<DebutCommande>(), Arg.Any<CancellationToken>());
        ecran.WaitForAssertion(() => Assert.False(Bouton(ecran, "Continuer →").HasAttribute("disabled")));
    }

    // ---------- Étape 2 ----------

    private IRenderedComponent<EditionEntete> Etape2(EnteteSaisie? entete = null)
    {
        saisie.PreparerAsync(Arg.Any<DebutCommande>(), Arg.Any<CancellationToken>()).Returns(entete ?? Entete());
        var ecran = Continuer(Creation());
        ecran.WaitForAssertion(() => Bouton(ecran, "Créer la commande"));
        return ecran;
    }

    [Fact]
    public void Creation_ouvre_la_nouvelle_commande()
    {
        saisie.CreerAsync(Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>()).Returns(new CleCommande(70001, "3"));
        var ecran = Etape2();

        Clic(Bouton(ecran, "Créer la commande"));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/70001/3", Adresse));
        Assert.True(Etat.APerimer);
        Assert.Contains(Notifications.Liste, n => n.Message == "Commande 70001/3 créée.");
    }

    // ---------- Encours dépassé : forçage par Ctrl + Maj + E (bouton caché cliqué par saisie.js) ----------
    private void EncoursDepasse() =>
        saisie.PreparerAsync(Arg.Is<DebutCommande>(d => !d.ForcerEncours), Arg.Any<CancellationToken>()).ThrowsAsync(
            new SaisieInvalideException([new(nameof(DebutCommande.CompteClient), "Cette commande fait dépasser l'en-cours du client.")])
                { EncoursDepasse = true });

    [Fact]
    public async Task Encours_force_avec_le_droit_apres_confirmation()
    {
        Contexte(null, true);
        EncoursDepasse();
        saisie.PreparerAsync(Arg.Is<DebutCommande>(d => d.ForcerEncours), Arg.Any<CancellationToken>()).Returns(Entete());
        var ecran = Continuer(Creation());

        ecran.WaitForAssertion(() => Assert.Contains("Ctrl + Maj + E", ecran.Markup));
        Clic(ecran.Find(".bouton-forcer-encours"));
        ecran.WaitForAssertion(() => Assert.Equal("Forcer l'encours", Dialogues.Courante?.Titre));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Contains("Créer la commande", ecran.Markup));
        await saisie.Received().PreparerAsync(Arg.Is<DebutCommande>(d => d.ForcerEncours), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Encours_sans_le_droit_pas_de_forcage()
    {
        EncoursDepasse();
        var ecran = Continuer(Creation());

        ecran.WaitForAssertion(() => Assert.Contains("fait dépasser l'en-cours", ecran.Markup));
        Assert.Empty(ecran.FindAll(".bouton-forcer-encours"));
        Assert.DoesNotContain("Ctrl + Maj + E", ecran.Markup);
    }

    // ---------- Copie (option 3 de DOS500S) ----------

    private IRenderedComponent<EditionEntete> Copie(int lignes = 3, int appels = 1)
    {
        var e = Entete();
        e.DateLivraison = new DateOnly(2026, 12, 4);
        copie.PreparerAsync(Cle, false, Arg.Any<CancellationToken>()).Returns(new PreparationCopie(Cle, e, lignes, appels));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("copie", "68916-9"));
        var ecran = Render<EditionEntete>();
        ecran.WaitForAssertion(() => Assert.Contains("Créer la copie", ecran.Markup));
        return ecran;
    }

    [Fact]
    public void Copie_ouvre_l_en_tete_propose_avec_le_choix_des_lignes()
    {
        var ecran = Copie();

        Assert.Contains("Copie de la commande 68916/9", ecran.Find(".entete-commande").TextContent);
        Assert.Empty(ecran.FindAll("form.etape-client"));
        var carte = ecran.Find(".copie-lignes");
        Assert.Contains("Copier aussi les 3 lignes", carte.TextContent);
        Assert.Contains("Les appels de livraison (1) ne sont pas copiés", carte.TextContent);
        Assert.Equal("2026-12-04", carte.QuerySelector("input[type=date]")!.GetAttribute("value"));
    }

    [Fact]
    public void Copie_preparee_aussi_avec_une_enseigne_unique()
    {
        Contexte(null, new CodeLibelle("E", "Enseigne unique"));
        var ecran = Copie();
        Assert.Single(ecran.FindAll(".copie-lignes"));
    }

    [Fact]
    public async Task Copie_avertissement_d_une_ligne_accepte_puis_copie_relancee()
    {
        copie.CopierAsync(Arg.Is<DemandeCopie>(d => d.AvertissementsAcceptes.Count == 0), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new("2:stock", "Ligne 2 (349473) : stock insuffisant.")]) { Forcable = true });
        copie.CopierAsync(Arg.Is<DemandeCopie>(d => d.AvertissementsAcceptes.Contains("2:stock")), Arg.Any<CancellationToken>())
            .Returns(new ResultatCopie(new CleCommande(70002, "1"), 3, []));
        var ecran = Copie();

        Clic(Bouton(ecran, "Créer la copie"));
        ecran.WaitForAssertion(() => Assert.Equal("Avertissements des lignes", Dialogues.Courante?.Titre));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/70002/1", Adresse));
        await copie.Received().CopierAsync(Arg.Is<DemandeCopie>(d => d.Source == Cle && d.AvecLignes && d.DateLivraisonLignes == new DateOnly(2026, 12, 4)),
            Arg.Any<CancellationToken>());
        Assert.Contains(Notifications.Liste, n => n.Message == "Commande 70002/1 créée, copie de 68916/9, avec 3 lignes.");
    }

    [Fact]
    public void Copie_sans_les_lignes_si_la_case_est_decochee()
    {
        copie.CopierAsync(Arg.Any<DemandeCopie>(), Arg.Any<CancellationToken>()).Returns(new ResultatCopie(new CleCommande(70003, "1"), 0, []));
        var ecran = Copie();

        ecran.Find(".copie-lignes input[type=checkbox]").Change(false);
        Clic(Bouton(ecran, "Créer la copie"));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/70003/1", Adresse));
        copie.Received(1).CopierAsync(Arg.Is<DemandeCopie>(d => !d.AvecLignes), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Erreurs_de_l_en_tete_sous_leurs_zones()
    {
        saisie.CreerAsync(Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>()).ThrowsAsync(new SaisieInvalideException(
            [new(nameof(EnteteSaisie.Designation1), "Désignation obligatoire."), new(nameof(EnteteSaisie.Fabricant), "Fabricant inexistant.")]));
        var ecran = Etape2();

        Clic(Bouton(ecran, "Créer la commande"));

        ecran.WaitForAssertion(() => Assert.Equal("2 zones à corriger.", ecran.Find(".erreur-saisie").TextContent));
        Assert.Equal(["Désignation obligatoire.", "Fabricant inexistant."], ecran.FindAll(".message-erreur").Select(m => m.TextContent));
        Assert.Null(Dialogues.Courante);
        Assert.Equal("", Adresse);
    }

    [Fact]
    public void Client_refuse_a_l_enregistrement_le_dit_aussi_dans_un_message()
    {
        // Zone de l'étape 1, absente de l'étape 2 : sans le message, l'erreur ne serait visible nulle part
        saisie.CreerAsync(Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new(nameof(DebutCommande.CompteClient), "Client clôturé.")]));
        var ecran = Etape2();

        Clic(Bouton(ecran, "Créer la commande"));

        ecran.WaitForAssertion(() => Assert.Equal("Client clôturé.", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Facturation_figee_quand_la_commande_a_des_lignes()
    {
        var ecran = Modification(Entete(avecLignes: true));

        ecran.WaitForAssertion(() => Assert.True(ecran.Find("select[title='Figée : la commande a des lignes']").HasAttribute("disabled")));
    }

    [Fact]
    public void Modification_enregistree_revient_a_la_commande()
    {
        var ecran = Modification(Entete());
        ecran.WaitForAssertion(() => Bouton(ecran, "Enregistrer"));

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/68916/9", Adresse));
        saisie.Received(1).ModifierAsync(Cle, Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>());
        Assert.True(Etat.APerimer);
    }

    [Fact]
    public void Passage_a_livrer_remet_les_valeurs_par_defaut()
    {
        var entete = Entete();
        (entete.EnlevementOuLivraison, entete.Port, entete.NbLieux, entete.AdresseFacturation) = ("E", "", null, "");
        var ecran = Etape2(entete);

        Clic(Bouton(ecran, "À livrer"));

        Assert.Equal(("A", "F", (int?)1, "F"), (entete.EnlevementOuLivraison, entete.Port, entete.NbLieux, entete.AdresseFacturation));
    }

    [Fact]
    public void Bouton_grise_pendant_la_creation()
    {
        var retenue = new TaskCompletionSource<CleCommande>();
        saisie.CreerAsync(Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var ecran = Etape2();

        Clic(Bouton(ecran, "Créer la commande"));

        Assert.True(Bouton(ecran, "Créer la commande").HasAttribute("disabled"));
        retenue.SetResult(new CleCommande(70001, "3"));
        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/70001/3", Adresse));
    }

    // Double clic : le second clic part du navigateur avant que le bouton soit grisé ; il ne doit pas créer une seconde commande
    [Fact]
    public async Task Double_clic_ne_cree_qu_une_commande()
    {
        var retenue = new TaskCompletionSource<CleCommande>();
        saisie.CreerAsync(Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var ecran = Etape2();
        var bouton = Bouton(ecran, "Créer la commande");

        var premier = bouton.ClickAsync(new());
        var second = bouton.ClickAsync(new());
        retenue.SetResult(new CleCommande(70001, "3"));
        await Task.WhenAll(premier, second);

        await saisie.Received(1).CreerAsync(Arg.Any<EnteteSaisie>(), Arg.Any<CancellationToken>());
    }
}
