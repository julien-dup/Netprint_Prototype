using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// OF à ouvrir (lots P2b, P2c) : rien chargé à l'ouverture sans n°, chargement par le bouton ou par ?numero=, source proposée
// (devis, sinon dossier précédent, sinon modèle), source incomplète refusée par l'écran, confirmation puis ouverture et fiche
// du dossier, refus du service, droits.
public sealed class EcranOfsAOuvrirTests : ContexteEcran
{
    private readonly IOuvertureOf ouverture = Substitute.For<IOuvertureOf>();

    public EcranOfsAOuvrirTests()
    {
        Services.AddSingleton(ouverture);
        ouverture.PeutOuvrirAsync(Arg.Any<CancellationToken>()).Returns(true);
    }

    private static OfAOuvrir Demande(int numero = 96334, string cle = "A", DevisSource? devis = null, DossierPrecedentSource? precedent = null,
        int modele = 0) =>
        new(numero, cle, 411100, 376, "CLARINS", "Étiquettes 50 x 30", 12_000, new DateOnly(2026, 11, 10), new DateOnly(2026, 12, 1),
            devis, precedent, modele, new CommandeOrigine(96334, "8"), 2);

    private void Demandes(params OfAOuvrir[] demandes) =>
        ouverture.DemandesAsync(Arg.Any<int?>(), Arg.Any<CancellationToken>()).Returns(demandes);

