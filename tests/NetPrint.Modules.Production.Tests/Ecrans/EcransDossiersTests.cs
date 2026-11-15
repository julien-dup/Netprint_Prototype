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

    public EcransDossiersTests()
    {
        Services.AddSingleton(consultation);
        Services.AddSingleton(copie);
        Services.AddSingleton(creation);
        Services.AddSingleton(vierge);
        Services.AddScoped<EtatListeDossiers>();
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
            [new ChapitreDossier("DOS500", "En-tête"), new ChapitreDossier("DOS591", "Articles"), new ChapitreDossier("DOS520", "Éléments")]);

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
        Assert.Equal(["En-tête", "Articles", "Éléments"], ecran.FindAll("nav.onglets button").Select(b => b.TextContent));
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

    [Fact]
    public void Modifier_l_entete_mene_a_la_saisie()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        Clic(Bouton(ecran, "Modifier l'en-tête"));

        Assert.Equal("production/dossiers/96334/A/entete", Adresse);
    }

    [Fact]
    public void Dossier_solde_en_tete_non_modifiable()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche(TypeDossier.CommandeSimple, solde: true));
        var ecran = OuvrirFiche(96334, "A");

        Assert.Equal("Soldé le 10/12/2026", ecran.Find(".badge-solde").TextContent);
        Assert.True(Bouton(ecran, "Modifier l'en-tête").HasAttribute("disabled"));
        Assert.Contains("Suivi", ecran.FindAll(".carte h3").Select(h => h.TextContent));
    }

    [Fact]
    public async Task Chapitre_lu_a_l_ouverture_de_son_onglet()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        consultation.LireChapitreAsync(96334, "A", "DOS520", Arg.Any<CancellationToken>()).Returns([
            new TableauChapitre("Éléments", [new ColonneTableau("Élément", false), new ColonneTableau("Quantité", true)],
                [["Couverture", "12 000"]], false, "Aucun élément."),
        ]);
        var ecran = OuvrirFiche(96334, "A");
        await consultation.DidNotReceiveWithAnyArgs().LireChapitreAsync(default, default!, default!, default);

        Clic(Bouton(ecran, "Éléments"));

        ecran.WaitForAssertion(() => Assert.Equal("Couverture", ecran.Find("table.grille-annexe tbody td").TextContent));
        Assert.Equal("Éléments", ecran.Find("section.carte h3").TextContent);
        Clic(Bouton(ecran, "En-tête"));
        Clic(Bouton(ecran, "Éléments"));
        await consultation.Received(1).LireChapitreAsync(96334, "A", "DOS520", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Onglet_articles_sans_lecture_supplementaire()
    {
        consultation.LireAsync(96334, "A", Arg.Any<CancellationToken>()).Returns(Fiche());
        var ecran = OuvrirFiche(96334, "A");

        Clic(Bouton(ecran, "Articles"));

        var cellules = ecran.FindAll("table.grille-annexe tbody td");
        Assert.Equal("037625", cellules[1].TextContent);
        Assert.Equal("ventes/commandes/96334/8", cellules[4].QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal("500", Texte(cellules[7]));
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

        ecran.WaitForAssertion(() => Assert.Contains("Modifier l'en-tête", ecran.Markup));
        Assert.DoesNotContain("Copier", ecran.Find(".barre-outils").TextContent);
        Assert.DoesNotContain("Renouveler", ecran.Find(".barre-outils").TextContent);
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

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/97000/1/entete", Adresse));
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

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/97001/2/entete", Adresse));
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

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/4500/1/entete", Adresse));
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

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/4501/2/entete", Adresse));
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

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/4501/2/entete", Adresse));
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
