using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Dossiers de fabrication (lot P1) : liste (rien chargé à l'ouverture, recherche, représentant imposé, accès direct par n°,
// lien vers la fiche, OF à ouvrir) et fiche (en-tête, dossier introuvable, choix entre plusieurs dossiers du même n°,
// modification de l'en-tête, chapitres lus à l'ouverture de leur onglet) ; copie et renouvellement depuis la fiche (lot P2d).
public sealed class EcransDossiersTests : ContexteEcran
{
    private readonly IConsultationDossiers consultation = Substitute.For<IConsultationDossiers>();
    private readonly ICopieDossier copie = Substitute.For<ICopieDossier>();
    private readonly ICreationDepuisDevis creation = Substitute.For<ICreationDepuisDevis>();
    private readonly ICreationDossierVierge vierge = Substitute.For<ICreationDossierVierge>();
    // Écrans des chapitres montrés dans les onglets de la fiche (revue d'ergonomie du 16/11)
    private readonly ISaisieEnteteDossier saisieEntete = Substitute.For<ISaisieEnteteDossier>();
    private readonly IArticlesAFabriquer articles = Substitute.For<IArticlesAFabriquer>();
    private readonly IVerrouDossier verrous = Substitute.For<IVerrouDossier>();
    private readonly IRechargementDevis rechargement = Substitute.For<IRechargementDevis>();

    public EcransDossiersTests()
    {
        Services.AddSingleton(consultation);
        Services.AddSingleton(copie);
        Services.AddSingleton(creation);
        Services.AddSingleton(vierge);
        Services.AddSingleton(saisieEntete);
        Services.AddSingleton(articles);
        Services.AddSingleton(verrous);
        Services.AddSingleton(rechargement);
        // Verrou PRTLCK du dossier : pris par défaut
        verrous.PrendreAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => new VerrouPris(8, (int)c[0], (string)c[1], "NP11", null, new object()));
        Services.AddScoped<EtatListeDossiers>();
        Services.AddSingleton<MemoireListesDossiers>();
        var session = Substitute.For<NetPrint.Socle.Session.IUtilisateurCourant>();
        session.LireAsync().Returns(new NetPrint.Socle.Session.UtilisateurConnecte("NP11", 11, "SMIC", 411000));
        Services.AddSingleton(session);
        consultation.RepresentantImposeAsync(Arg.Any<CancellationToken>()).Returns((int?)null);
    }

    private EtatListeDossiers Etat => Services.GetRequiredService<EtatListeDossiers>();

    private static DossierResume Resume(int numero = 96334, string cle = "A", TypeDossier type = TypeDossier.Of, bool solde = false) =>
        new(numero, cle, type, 411100, 376, "CLARINS", "PO-4521", "Étiquettes 50 x 30", 12_000, 11_500.5m, new DateOnly(2026, 11, 2),
            new DateOnly(2026, 12, 1), solde ? new DateOnly(2026, 12, 10) : null, solde, "IMP", 12, "DUPONT", 5120, 812, "REF-1", 2,
            new CommandeOrigine(96334, "8"), 3);

    private static EnteteDossier EnteteLue(TypeDossier type = TypeDossier.Of, bool solde = false) =>
        new(96334, "A", type, 411100, 376, "CLARINS", 0, 0, "", "Étiquettes 50 x 30", "Vernis", "PO-4521", "M. Martin",
            "ET", "Étiquettes", "01", "Adhésives", new DateOnly(2026, 11, 2), null, new DateOnly(2026, 12, 1),
            solde ? new DateOnly(2026, 12, 10) : null, solde, 12_000, 500, 5m, 11_500, 0, 0, 0m, "", 5120, 2, 3, 812,
            null, new CommandeOrigine(90000, "B"), "IMP", 12, "DUPONT", "REF-1", true, false, "N1", "", "M01", 50m, 30m, "OF", "DLP", "C");

    private static FicheDossier Fiche(TypeDossier type = TypeDossier.Of, bool solde = false) =>
        new(EnteteLue(type, solde),
            [new ArticleAFabriquer(1, "037625", "", "Étiquette parfum", "REF-1", 12_000, 11_500m, 0, null, false, false, 0, new CommandeOrigine(96334, "8"))],
            [new ChapitreDossier("DOS500", "En-tête"), new ChapitreDossier("DOS591", "Articles"), new ChapitreDossier("DOS550", "Compléments de facturation")]);

    private void Resultat(params DossierResume[] lignes) =>
        consultation.RechercherAsync(Arg.Any<CriteresDossiers>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatRecherche<DossierResume>(lignes, false));

    private IRenderedComponent<ListeDossiers> Rechercher(IRenderedComponent<ListeDossiers> ecran)
    {
        Soumettre(ecran.Find("form.panneau-criteres"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    private IRenderedComponent<PageDossier> OuvrirFiche(int numero, string? cle)
    {
        var ecran = Render<PageDossier>(p => p.Add(x => x.Numero, numero).Add(x => x.Cle, cle));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    // ---------- Liste ----------

    [Fact]
    public async Task Liste_rien_n_est_charge_a_l_ouverture()
    {
        var ecran = Render<ListeDossiers>();

        Assert.Equal("Saisissez vos critères puis cliquez sur Rechercher.", ecran.Find(".compteur").TextContent.Trim());
        Assert.Empty(ecran.FindAll("table"));
        await consultation.DidNotReceiveWithAnyArgs().RechercherAsync(default!, default);
    }

    [Fact]
    public async Task Recherche_affiche_les_dossiers_avec_le_lien_vers_la_fiche()
    {
        Resultat(Resume(), Resume(96340, "", TypeDossier.CommandeSimple, solde: true));
        var ecran = Render<ListeDossiers>();
        Changer(ecran.Find("input[title='Compte client (auxiliaire)']"), "376");

        Rechercher(ecran);

        await consultation.Received(1).RechercherAsync(Arg.Is<CriteresDossiers>(c => c.CompteClient == 376), Arg.Any<CancellationToken>());
        Assert.Equal("2 dossiers", Texte(ecran.Find(".compteur")));
        var lignes = ecran.FindAll("tbody tr[title]");
        Assert.Equal(2, lignes.Count);
        Assert.Equal("production/dossiers/96334/A", lignes[0].QuerySelector("td:nth-child(2) a")!.GetAttribute("href"));
        Assert.Equal("production/dossiers/96340/_", lignes[1].QuerySelector("td:nth-child(2) a")!.GetAttribute("href"));
        Assert.Contains("+2", lignes[0].TextContent);
        Assert.Contains("dossier-solde", lignes[1].ClassName);
        Assert.Equal("", Adresse);
    }

    [Fact]
    public void Double_clic_ouvre_la_fiche()
    {
        Resultat(Resume(), Resume(96340, "B"));
        var ecran = Rechercher(Render<ListeDossiers>());

        DoubleClic(ecran.FindAll("tbody tr[title]")[1]);

        Assert.Equal("production/dossiers/96340/B", Adresse);
    }

    [Fact]
    public void Numero_saisi_qui_ne_donne_qu_un_dossier_ouvre_sa_fiche()
    {
        Resultat(Resume());
        var ecran = Render<ListeDossiers>();
        Changer(ecran.Find("input.num6"), "96334");

        Rechercher(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A", Adresse));
    }

    [Fact]
    public void Aucun_dossier_propose_la_recherche_partout_pour_un_numero()
    {
        Resultat();
        var ecran = Render<ListeDossiers>();
        Changer(ecran.Find("input.num6"), "68916");

        Rechercher(ecran);

        var vide = ecran.Find("tr.ligne-vide");
        Assert.Contains("Aucun dossier de fabrication ne correspond à ces critères.", vide.TextContent);
        Assert.Equal("recherche?q=68916", vide.QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public async Task Representant_impose_repris_dans_les_criteres()
    {
        consultation.RepresentantImposeAsync(Arg.Any<CancellationToken>()).Returns(12);
        Resultat();
        var ecran = Render<ListeDossiers>();
        Clic(ecran.FindAll("button.bouton-lien").Single());

        Assert.True(ecran.Find("input.num3").HasAttribute("disabled"));
        Rechercher(ecran);
        await consultation.Received(1).RechercherAsync(Arg.Is<CriteresDossiers>(c => c.Representant == 12), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Refus_de_la_recherche_affiche_en_dialogue()
    {
        consultation.RechercherAsync(Arg.Any<CriteresDossiers>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("La date de fin précède la date de début."));
        var ecran = Render<ListeDossiers>();

        Soumettre(ecran.Find("form.panneau-criteres"));

        ecran.WaitForAssertion(() => Assert.Equal("La date de fin précède la date de début.", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Bouton_of_a_ouvrir_mene_aux_demandes()
    {
        var ecran = Render<ListeDossiers>();

        Clic(Bouton(ecran, "OF à ouvrir"));

        Assert.Equal("production/ofs-a-ouvrir", Adresse);
    }

    [Fact]
    public void Retour_a_la_liste_garde_criteres_et_resultat()
    {
        Etat.Criteres.CompteClient = 376;
        Etat.Resultat = new ResultatRecherche<DossierResume>([Resume()], false);

        var ecran = Render<ListeDossiers>();

        Assert.Equal("376", ecran.Find("input[title='Compte client (auxiliaire)']").GetAttribute("value"));
        Assert.Single(ecran.FindAll("tbody tr[title]"));
    }

    // Revue du 16/11 : la dernière liste de l'utilisateur revient même si la session de l'écran a été recréée
    [Fact]
    public void Liste_reprise_apres_une_nouvelle_session_de_l_ecran()
    {
        var memoire = Services.GetRequiredService<MemoireListesDossiers>();
        var precedente = new EtatListeDossiers
        {
            Criteres = new CriteresDossiers { Du = new DateOnly(2026, 11, 1) },
            Resultat = new ResultatRecherche<DossierResume>([Resume()], false),
        };
        memoire.Associer(MemoireListesDossiers.Cle(11, "np11"), precedente);

        var ecran = Render<ListeDossiers>();

        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll("tbody tr[title]")));
        Assert.Equal("2026-11-01", ecran.FindAll("form.panneau-criteres input[type=date]")[0].GetAttribute("value"));
        Assert.NotSame(precedente.Criteres, Etat.Criteres);
    }

    // ---------- Fiche ----------

    [Fact]
    public void Fiche_affiche_l_entete_du_dossier()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal("OF", ecran.Find(".sur-titre").TextContent);
        Assert.Equal("96334/A", ecran.Find(".code-titre").TextContent);
        Assert.Equal("Étiquettes 50 x 30 Vernis", ecran.Find(".nom-dossier").TextContent);
        Assert.Contains("12 000 ex.", Texte(ecran.Find(".resume-dossier")));
        Assert.Contains("Livraison le 01/12/2026", ecran.Find(".resume-dossier").TextContent);
        Assert.Equal(["En-tête", "Articles", "Compléments de facturation", "Réservations de stock"], ecran.FindAll("nav.onglets button").Select(b => b.TextContent));
        Assert.Contains(ecran.FindAll("a"), a => a.GetAttribute("href") == "production/dossiers/90000/B");
        Assert.Empty(ecran.FindAll(".badge-solde"));
    }

    [Fact]
    public void Fiche_dossier_introuvable()
    {
        consultation.LireAsync(96334, "Z", Arg.Any<CancellationToken>()).Returns((FicheDossier?)null);
        var ecran = OuvrirFiche(96334, "Z");

        Assert.Contains("Le dossier de fabrication 96334/Z n'existe pas ou ne vous est pas accessible.", ecran.Find(".carte-message").TextContent);
        Assert.Equal("recherche?q=96334", ecran.Find(".carte-message a").GetAttribute("href"));
        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Modifier l'en-tête"));
    }

    [Fact]
    public void Fiche_en_erreur_de_lecture()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("DB2 indisponible"));
        var ecran = OuvrirFiche(96334, "A");

        Assert.Contains("Le dossier 96334 n'a pas pu être lu.", ecran.Find(".carte-message").TextContent);
        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message == "Lecture du dossier impossible : DB2 indisponible");
    }

    [Fact]
    public async Task Sans_cle_un_seul_dossier_du_numero_ouvre_sa_fiche()
    {
        consultation.DossiersDuNumeroAsync(96334, Arg.Any<CancellationToken>()).Returns([Resume()]);
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, null);

        Assert.Equal("96334/A", ecran.Find(".code-titre").TextContent);
        await consultation.Received(1).LireAsync(96334, "A", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sans_cle_plusieurs_dossiers_du_numero_sont_proposes()
    {
        consultation.DossiersDuNumeroAsync(96334, Arg.Any<CancellationToken>()).Returns([Resume(), Resume(96334, "B", TypeDossier.CommandeSimple)]);
        var ecran = OuvrirFiche(96334, null);

        Assert.Contains("Plusieurs dossiers de fabrication portent le n° 96334", ecran.Find(".carte-message").TextContent);
        Assert.Equal(["production/dossiers/96334/A", "production/dossiers/96334/B"],
            ecran.FindAll(".carte-message li a").Select(a => a.GetAttribute("href")));
        await consultation.DidNotReceiveWithAnyArgs().LireAsync(default, default!, default);
    }

    // Revue d'ergonomie du 16/11 : l'en-tête se saisit dans son onglet, sans bouton « Modifier » ni consultation en double
    [Fact]
    public void Onglet_en_tete_contient_sa_saisie()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        Assert.True(ecran.FindComponent<PageEnteteDossier>().Instance.Integre);
        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Modifier l'en-tête"));
        Assert.Throws<InvalidOperationException>(() => Bouton(ecran, "Retour au dossier"));
    }

    [Fact]
    public void Barre_reduite_au_retour_aux_editions_et_a_la_copie()
    {
        copie.PeutCopierAsync(Arg.Any<CancellationToken>()).Returns(true);
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal(["← Dossiers de fabrication", "✔ Enregistrer tout", "🖨 Éditions ▾", "↻ Recharger le devis", "📄 Copier", "🔁 Renouveler"],
            ecran.FindAll("fieldset.barre-outils:not(.barre-chapitre) > button, fieldset.barre-outils:not(.barre-chapitre) > .menu > button")
                .Select(b => b.TextContent.Trim()));
        Clic(Bouton(ecran, "Éditions ▾"));
        Assert.Equal(["api/production/dossiers/96334/A/articles-a-fabriquer/pdf"], ecran.FindAll(".menu-deroulant a").Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public void Adresse_d_un_chapitre_ouvre_son_onglet()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        Aller("production/dossiers/96334/A?chapitre=DOS591");
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal("Articles", ecran.Find("nav.onglets button.actif").TextContent);
        Assert.True(ecran.FindComponent<PageArticlesAFabriquer>().Instance.Integre);
    }

    // Revue du 16/11 : pas de plan de livraison pour un OF
    [Theory]
    [InlineData(TypeDossier.Of, false)]
    [InlineData(TypeDossier.CommandeSimple, true)]
    public void Plan_de_livraison_pour_une_commande_simple_seulement(TypeDossier type, bool affiche)
    {
        var f = Fiche(type);
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(f with { Chapitres = [.. f.Chapitres, new ChapitreDossier("EXP040", "Plan de livraison")] });
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal(affiche, ecran.FindAll("nav.onglets button").Any(b => b.TextContent == "Plan de livraison"));
    }

    // Revue du 17/11 : onglet « Bon à tirer » pour une commande simple seulement ; le BAG d'un OF passe par les articles à fabriquer
    [Theory]
    [InlineData(TypeDossier.Of, false)]
    [InlineData(TypeDossier.CommandeSimple, true)]
    public void Bon_a_tirer_pour_une_commande_simple_seulement(TypeDossier type, bool affiche)
    {
        var f = Fiche(type);
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(f with { Chapitres = [.. f.Chapitres, new ChapitreDossier("DOS595", "Bon à tirer")] });
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal(affiche, ecran.FindAll("nav.onglets button").Any(b => b.TextContent == "Bon à tirer"));
    }

    // Revue du 17/11 : rechargement depuis le devis (DOS510 F17, lot R1) ; « Tout » décoché par un choix de détail, confirmation,
    // dossier relu ensuite
    [Fact]
    public async Task Rechargement_du_devis_choisi_confirme_puis_dossier_relu()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        rechargement.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new RechargementPossible(5120, 2, 3, "Étiquettes parfum", null));
        rechargement.RechargerAsync(96334, "A", Arg.Any<ChoixRechargement>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatRechargement(["taux de gâche"], []));
        var ecran = OuvrirFiche(96334, "A");

        Clic(Bouton(ecran, "Recharger le devis"));
        ecran.WaitForAssertion(() => Assert.Contains("5120/2/3", ecran.Find(".fenetre-rechargement-devis").TextContent));
        Assert.True(ecran.Find("input[title='Tout']").HasAttribute("checked"));
        Changer(ecran.Find("input[title='Le taux de gâche']"), true);
        Assert.False(ecran.Find("input[title='Tout']").HasAttribute("checked"));
        Soumettre(ecran.Find("form.fenetre-rechargement-devis"));
        ecran.WaitForAssertion(() => Assert.Contains("la gâche", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".fenetre-rechargement-devis")));
        await rechargement.Received(1).RechargerAsync(96334, "A", Arg.Is<ChoixRechargement>(c => !c.Tout && c.Gache && !c.QuantitePrix && !c.TexteTechnique),
            Arg.Any<CancellationToken>());
        await consultation.Received(2).LireAsync(96334, "A", Arg.Any<CancellationToken>());
    }

    // Lot R2 : les coloris se rechargent avec les éléments (DOS51006)
    [Fact]
    public void Coloris_cochent_les_elements()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        rechargement.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new RechargementPossible(5120, 2, 3, "", null));
        var ecran = OuvrirFiche(96334, "A");
        Clic(Bouton(ecran, "Recharger le devis"));
        ecran.WaitForAssertion(() => ecran.Find("input[title=\"Les coloris d'impression\"]"));

        Changer(ecran.Find("input[title=\"Les coloris d'impression\"]"), true);
        Assert.True(ecran.Find("input[title='Les éléments']").HasAttribute("checked"));
        Changer(ecran.Find("input[title='Les éléments']"), false);
        Assert.False(ecran.Find("input[title=\"Les coloris d'impression\"]").HasAttribute("checked"));
    }

    [Fact]
    public void Rechargement_refuse_affiche_la_raison()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        rechargement.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new RechargementPossible(5120, 2, 3, "", "Le devis 5120/2/3 n'existe plus."));
        var ecran = OuvrirFiche(96334, "A");

        Clic(Bouton(ecran, "Recharger le devis"));

        ecran.WaitForAssertion(() => Assert.Contains("n'existe plus", ecran.Find(".fenetre-rechargement-devis .message-erreur").TextContent));
        Assert.True(Bouton(ecran, "Recharger").HasAttribute("disabled"));
    }

    // Revue du 16/11 : verrou PRTLCK du dossier, comme DOS510 ; détenu ailleurs (5250) → consultation
    [Fact]
    public async Task Verrou_pris_a_l_ouverture_et_rendu_en_quittant()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        await verrous.Received(1).PrendreAsync(96334, "A", Arg.Any<CancellationToken>());
        Assert.Empty(ecran.FindAll(".alerte-verrou"));
        await ecran.Instance.DisposeAsync();
        await verrous.Received(1).RendreAsync(Arg.Is<VerrouPris>(v => v.Numero == 96334 && v.Detenu));
    }

    [Fact]
    public async Task Dossier_verrouille_ailleurs_en_consultation()
    {
        verrous.PrendreAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => new VerrouPris(8, (int)c[0], (string)c[1], "NP11", "DUPONT", new object()));
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        saisieEntete.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteSaisieDossier(true, false, false, [], [], [], []));
        saisieEntete.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new EnteteDossierSaisie
        {
            Numero = 96334, Cle = "A", Type = TypeDossier.Of, Designation1 = "Étiquettes", Quantite = 12_000,
        });
        var ecran = OuvrirFiche(96334, "A");

        ecran.WaitForAssertion(() => Assert.Contains("DUPONT", ecran.Find(".alerte-verrou").TextContent));
        ecran.WaitForAssertion(() => Assert.True(ecran.Find("fieldset.formulaire-entete").HasAttribute("disabled")));
        Assert.True(Bouton(ecran, "Enregistrer tout").HasAttribute("disabled"));
        await ecran.Instance.DisposeAsync();
        await verrous.DidNotReceiveWithAnyArgs().RendreAsync(default!);
    }

    [Fact]
    public async Task Dossier_solde_sans_verrou()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche(TypeDossier.CommandeSimple, solde: true));
        OuvrirFiche(96334, "A");

        await verrous.DidNotReceiveWithAnyArgs().PrendreAsync(default, default!, default);
    }

    [Fact]
    public void Dossier_solde_affiche_le_badge()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche(TypeDossier.CommandeSimple, solde: true));
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal("Soldé le 10/12/2026", ecran.Find(".badge-solde").TextContent);
        Assert.Contains("ARC", ecran.FindAll("nav.onglets button").Select(b => b.TextContent));
    }

    [Fact]
    public async Task Chapitre_lu_a_l_ouverture_de_son_onglet()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        consultation.LireChapitreAsync(96334, "A", "DOS550", Arg.Any<CancellationToken>()).Returns([
            new TableauChapitre("Compléments", [new ColonneTableau("Libellé", false), new ColonneTableau("Montant", true)],
                [["Port", "12 000"]], false, "Aucun complément."),
        ]);
        var ecran = OuvrirFiche(96334, "A");
        await consultation.DidNotReceiveWithAnyArgs().LireChapitreAsync(default, default!, default!, default);

        Clic(Bouton(ecran, "Compléments de facturation"));

        ecran.WaitForAssertion(() => Assert.Equal("Port", ecran.Find("table.grille-annexe tbody td").TextContent));
        Assert.Equal("Compléments", ecran.Find("section.carte h3").TextContent);
        Assert.Equal("production/dossiers/96334/A?chapitre=DOS550", Adresse);
        Clic(Bouton(ecran, "En-tête"));
        Clic(Bouton(ecran, "Compléments de facturation"));
        await consultation.Received(1).LireChapitreAsync(96334, "A", "DOS550", Arg.Any<CancellationToken>());
    }

    // Une seule saisie des articles à fabriquer : celle de leur onglet ; l'en-tête ouvert reste en place (saisie gardée)
    [Fact]
    public void Onglet_articles_ouvre_leur_saisie_et_garde_l_en_tete()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        Clic(Bouton(ecran, "Articles"));

        Assert.True(ecran.FindComponent<PageArticlesAFabriquer>().Instance.Integre);
        Assert.Single(ecran.FindComponents<PageEnteteDossier>());
        Assert.Equal(2, ecran.FindAll("section.panneau-chapitre").Count);
        Assert.Single(ecran.FindAll("section.panneau-chapitre:not([hidden])"));
    }

    // Revue d'ergonomie du 16/11 : repère sur l'onglet modifié, confirmation avant de quitter la fiche (pas en changeant d'onglet)
    private IRenderedComponent<PageDossier> FicheAvecArticleModifie()
    {
        List<LigneArticle> lignes = [new LigneArticle { Ligne = 1, Article = "663177", QuantiteLancee = 5000, Commande = 25001, CleCommande = "A",
            DateFin = new DateOnly(2026, 12, 15), Designation = "Étiquette 50 x 30" }];
        articles.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(new ArticlesAFabriquerLus(96334, "A", "Étiquettes", false, false, true,
            12_000, new DateOnly(2026, 12, 15), lignes, ArticlesAFabriquerService.Empreinte(lignes.Select(ArticlesAFabriquerService.Normaliser))));
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");
        Clic(Bouton(ecran, "Articles"));
        ecran.WaitForAssertion(() => Assert.NotEmpty(ecran.FindAll(".grille-articles tbody tr")));
        Assert.Empty(ecran.FindAll("nav.onglets button.avec-modification"));

        Changer(ecran.Find(".grille-articles input[title='Quantité lancée']"), "6000");
        return ecran;
    }

    [Fact]
    public void Onglet_modifie_marque_d_un_repere()
    {
        var ecran = FicheAvecArticleModifie();

        ecran.WaitForAssertion(() => Assert.Equal("Articles ●", ecran.Find("nav.onglets button.avec-modification").TextContent));
    }

    [Fact]
    public async Task Enregistrer_tout_enregistre_les_onglets_modifies()
    {
        var ecran = FicheAvecArticleModifie();
        ecran.WaitForAssertion(() => Assert.False(Bouton(ecran, "Enregistrer tout").HasAttribute("disabled")));
        Assert.Contains("Articles", Bouton(ecran, "Enregistrer tout").GetAttribute("title"));
        Clic(Bouton(ecran, "En-tête"));

        Clic(Bouton(ecran, "Enregistrer tout"));

        await articles.Received(1).EnregistrerAsync(96334, "A", Arg.Is<IReadOnlyList<LigneArticle>>(l => l[0].QuantiteLancee == 6000), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await saisieEntete.DidNotReceiveWithAnyArgs().ModifierAsync(default!, default);
    }

    [Fact]
    public void Enregistrer_tout_refuse_ouvre_l_onglet_en_cause()
    {
        var ecran = FicheAvecArticleModifie();
        articles.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieArticlesInvalideException([new ErreurArticle(0, "QuantiteLancee", "Quantité trop grande.")]));
        Clic(Bouton(ecran, "En-tête"));

        Clic(Bouton(ecran, "Enregistrer tout"));

        ecran.WaitForAssertion(() => Assert.Equal("Articles ●", ecran.Find("nav.onglets button.actif").TextContent));
        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("« Articles » n'a pas été enregistré"));
    }

    [Fact]
    public void Quitter_la_fiche_avec_une_saisie_en_cours_demande_confirmation()
    {
        var ecran = FicheAvecArticleModifie();
        ecran.WaitForAssertion(() => Assert.NotEmpty(ecran.FindAll("nav.onglets button.avec-modification")));

        Clic(Bouton(ecran, "En-tête"));                       // autre onglet du même dossier : pas de question
        Assert.Null(Dialogues.Courante);
        Clic(Bouton(ecran, "← Dossiers de fabrication"));

        ecran.WaitForAssertion(() => Assert.Contains("(Articles)", Dialogues.Courante?.Message));
        ecran.InvokeAsync(() => Dialogues.Repondre(false));
        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
    }

    // ---------- Copie et renouvellement (lot P2d) ----------

    private IRenderedComponent<PageDossier> FicheCopiable()
    {
        copie.PeutCopierAsync(Arg.Any<CancellationToken>()).Returns(true);
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        return OuvrirFiche(96334, "A");
    }

    [Fact]
    public void Sans_le_droit_de_creer_pas_de_copie()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        ecran.WaitForAssertion(() => Assert.Contains("96334/A", ecran.Markup));
        Assert.DoesNotContain("Copier", ecran.Find(".barre-outils:not(.barre-chapitre)").TextContent);
        Assert.DoesNotContain("Renouveler", ecran.Find(".barre-outils:not(.barre-chapitre)").TextContent);
    }

    [Fact]
    public async Task Copie_preremplie_puis_ouverture_de_l_en_tete_du_nouveau_dossier()
    {
        copie.CopierAsync(Arg.Any<NumeroOf>(), Arg.Any<ParametresCopie>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(97000, "1"));
        var ecran = FicheCopiable();

        Clic(Bouton(ecran, "Copier"));
        var fenetre = ecran.Find(".fenetre-copie-dossier");
        Assert.Equal("411100", fenetre.QuerySelector("input[title='Compte général']")!.GetAttribute("value"));
        Assert.Equal("12000", fenetre.QuerySelector("input[title='Quantité']")!.GetAttribute("value"));
        Changer(ecran.Find(".fenetre-copie-dossier input[title='Compte client']"), "20");
        Changer(ecran.Find(".fenetre-copie-dossier input[title='Quantité']"), "5000");
        Changer(ecran.Find(".fenetre-copie-dossier input[title='Date de mise à disposition']"), "2027-01-15");
        Soumettre(ecran.Find("form.fenetre-copie-dossier"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/97000/1?chapitre=DOS500", Adresse));
        await copie.Received(1).CopierAsync(new NumeroOf(96334, "A"), new ParametresCopie(false, 411100, 20, 5000, new DateOnly(2027, 1, 15)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Renouvellement_garde_le_client()
    {
        copie.CopierAsync(Arg.Any<NumeroOf>(), Arg.Any<ParametresCopie>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(97001, "2"));
        var ecran = FicheCopiable();

        Clic(Bouton(ecran, "Renouveler"));
        Assert.True(ecran.Find(".fenetre-copie-dossier input[title='Compte client']").HasAttribute("disabled"));
        Changer(ecran.Find(".fenetre-copie-dossier input[title='Date de mise à disposition']"), "2027-01-15");
        Soumettre(ecran.Find("form.fenetre-copie-dossier"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/97001/2?chapitre=DOS500", Adresse));
        await copie.Received(1).CopierAsync(new NumeroOf(96334, "A"), new ParametresCopie(true, 411100, 376, 12000, new DateOnly(2027, 1, 15)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refus_de_la_copie_affiche_en_dialogue()
    {
        copie.CopierAsync(Arg.Any<NumeroOf>(), Arg.Any<ParametresCopie>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Le client 411100 999 n'existe pas."));
        var ecran = FicheCopiable();

        Clic(Bouton(ecran, "Copier"));
        Changer(ecran.Find(".fenetre-copie-dossier input[title='Date de mise à disposition']"), "2027-01-15");
        Soumettre(ecran.Find("form.fenetre-copie-dossier"));

        ecran.WaitForAssertion(() => Assert.Equal("Le client 411100 999 n'existe pas.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Assert.Single(ecran.FindAll(".fenetre-copie-dossier"));
        Assert.Equal("", Adresse);
    }

    [Fact]
    public async Task Copie_sans_date_refusee_avant_tout_appel()
    {
        var ecran = FicheCopiable();

        Clic(Bouton(ecran, "Copier"));
        Soumettre(ecran.Find("form.fenetre-copie-dossier"));

        ecran.WaitForAssertion(() => Assert.Equal("Indiquez le client, la quantité et la date de mise à disposition.", Dialogues.Courante?.Message));
        await copie.DidNotReceiveWithAnyArgs().CopierAsync(default!, default!, default);
    }

    [Fact]
    public void Annuler_ferme_la_fenetre()
    {
        var ecran = FicheCopiable();

        Clic(Bouton(ecran, "Copier"));
        Clic(ecran.FindAll(".fenetre-copie-dossier button").Single(b => b.TextContent.Trim() == "Annuler"));

        Assert.Empty(ecran.FindAll(".fenetre-copie-dossier"));
    }

    // ---------- Nouvel OF d'après un devis (lot P2e) ----------

    private IRenderedComponent<ListeDossiers> ListeAvecCreation(IReadOnlyList<(string, string)>? enseignes = null)
    {
        creation.ContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteCreationDevis(true, enseignes));
        return Render<ListeDossiers>();
    }

    [Fact]
    public async Task Sans_le_droit_de_creer_pas_de_creation_d_apres_un_devis()
    {
        creation.ContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteCreationDevis(false, null));
        var ecran = Render<ListeDossiers>();
        await creation.DidNotReceiveWithAnyArgs().ContexteAsync(default);   // rien lu à l'ouverture

        Clic(Bouton(ecran, "OF d'après un devis"));

        ecran.WaitForAssertion(() => Assert.Equal("Vous n'êtes pas autorisé à créer des dossiers de fabrication.", Dialogues.Courante?.Message));
        Assert.Empty(ecran.FindAll(".fenetre-creation-devis"));
    }

    [Fact]
    public async Task Creation_d_apres_un_devis_puis_en_tete_du_nouvel_of()
    {
        creation.CreerAsync(Arg.Any<CreationDevis>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(4500, "1"));
        var ecran = ListeAvecCreation();

        Clic(Bouton(ecran, "OF d'après un devis"));
        Assert.Empty(ecran.FindAll(".fenetre-creation-devis select"));   // société sans enseigne
        Changer(ecran.Find(".fenetre-creation-devis input[title='N° de devis']"), "4194");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Date de mise à disposition']"), "2027-02-15");
        Soumettre(ecran.Find("form.fenetre-creation-devis"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/4500/1?chapitre=DOS500", Adresse));
        await creation.Received(1).CreerAsync(new CreationDevis(new DevisSource(4194, 0, 1), new DateOnly(2027, 2, 15), null, ""),
            Arg.Any<CancellationToken>());
    }

    // Lot P2f : dossier sans source (DOS500 origine à blanc)
    [Fact]
    public async Task Creation_d_un_dossier_sans_source_puis_en_tete()
    {
        vierge.CreerAsync(Arg.Any<CreationVierge>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(4501, "2"));
        var ecran = ListeAvecCreation();

        Clic(Bouton(ecran, "Dossier sans source"));
        Changer(ecran.Find(".fenetre-creation-devis select[title='Type de dossier']"), "CommandeSimple");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Compte général du client']"), "411029");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Compte client']"), "1");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Catégorie']"), "AB");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Désignation, ligne 1']"), "Étiquettes");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Quantité']"), "5000");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Date']"), "2027-02-15");
        Soumettre(ecran.Find("form.fenetre-creation-devis"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/4501/2?chapitre=DOS500", Adresse));
        await vierge.Received(1).CreerAsync(Arg.Is<CreationVierge>(c => c.Type == TypeDossier.CommandeSimple && c.CompteGeneral == 411029
            && c.Categorie == "AB" && c.Quantite == 5_000 && c.Date == new DateOnly(2027, 2, 15)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Creation_sans_date_refusee_avant_tout_appel()
    {
        var ecran = ListeAvecCreation();

        Clic(Bouton(ecran, "OF d'après un devis"));
        Changer(ecran.Find(".fenetre-creation-devis input[title='N° de devis']"), "4194");
        Soumettre(ecran.Find("form.fenetre-creation-devis"));

        ecran.WaitForAssertion(() => Assert.Contains("date de mise à disposition", Dialogues.Courante?.Message));
        await creation.DidNotReceiveWithAnyArgs().CreerAsync(default!, default);
    }

    [Fact]
    public async Task Creation_avec_enseigne_et_quantite()
    {
        creation.CreerAsync(Arg.Any<CreationDevis>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(4501, "2"));
        var ecran = ListeAvecCreation([("1", "PRINTOR"), ("3", "ADEM")]);

        Clic(Bouton(ecran, "OF d'après un devis"));
        Changer(ecran.Find(".fenetre-creation-devis input[title='N° de devis']"), "99921");
        Changer(ecran.Find(".fenetre-creation-devis select[title='Enseigne']"), "3");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Quantité (vide : celle du devis)']"), "5000");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Date de mise à disposition']"), "2027-02-15");
        Soumettre(ecran.Find("form.fenetre-creation-devis"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/4501/2?chapitre=DOS500", Adresse));
        await creation.Received(1).CreerAsync(new CreationDevis(new DevisSource(99921, 0, 1), new DateOnly(2027, 2, 15), 5000, "3"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refus_de_la_creation_affiche_en_dialogue()
    {
        creation.CreerAsync(Arg.Any<CreationDevis>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Le devis 4194 / 0 / 1 est déjà passé en commande."));
        var ecran = ListeAvecCreation();

        Clic(Bouton(ecran, "OF d'après un devis"));
        Changer(ecran.Find(".fenetre-creation-devis input[title='N° de devis']"), "4194");
        Changer(ecran.Find(".fenetre-creation-devis input[title='Date de mise à disposition']"), "2027-02-15");
        Soumettre(ecran.Find("form.fenetre-creation-devis"));

        ecran.WaitForAssertion(() => Assert.Equal("Le devis 4194 / 0 / 1 est déjà passé en commande.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Assert.Single(ecran.FindAll(".fenetre-creation-devis"));
        Assert.Equal("", Adresse);
    }
}