    private IRenderedComponent<ListeOfsAOuvrir> Charge(IRenderedComponent<ListeOfsAOuvrir> ecran)
    {
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    private IRenderedComponent<ListeOfsAOuvrir> Afficher()
    {
        var ecran = Render<ListeOfsAOuvrir>();
        Clic(Bouton(ecran, "Afficher tous les OF à ouvrir"));
        ecran.WaitForAssertion(() => Assert.NotEmpty(ecran.FindAll("tbody tr")));
        return Charge(ecran);
    }

    private static IElement Source(IRenderedComponent<ListeOfsAOuvrir> ecran) => ecran.Find("tbody select");

    private static IElement Zone(IRenderedComponent<ListeOfsAOuvrir> ecran, string titre) => ecran.Find($"tbody input[title='{titre}']");

    // Clic sur « Ouvrir l'OF » puis validation de la fenêtre, avec la date de mise à disposition proposée (celle de la demande)
    private Task Ouvrir(IRenderedComponent<ListeOfsAOuvrir> ecran)
    {
        Clic(Bouton(ecran, "Ouvrir l'OF"));
        Soumettre(ecran.Find("form.fenetre-ouverture-of"));
        return Task.CompletedTask;
    }

    // ---------- Chargement ----------

    [Fact]
    public async Task Rien_n_est_charge_a_l_ouverture_sans_numero()
    {
        var ecran = Render<ListeOfsAOuvrir>();

        Assert.Contains("s'affichent à la demande", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("table"));
        await ouverture.DidNotReceiveWithAnyArgs().DemandesAsync(default, default);
    }

    [Fact]
    public async Task Le_bouton_charge_toutes_les_demandes()
    {
        Demandes(Demande(), Demande(96340, "B", modele: 812));
        var ecran = Afficher();

        await ouverture.Received(1).DemandesAsync(null, Arg.Any<CancellationToken>());
        Assert.Equal("2 OF à ouvrir", Texte(ecran.Find(".compteur")));
        Assert.Equal(2, ecran.FindAll("tbody tr").Count);
        var cellules = ecran.FindAll("tbody tr")[0].QuerySelectorAll("td");
        Assert.Equal("96334/A", cellules[0].TextContent);
        Assert.Equal("CLARINS", cellules[1].TextContent);
        Assert.Equal("12 000", Texte(cellules[3]));
        Assert.Equal("ventes/commandes/96334/8", cellules[5].QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal("10/11/2026", cellules[6].TextContent);
    }

    [Fact]
    public void Aucune_demande_le_dit()
    {
        Demandes();
        var ecran = Render<ListeOfsAOuvrir>();
        Clic(Bouton(ecran, "Afficher tous les OF à ouvrir"));

        ecran.WaitForAssertion(() => Assert.Equal("Aucun OF à ouvrir.", ecran.Find("tr.ligne-vide").TextContent));
    }

    [Fact]
    public async Task Le_numero_de_l_adresse_charge_sa_demande()
    {
        Demandes(Demande());
        Aller("production/ofs-a-ouvrir?numero=96334");
        var ecran = Render<ListeOfsAOuvrir>();

        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll("tbody tr")));
        await ouverture.Received(1).DemandesAsync(96334, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Lecture_impossible_notifiee()
    {
        ouverture.DemandesAsync(Arg.Any<int?>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("DB2 indisponible"));
        var ecran = Render<ListeOfsAOuvrir>();
        Clic(Bouton(ecran, "Afficher tous les OF à ouvrir"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste,
            n => n.Genre == "erreur" && n.Message == "Lecture des OF à ouvrir impossible : DB2 indisponible"));
        Assert.Empty(ecran.FindAll("table"));
    }

    // ---------- Source proposée ----------

    [Fact]
    public void Source_proposee_le_devis_de_la_demande()
    {
        Demandes(Demande(devis: new DevisSource(5120, 2, 3), precedent: new DossierPrecedentSource(90000, "A"), modele: 812));
        var ecran = Afficher();

        Assert.Equal("Devis", Source(ecran).GetAttribute("value"));
        Assert.Equal("5120", Zone(ecran, "N° de devis").GetAttribute("value"));
        Assert.Equal("2", Zone(ecran, "Version").GetAttribute("value"));
        Assert.Equal("3", Zone(ecran, "Hypothèse").GetAttribute("value"));
    }

    [Fact]
    public void Source_proposee_le_dossier_precedent_sans_devis()
    {
        Demandes(Demande(precedent: new DossierPrecedentSource(90000, "B"), modele: 812));
        var ecran = Afficher();

        Assert.Equal("Precedent", Source(ecran).GetAttribute("value"));
        Assert.Equal("90000", Zone(ecran, "N° du dossier précédent").GetAttribute("value"));
        Assert.Equal("B", Zone(ecran, "Clé du dossier précédent").GetAttribute("value"));
    }

    [Fact]
    public void Source_proposee_le_modele_sans_devis_ni_dossier_precedent()
    {
        Demandes(Demande(modele: 812));
        var ecran = Afficher();

        Assert.Equal("Modele", Source(ecran).GetAttribute("value"));
        Assert.Equal("812", Zone(ecran, "N° de modèle").GetAttribute("value"));
    }

    // ---------- Ouverture ----------

    [Fact]
    public async Task Source_incomplete_refusee_sans_appel_au_service()
    {
        Demandes(Demande());   // ni devis, ni dossier précédent, ni modèle
        var ecran = Afficher();

        Clic(Bouton(ecran, "Ouvrir l'OF"));

        ecran.WaitForAssertion(() => Assert.Equal("Indiquez le modèle dont l'OF reprend le dernier dossier.", Dialogues.Courante?.Message));
        Assert.False(Dialogues.Courante!.AvecAnnuler);
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        await ouverture.DidNotReceiveWithAnyArgs().OuvrirAsync(default, default!, default!, default, default);
    }

    [Fact]
    public async Task Version_de_devis_hors_limites_refusee()
    {
        Demandes(Demande(devis: new DevisSource(5120, 0, 1)));
        var ecran = Afficher();
        Changer(Zone(ecran, "Version"), "12");

        Clic(Bouton(ecran, "Ouvrir l'OF"));

        ecran.WaitForAssertion(() => Assert.Equal("La version et l'hypothèse du devis vont de 0 à 9.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        await ouverture.DidNotReceiveWithAnyArgs().OuvrirAsync(default, default!, default!, default, default);
    }

    [Fact]
    public async Task Ouverture_avec_le_devis_puis_en_tete_du_dossier()
    {
        Demandes(Demande(devis: new DevisSource(5120, 2, 3)));
        ouverture.OuvrirAsync(96334, "A", Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(96334, "A"));
        var ecran = Afficher();

        await Ouvrir(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
        await ouverture.Received(1).OuvrirAsync(96334, "A", new DevisSource(5120, 2, 3), new DateOnly(2026, 12, 1), Arg.Any<CancellationToken>());
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && n.Message.StartsWith("OF 96334/A ouvert.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fenetre_d_ouverture_annonce_la_source_et_propose_la_date()
    {
        Demandes(Demande(devis: new DevisSource(5120, 2, 3)));
        var ecran = Afficher();

        Clic(Bouton(ecran, "Ouvrir l'OF"));

        var fenetre = ecran.Find(".fenetre-ouverture-of");
        Assert.Contains("Ouverture de l'OF 96334/A", fenetre.TextContent);
        Assert.Contains("Détail technique repris du devis 5120 / 2 / 3", Texte(fenetre));
        Assert.Equal("2026-12-01", fenetre.QuerySelector("input[title='Date de mise à disposition']")!.GetAttribute("value"));
        Clic(ecran.FindAll(".fenetre-ouverture-of button").Single(b => b.TextContent.Trim() == "Annuler"));

        Assert.Empty(ecran.FindAll(".fenetre-ouverture-of"));
        await ouverture.DidNotReceiveWithAnyArgs().OuvrirAsync(default, default!, default!, default, default);
        Assert.Equal("", Adresse);
    }

    [Fact]
    public async Task Sans_date_de_mise_a_disposition_rien_n_est_ouvert()
    {
        Demandes(Demande(devis: new DevisSource(5120, 2, 3)));
        var ecran = Afficher();

        Clic(Bouton(ecran, "Ouvrir l'OF"));
        Changer(ecran.Find(".fenetre-ouverture-of input[title='Date de mise à disposition']"), "");
        Soumettre(ecran.Find("form.fenetre-ouverture-of"));

        ecran.WaitForAssertion(() => Assert.Equal("Indiquez la date de mise à disposition de l'OF.", Dialogues.Courante?.Message));
        await ouverture.DidNotReceiveWithAnyArgs().OuvrirAsync(default, default!, default!, default, default);
    }

    [Fact]
    public async Task Date_de_mise_a_disposition_modifiee_avant_l_ouverture()
    {
        Demandes(Demande(devis: new DevisSource(5120, 2, 3)));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(96334, "A"));
        var ecran = Afficher();

        Clic(Bouton(ecran, "Ouvrir l'OF"));
        Changer(ecran.Find(".fenetre-ouverture-of input[title='Date de mise à disposition']"), "2026-12-18");
        Soumettre(ecran.Find("form.fenetre-ouverture-of"));

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
        await ouverture.Received(1).OuvrirAsync(96334, "A", new DevisSource(5120, 2, 3), new DateOnly(2026, 12, 18), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ouverture_depuis_le_dossier_precedent_choisi()
    {
        Demandes(Demande(devis: new DevisSource(5120, 0, 1)));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(96334, "A"));
        var ecran = Afficher();

        Changer(Source(ecran), "Precedent");
        Changer(Zone(ecran, "N° du dossier précédent"), "90000");
        Changer(Zone(ecran, "Clé du dossier précédent"), "B");
        await Ouvrir(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
        await ouverture.Received(1).OuvrirAsync(96334, "A", new DossierPrecedentSource(90000, "B"), new DateOnly(2026, 12, 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ouverture_depuis_le_modele()
    {
        Demandes(Demande(modele: 812));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(96334, "A"));
        var ecran = Afficher();

        await Ouvrir(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
        await ouverture.Received(1).OuvrirAsync(96334, "A", new ModeleSource(812), new DateOnly(2026, 12, 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ouverture_depuis_la_fiche_produit_avec_le_devis_de_la_demande_pour_les_gaches()
    {
        Demandes(Demande(devis: new DevisSource(5120, 0, 1), modele: 812));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(96334, "A"));
        var ecran = Afficher();

        Changer(Source(ecran), "Fiche");
        Assert.Equal("812", Zone(ecran, "N° de fiche produit").GetAttribute("value"));
        await Ouvrir(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
        await ouverture.Received(1).OuvrirAsync(96334, "A", new FicheProduitSource(812, new DevisSource(5120, 0, 1)), new DateOnly(2026, 12, 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ouverture_depuis_la_fiche_produit_sans_devis()
    {
        Demandes(Demande(modele: 812));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new NumeroOf(96334, "A"));
        var ecran = Afficher();

        Changer(Source(ecran), "Fiche");
        await Ouvrir(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("production/dossiers/96334/A?chapitre=DOS500", Adresse));
        await ouverture.Received(1).OuvrirAsync(96334, "A", new FicheProduitSource(812), new DateOnly(2026, 12, 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refus_du_service_affiche_en_dialogue()
    {
        Demandes(Demande(modele: 812));
        ouverture.OuvrirAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<SourceOf>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Aucun dossier pour le modèle 812."));
        var ecran = Afficher();

        await Ouvrir(ecran);

        ecran.WaitForAssertion(() => Assert.Equal("Aucun dossier pour le modèle 812.", Dialogues.Courante?.Message));
        Assert.False(Dialogues.Courante!.AvecAnnuler);
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Assert.Equal("", Adresse);
        ecran.WaitForAssertion(() => Assert.False(Bouton(ecran, "Ouvrir l'OF").HasAttribute("disabled")));
    }

    [Fact]
    public void Sans_le_droit_le_bouton_est_desactive()
    {
        ouverture.PeutOuvrirAsync(Arg.Any<CancellationToken>()).Returns(false);
        Demandes(Demande(modele: 812));
        var ecran = Afficher();

        Assert.True(Bouton(ecran, "Ouvrir l'OF").HasAttribute("disabled"));
        Assert.Contains("Vous n'êtes pas autorisé à créer des dossiers de fabrication.", ecran.Find(".compteur").TextContent);
    }
}
