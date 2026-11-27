using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NetPrint.Web.Commun;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Écrans de consultation des devis : liste (rien chargé à l'ouverture, client et représentant de la session, recherche et
// refus, sélection, actions, fenêtre Saisie, ouverture sur un client depuis la recherche du haut) et fiche (en-tête, onglets
// par atelier et par élément, devis absent, erreur de lecture). Services simulés par NSubstitute.
public sealed class EcransDevisTests : ContexteEcran
{
    private readonly IConsultationDevis consultation = Substitute.For<IConsultationDevis>();
    private readonly IUtilisateurCourant utilisateur = Substitute.For<IUtilisateurCourant>();
    private readonly IPreferencesGrilles preferences = Substitute.For<IPreferencesGrilles>();
    private readonly IDecompositionDevis decomposition = Substitute.For<IDecompositionDevis>();
    private PreferencesGrille preferencesLues = new();

    public EcransDevisTests()
    {
        Services.AddSingleton(consultation);
        Services.AddSingleton(utilisateur);
        Services.AddSingleton(preferences);
        Services.AddSingleton(decomposition);
        Services.AddScoped<EtatConsultationDevis>();
        Services.AddSingleton<ISourceGlossaire, GlossaireDevis>();
        Services.AddSingleton<Glossaire>();

        utilisateur.LireAsync().Returns(new UtilisateurConnecte("DLP", 8, "Essai", 411100));
        preferences.LireAsync(Arg.Any<string>()).Returns(_ => preferencesLues);
        consultation.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteConsultationDevis(null));
    }

    private EtatConsultationDevis Etat => Services.GetRequiredService<EtatConsultationDevis>();

    private static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private static IRenderedComponent<T> Charge<T>(IRenderedComponent<T> ecran) where T : IComponent
    {
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    // Devis d'essai de la liste : 1 000 ex., PV remis 120 € le mille
    private static LigneListeDevis Ligne(int numero, int version = 0, int hypothese = 1, bool enCommande = false, string echec = "",
        int documents = 0) =>
        new(new CleDevis(numero, version, hypothese, "C"), "411100 376", "CLARINS", new DateOnly(2026, 11, 2), 1000, "Dépliant",
            "", "210 x 297", "", 1, "", "DUPONT", "LE", "", "DLP", 100m, 110m, 120m, new DateOnly(2026, 11, 2), "DE", "", 0,
            enCommande ? "68916/9" : "", "", 0, echec == "" ? null : new DateOnly(2026, 11, 5), echec, false, enCommande, documents,
            120m, "", null, "", 1000);

    private void Resultat(params LigneListeDevis[] lignes) =>
        consultation.RechercherAsync(Arg.Any<CriteresDevis>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { await Task.Yield(); return new ResultatRecherche<LigneListeDevis>(lignes, false); });

    private IRenderedComponent<ConsultationDevis> Rechercher(IRenderedComponent<ConsultationDevis> ecran)
    {
        Soumettre(ecran.Find("form.panneau-criteres"));
        return Charge(ecran);
    }

    // Les lignes de la liste (<LignesGrille>, virtualisée) arrivent au rendu suivant l'initialisation de <Virtualize>
    private static IElement LigneDevis(IRenderedComponent<ConsultationDevis> ecran, string numero)
    {
        IElement? ligne = null;
        try
        {
            ecran.WaitForAssertion(() => ligne = ecran.FindAll("tbody tr").Single(tr => tr.QuerySelector(".code-devis")?.TextContent == numero),
                TimeSpan.FromSeconds(3));
        }
        catch (Bunit.Extensions.WaitForHelpers.WaitForFailedException)
        {
            var corps = ecran.FindAll("table.grille-principale tbody").FirstOrDefault()?.OuterHtml ?? "(pas de tbody)";
            throw new Xunit.Sdk.XunitException($"Ligne du devis {numero} absente. Contenu de la grille : {corps[..Math.Min(corps.Length, 3000)]}");
        }
        return ligne!;
    }

    // ---------- Liste ----------

    [Fact]
    public void Liste_ne_cherche_rien_a_l_ouverture_et_reprend_le_compte_general_de_la_session()
    {
        var ecran = Render<ConsultationDevis>();

        consultation.DidNotReceive().RechercherAsync(Arg.Any<CriteresDevis>(), Arg.Any<CancellationToken>());
        Assert.Contains("Saisissez au moins un critère", ecran.Find(".compteur").TextContent);
        Assert.Equal(411100, Etat.Criteres.CompteGeneral);
        Assert.Null(Etat.Criteres.CompteClient);
        // Sans devis sélectionné, les actions sur un devis sont grisées
        Assert.True(Bouton(ecran, "Détail du devis").HasAttribute("disabled"));
        Assert.True(Bouton(ecran, "Saisie…").HasAttribute("disabled"));
        Assert.True(Bouton(ecran, "Documents").HasAttribute("disabled"));
    }

    [Fact]
    // 27/11 (Julien) : représentant imposé prépositionné, zone laissée saisissable (le service refuse un autre représentant)
    public void Representant_impose_prepositionne_et_saisissable()
    {
        consultation.LireContexteAsync(Arg.Any<CancellationToken>()).Returns(new ContexteConsultationDevis(12));

        var ecran = Render<ConsultationDevis>();

        ecran.WaitForAssertion(() => Assert.Equal(12, Etat.Criteres.Representant));
        var zone = ecran.FindAll("input[type=number]").Single(i => i.GetAttribute("title") == "Votre profil ne voit que les devis du représentant 12");
        Assert.False(zone.HasAttribute("disabled"));

        // La gomme garde le représentant imposé et le compte général
        Etat.Criteres.Numero = 14119;
        Clic(ecran.Find("button.bouton-gomme"));
        Assert.Null(Etat.Criteres.Numero);
        Assert.Equal(12, Etat.Criteres.Representant);
        Assert.Equal(411100, Etat.Criteres.CompteGeneral);
    }

    [Fact]
    public void Recherche_affiche_les_devis_et_grise_le_bouton_pendant_la_lecture()
    {
        var retenue = new TaskCompletionSource<ResultatRecherche<LigneListeDevis>>();
        consultation.RechercherAsync(Arg.Any<CriteresDevis>(), Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var ecran = Render<ConsultationDevis>();

        Soumettre(ecran.Find("form.panneau-criteres"));
        Assert.True(Bouton(ecran, "Rechercher").HasAttribute("disabled"));

        ecran.InvokeAsync(() => retenue.SetResult(new([Ligne(14119), Ligne(14120, enCommande: true), Ligne(14121, echec: "PX")], false)));
        Charge(ecran);
        Assert.False(Bouton(ecran, "Rechercher").HasAttribute("disabled"));
        Assert.Equal("3 devis", Texte(ecran.Find(".compteur")));
        Assert.Contains("Cde", LigneDevis(ecran, "14120/0/1").TextContent);
        Assert.Contains("devis-echec", LigneDevis(ecran, "14121/0/1").ClassName);
    }

    [Fact]
    public void Recherche_sans_resultat_le_dit()
    {
        Resultat();
        var ecran = Rechercher(Render<ConsultationDevis>());

        Assert.Contains("Aucun devis ne correspond à ces critères.", ecran.Find("tr.ligne-vide").TextContent);
    }

    [Fact]
    public async Task Critere_refuse_est_annonce_dans_un_dialogue()
    {
        consultation.RechercherAsync(Arg.Any<CriteresDevis>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Saisissez au moins un critère principal."));
        var ecran = Render<ConsultationDevis>();

        Soumettre(ecran.Find("form.panneau-criteres"));

        ecran.WaitForAssertion(() => Assert.Equal("Saisissez au moins un critère principal.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        Charge(ecran);
        Assert.False(Bouton(ecran, "Rechercher").HasAttribute("disabled"));
    }

    [Fact]
    public void Erreur_de_base_a_la_recherche_est_notifiee()
    {
        consultation.RechercherAsync(Arg.Any<CriteresDevis>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("SQL0913 : D5000F verrouillé"));
        var ecran = Rechercher(Render<ConsultationDevis>());

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message == "Recherche impossible : SQL0913 : D5000F verrouillé");
        Assert.Null(Etat.Lignes);
    }

    [Fact]
    public void Clic_sur_un_devis_le_selectionne_et_double_clic_ouvre_sa_fiche()
    {
        Resultat(Ligne(14119), Ligne(14120, version: 1, hypothese: 2));
        var ecran = Rechercher(Render<ConsultationDevis>());

        Clic(LigneDevis(ecran, "14120/1/2"));

        Assert.Equal(new CleDevis(14120, 1, 2, "C"), Etat.Selection);
        Assert.Contains("selection", LigneDevis(ecran, "14120/1/2").ClassName);
        Assert.False(Bouton(ecran, "Détail du devis").HasAttribute("disabled"));
        Assert.Equal("api/ventes/devis/14120/1/2/C/recapitulatif", ecran.Find("a.bouton-ancre").GetAttribute("href"));

        DoubleClic(LigneDevis(ecran, "14119/0/1"));
        Assert.Equal("ventes/devis/14119/0/1/C", Adresse);
        Assert.Equal(new CleDevis(14119, 0, 1, "C"), Etat.Selection);
    }

    [Fact]
    public void Menu_contextuel_ouvre_le_detail_du_devis_de_la_ligne()
    {
        Resultat(Ligne(14119), Ligne(14120));
        var ecran = Rechercher(Render<ConsultationDevis>());

        LigneDevis(ecran, "14120/0/1").ContextMenu();
        Traiter();
        Clic(ecran.FindAll("ul.menu-contextuel li").Single(li => li.TextContent.Contains("Détail du devis")));

        Assert.Equal("ventes/devis/14120/0/1/C", Adresse);
    }

    [Fact]
    public void Retour_de_la_fiche_retrouve_la_liste_et_la_selection_sans_nouvelle_recherche()
    {
        Etat.PreferencesListeAppliquees = true;
        Etat.Lignes = [Ligne(14119), Ligne(14120)];
        Etat.Selection = new CleDevis(14120, 0, 1, "C");

        var ecran = Render<ConsultationDevis>();

        consultation.DidNotReceive().RechercherAsync(Arg.Any<CriteresDevis>(), Arg.Any<CancellationToken>());
        Assert.Equal("2 devis", Texte(ecran.Find(".compteur")));
        Assert.Contains("selection", LigneDevis(ecran, "14120/0/1").ClassName);
    }

    [Fact]
    public void Saisie_modifier_ouvre_la_saisie_du_devis()
    {
        Resultat(Ligne(14119));
        var ecran = Rechercher(Render<ConsultationDevis>());
        Clic(LigneDevis(ecran, "14119/0/1"));

        Clic(Bouton(ecran, "Saisie…"));
        Clic(ecran.FindAll(".fenetre button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Equal("ventes/devis/14119/0/1/C/saisie", Adresse);
    }

    [Fact]
    public void Saisie_renouveler_un_devis_non_commande_est_refuse()
    {
        Resultat(Ligne(14119));
        var ecran = Rechercher(Render<ConsultationDevis>());
        Clic(LigneDevis(ecran, "14119/0/1"));
        Clic(Bouton(ecran, "Saisie…"));

        Clic(ecran.FindAll(".carte-saisie").Single(c => c.TextContent.Contains("Renouveler")));
        Clic(ecran.FindAll(".fenetre button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("n'est pas passé en commande : pas de renouvellement"));
        Assert.Equal("", Adresse);
    }

    [Fact]
    public void Saisie_copie_vers_un_autre_client_exige_le_client()
    {
        Resultat(Ligne(14119, enCommande: true));
        var ecran = Rechercher(Render<ConsultationDevis>());
        Clic(LigneDevis(ecran, "14119/0/1"));
        Clic(Bouton(ecran, "Saisie…"));

        Clic(ecran.FindAll(".carte-saisie").Single(c => c.TextContent.Contains("Copier")));
        Changer(ecran.FindAll("input[type=radio]").Single(r => r.ParentElement!.TextContent.Contains("Autre client")), true);
        Clic(ecran.FindAll(".fenetre button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Contains(Notifications.Liste, n => n.Message == "Copie vers un autre client : compte général et compte client obligatoires.");
        Assert.Equal("", Adresse);
    }

    [Fact]
    public void Ouverture_sur_un_client_lance_la_recherche_de_ce_client()
    {
        CriteresDevis? envoyes = null;
        consultation.RechercherAsync(Arg.Do<CriteresDevis>(c => envoyes = c), Arg.Any<CancellationToken>())
            .Returns(new ResultatRecherche<LigneListeDevis>([Ligne(14119)], false));
        Etat.Criteres.Prospect = 55;
        Services.GetRequiredService<NavigationManager>().NavigateTo("ventes/devis?gen=411100&cli=376");

        var ecran = Charge(Render<ConsultationDevis>());

        Assert.NotNull(envoyes);
        Assert.Equal((411100, 376, (int?)null), (envoyes!.CompteGeneral, envoyes.CompteClient, envoyes.Prospect));
        Assert.Equal("ventes/devis", Adresse);
        Assert.Equal("1 devis", Texte(ecran.Find(".compteur")));
    }

    // Recherche du haut (Portail-b) : avec « Devis types » comme filtre par défaut, la liste d'un client était refusée
    // (« Le client ne doit pas être renseigné pour les devis types »)
    [Fact]
    public void Ouverture_sur_un_client_ignore_le_filtre_par_defaut_devis_types()
    {
        preferencesLues = new PreferencesGrille();
        preferencesLues.Valeurs[EtatConsultationDevis.DefautTypeDevis] = "T";
        CriteresDevis? envoyes = null;
        consultation.RechercherAsync(Arg.Do<CriteresDevis>(c => envoyes = c), Arg.Any<CancellationToken>())
            .Returns(new ResultatRecherche<LigneListeDevis>([], false));
        Services.GetRequiredService<NavigationManager>().NavigateTo("ventes/devis?gen=411100&cli=376");

        Charge(Render<ConsultationDevis>());

        Assert.Equal("", envoyes?.TypeDevis);
    }

    [Fact]
    public void Client_de_la_session_ignore_le_filtre_par_defaut_devis_types()
    {
        utilisateur.LireAsync().Returns(new UtilisateurConnecte("CLI", 8, "Essai", 411100, 376));
        preferencesLues = new PreferencesGrille();
        preferencesLues.Valeurs[EtatConsultationDevis.DefautTypeDevis] = "T";

        var ecran = Render<ConsultationDevis>();

        ecran.WaitForAssertion(() => Assert.Equal(376, Etat.Criteres.CompteClient));
        Assert.Equal("", Etat.Criteres.TypeDevis);
    }

    [Fact]
    public void Filtre_par_defaut_devis_types_reste_applique_a_l_ouverture_normale()
    {
        preferencesLues = new PreferencesGrille();
        preferencesLues.Valeurs[EtatConsultationDevis.DefautTypeDevis] = "T";

        Render<ConsultationDevis>();

        Assert.Equal("T", Etat.Criteres.TypeDevis);
    }

    // ---------- Fiche ----------

    private static readonly CleDevis Cle = new(14119, 0, 1, "C");

    private static LigneOperation Operation(string libelle) =>
        new(NatureLigne.Ligne, libelle, 1, 1, "", 0, 0, 0, "", 0, 10m, 0, "");

    private static ElementDetail Element(int numero, string titre) =>
        new(numero, titre, $"Élément {numero}", [Operation("Roulage")], [], null, [], [], null, false);

    private static DetailDevis Detail(bool sousTraitance = false, bool frais = false) =>
        new(Cle, new EnteteDetailDevis(true, "411100 376", "CLARINS", "Dépliant", "3 volets", 1000, 2, "210 x 297", ""),
            [new OngletAtelier("Prépresse", [Operation("Calage")]), new OngletAtelier("Impression", [Operation("Roulage")])],
            [], [],
            sousTraitance ? [new LigneSousTraitance(NatureLigne.Ligne, "Dorure", 1000, 50, 0, 0, 50, 0, "")] : [],
            [],
            frais ? [new LigneFraisAnnexes("402172", "Palette", 1, 10, 0, 12)] : [],
            [Element(1, "1 · Couverture"), Element(2, "2 · Intérieur")]);

    private IRenderedComponent<FicheDevis> Fiche(CleDevis? cle = null)
    {
        var c = cle ?? Cle;
        return Charge(Render<FicheDevis>(p => p
            .Add(x => x.Numero, c.Numero).Add(x => x.Version, c.Version).Add(x => x.Hypothese, c.Hypothese).Add(x => x.TypeCout, c.TypeCout)));
    }

    private static List<string> Onglets(IRenderedComponent<FicheDevis> fiche) =>
        fiche.FindAll("nav.onglets button").Select(b => b.TextContent.Trim()).ToList();

    [Fact]
    public void Fiche_affiche_l_entete_et_les_onglets_par_atelier()
    {
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(Detail());

        var fiche = Fiche();

        Assert.Equal("14119/0/1", fiche.Find(".code-titre").TextContent);
        Assert.Contains("CLARINS", fiche.Find(".infos-devis").TextContent);
        // Sous-traitance et Frais annexes masqués quand ils sont vides (comme le WinDev)
        Assert.Equal(["Prépresse", "Impression", "Papier", "Matières", "Transport"], Onglets(fiche));
        Assert.Contains("actif", fiche.FindAll("nav.onglets button")[0].ClassName);
        Assert.Equal(Cle, Etat.Selection);
    }

    [Fact]
    public void Fiche_montre_sous_traitance_et_frais_quand_il_y_en_a()
    {
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(Detail(sousTraitance: true, frais: true));

        var fiche = Fiche();

        Assert.Equal(["Prépresse", "Impression", "Papier", "Matières", "Sous-traitance", "Transport", "Frais annexes"], Onglets(fiche));
    }

    [Fact]
    public void Fiche_par_element_un_onglet_par_element()
    {
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(Detail());
        var fiche = Fiche();

        Clic(Bouton(fiche, "Par élément"));

        Assert.Equal(["1 · Couverture", "2 · Intérieur", "Transport"], Onglets(fiche));
        Assert.Equal("E", Etat.VueDetail);
        Assert.Contains("Élément 1", fiche.Find(".description-element").TextContent);

        Clic(fiche.FindAll("nav.onglets button")[1]);
        Assert.Contains("Élément 2", fiche.Find(".description-element").TextContent);
    }

    [Fact]
    public void Fiche_ouvre_la_presentation_par_defaut_de_l_utilisateur()
    {
        preferencesLues = new PreferencesGrille();
        preferencesLues.Valeurs[EtatConsultationDevis.DefautDetail] = "E";
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(Detail());

        var fiche = Fiche();

        Assert.Equal(["1 · Couverture", "2 · Intérieur", "Transport"], Onglets(fiche));
    }

    // Revue du 09/11 (6) : un devis absent ouvert par lien direct ne doit pas devenir la sélection de la liste
    [Fact]
    public void Fiche_d_un_devis_absent_le_dit_sans_le_selectionner()
    {
        Etat.Selection = new CleDevis(14120, 0, 1, "C");
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns((DetailDevis?)null);

        var fiche = Fiche();

        Assert.Contains("n'existe pas ou ne vous est pas accessible", fiche.Find(".carte-message").TextContent);
        Assert.True(Bouton(fiche, "Texte libre").HasAttribute("disabled"));
        Assert.Equal(new CleDevis(14120, 0, 1, "C"), Etat.Selection);
    }

    [Fact]
    public void Fiche_d_un_devis_selectionne_puis_supprime_retire_la_selection()
    {
        Etat.Selection = Cle;
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns((DetailDevis?)null);

        Fiche();

        Assert.Null(Etat.Selection);
    }

    [Fact]
    public void Fiche_une_reponse_tardive_du_devis_precedent_est_ignoree()
    {
        var autre = new CleDevis(14120, 0, 1, "C");
        var lente = new TaskCompletionSource<DetailDevis?>();
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(lente.Task);
        consultation.LireDetailAsync(autre, Arg.Any<CancellationToken>()).Returns(Detail() with { Cle = autre });
        var fiche = Render<FicheDevis>(p => p.Add(x => x.Numero, Cle.Numero).Add(x => x.Version, 0).Add(x => x.Hypothese, 1).Add(x => x.TypeCout, "C"));

        fiche.Render(p => p.Add(x => x.Numero, autre.Numero));
        Charge(fiche);
        fiche.InvokeAsync(() => lente.SetResult(Detail()));
        Traiter();

        Assert.Equal("14120/0/1", fiche.Find(".code-titre").TextContent);
        Assert.Equal(autre, Etat.Selection);
    }

    [Fact]
    public void Fiche_erreur_de_lecture_notifiee()
    {
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("SQL0913"));

        var fiche = Fiche();

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message == "Lecture du devis impossible : SQL0913");
        Assert.Contains("n'existe pas", fiche.Find(".carte-message").TextContent);
    }

    // Décomposition validée en changeant d'unité (le mille → le tout) : la liste conservée prend les nouveaux prix,
    // l'unité et la valeur du devis
    [Fact]
    public void Fiche_decomposition_validee_met_a_jour_prix_unite_et_valeur_de_la_liste()
    {
        Etat.Lignes = [Ligne(14119), Ligne(14120)];
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(Detail());
        var zeros = Enumerable.Repeat(0, LimitesDecomposition.Chapitres).ToArray();
        var entete = new EnteteComplement(Cle, true, "411100 376", "CLARINS", "Dépliant", "");
        var donnees = new DecompositionDevis(entete, 120, "UM", [new UniteVente("UM", "Le mille", 1000)], [],
            [new LigneDecomposition(1, null, 0, NatureLigneDecomposition.Transport, "Transport", "",
                new CibleVentilation(TableVentilation.Transport, 0, [0]), 100, zeros, zeros)],
            new ParametresDecomposition("A", 1000, 100, 120, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), "empreinte");
        decomposition.LireAsync(Cle, Arg.Any<CancellationToken>()).Returns(donnees);
        decomposition.Calculer(Arg.Any<DecompositionDevis>(), Arg.Any<decimal>(), Arg.Any<string>())
            .Returns(ci => DecompositionDevisService.CalculerDecomposition(ci.Arg<DecompositionDevis>(), ci.ArgAt<decimal>(1), ci.ArgAt<string>(2)));
        decomposition.Controler(Arg.Any<IEnumerable<VentilationLigne>>()).Returns((ErreurDecomposition?)null);
        decomposition.ValiderAsync(Cle, Arg.Any<SaisieDecomposition>(), Arg.Any<CancellationToken>())
            .Returns(new PrixDevis(95m, 105m, 450m, 999999999, 450m));
        var fiche = Fiche();

        Clic(Bouton(fiche, "Décomposition"));
        fiche.WaitForAssertion(() => Assert.NotEmpty(fiche.FindAll(".fenetre button")));
        Clic(fiche.FindAll("button").Single(b => b.TextContent.Trim() == "Valider"));

        fiche.WaitForAssertion(() => Assert.Equal(450m, Etat.Lignes![0].PvRemis));
        var l = Etat.Lignes![0];
        Assert.Equal((95m, 105m, 999999999, 450m), (l.PvMini, l.PvConseille, l.Tnum, l.ValeurDevis));
        Assert.Equal(Ligne(14120), Etat.Lignes[1]);   // autre devis inchangé
    }

    [Fact]
    public void Fiche_retour_a_la_liste()
    {
        consultation.LireDetailAsync(Cle, Arg.Any<CancellationToken>()).Returns(Detail());
        var fiche = Fiche();

        Clic(Bouton(fiche, "← Liste des devis"));

        Assert.Equal("ventes/devis", Adresse);
    }
}
