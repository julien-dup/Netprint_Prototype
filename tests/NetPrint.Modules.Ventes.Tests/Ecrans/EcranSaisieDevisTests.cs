using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Page de saisie d'un devis et fenêtre « Nouveau devis » : ouverture (devis absent, refus, verrou d'un autre), modification
// et annulation, enregistrement (confirmation, état « en cours », refus, erreur, création d'une copie), retour (confirmation,
// libération du verrou). La session de saisie est construite en mémoire (devis d'essai calculé par le vrai moteur) ; le
// service de saisie (base, verrou PRTLCK) est simulé.
public sealed class EcranSaisieDevisTests : ContexteEcran
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");
    private readonly SaisieDevisSimulee saisie = new();

    public EcranSaisieDevisTests()
    {
        Services.AddSingleton<ISaisieDevis>(saisie);
        // Fenêtre « Nouveau devis » : compte général de la session (recette du 01/12)
        var utilisateur = NSubstitute.Substitute.For<NetPrint.Socle.Session.IUtilisateurCourant>();
        NSubstitute.SubstituteExtensions.Returns(utilisateur.LireAsync(),
            Task.FromResult(new NetPrint.Socle.Session.UtilisateurConnecte("DLP", 8, "PRINTOR", 411000, 0)));
        Services.AddSingleton(utilisateur);
        Services.AddScoped<EtatConsultationDevis>();
        Services.AddSingleton<NetPrint.Web.Commun.ISourceGlossaire, GlossaireDevis>();
        Services.AddSingleton<NetPrint.Web.Commun.Glossaire>();
    }

    // ---------- Devis d'essai ----------

    // Référentiel minimal : représentant 12, fabricant LE, unité « le mille », méthode de calcul A
    private static ReferentielDevis Referentiel()
    {
        var r = new ReferentielDevis(8)
        {
            Entete = new ReferentielEntete(new Dictionary<int, RepresentantDevis> { [12] = new(12, "DUPONT", 0, 0) },
                new Dictionary<string, string> { ["LE"] = "LEN" }, new Dictionary<string, string>()),
            UnitesVente = [new Moteur.Modele.UniteVente { Id = "UM", Designation = "Le mille", DiviseurQuantite = 1000 }],
        };
        r.Parametre.MethodeCoefficient = "A";
        return r;
    }

    // Devis à enlever : en-tête complet, enregistrable dès qu'une zone change ; « elements » éléments d'essai (aucun par défaut) ;
    // « preparer » complète le devis et le référentiel avant l'ouverture (machine, lignes de fabrication…)
    internal static SessionSaisieDevis Session(CleDevis? cle = null, ModeSaisie mode = ModeSaisie.Modifier, bool verrou = true,
        string? detenteur = null, int elements = 0, Action<Devis, ReferentielDevis>? preparer = null, bool complet = true,
        IReadOnlyList<ContactClient>? contacts = null, bool enCommande = false, bool avecElementVierge = false)
    {
        var devis = new Devis
        {
            Quantite = 1000, Designation = "Dépliant", Option1 = "N", representant = new Representant(12, "DUPONT"),
            InitialeAgentTech = "LE", formatFini = new FormatFini(210, 297), enlevementAlivrer = "E",
            uniteVente = new Moteur.Modele.UniteVente { Id = "UM", Designation = "Le mille", DiviseurQuantite = 1000 },
        };
        // Éléments d'essai : format fini du devis, sans papier, ni machine, ni ligne de fabrication
        for (var i = 1; i <= elements; i++)
        {
            var e = new ElementDevis(devis, i, i == 1 ? "Couverture" : $"Intérieur {i}") { ElementsIdentiques = 1, Pages = 4, FondPerdu = "N" };
            e.formatFini = new FormatFini(210, 297);
            devis.Elements.Add(e);
        }
        devis.NombreCahiers = elements;
        var referentiel = Referentiel();
        preparer?.Invoke(devis, referentiel);
        // Règle « au moins un élément complété » (une ligne de fabrication valorisée) : sans ligne de fabrication, une ligne de
        // façonnage valorisée dans le premier élément (élément 1 « Complet » s'il n'y en a pas), pour que le devis reste enregistrable
        if (complet && !devis.Elements.Any(x => x.LignesImpression.Count > 0 || x.EtapesProcess.Count > 0))
        {
            var e = devis.Elements.FirstOrDefault();
            if (e is null)
            {
                e = new ElementDevis(devis, 1, "Complet") { ElementsIdentiques = 1, Pages = 4, FondPerdu = "N", SansImpression = true };
                e.formatFini = new FormatFini(210, 297);
                devis.Elements.Add(e);
                devis.NombreCahiers = 1;
            }
            var etape = new EtapeProcess(e) { Ordre = 1, Etape = "FAC" };
            var rub = new RubriqueChoisie(etape) { DetailAConstituer = false };
            rub.LignesFabrication.Add(new LigneFabricationOperation(e)
            {
                regle = new RegleCalcul { Id = "RO", typeBase = TypeBase.Exemplaires, UtilisationNombre = true, UtilisationCadence = true },
                operationMachine = new OperationMachine
                {
                    section = new Section { Id = "FAC", Nom = "Façonnage", Atelier = "F" }, Operation = 1, Nom = "Massicot",
                    TypeFrais = OperationMachine.FraisProportionnel, TauxHoraireMachine = 100, CadenceStandard = 1000,
                },
                Nombre = 1, Cadence = 1000, NumeroLigne = 1,
            });
            etape.RubriquesChoisies.Add(rub);
            e.EtapesProcess.Add(etape);
        }
        var enregistre = new ValeursEnregistreesDevis(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], [],
            Taux: new TauxPiedEnregistres(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        var c = cle ?? Cle;
        return new SessionSaisieDevis(c, new EnteteComplement(c, true, "411100 376", "CLARINS", "Dépliant", ""),
            // Fiche du client (copie, création) : mêmes représentant, fabricant et quantité juste que le devis
            new DevisCharge(devis, enregistre, [])
            {
                DefautsClient = new DefautsEnteteClient(false, 12, 0, "LE", "N"), Contacts = contacts ?? [],
                // Élément vierge du type de produit (ajout d'un élément, F6 de DEV100) : sans papier ni machine
                DefautsTypeProduit = avecElementVierge ? new DefautsTypeProduit() : null,
                ElementVierge = avecElementVierge
                    ? new ElementDevis(devis, 0, "") { ElementsIdentiques = 1, Pages = 4, FondPerdu = "N", formatFini = new FormatFini(210, 297) }
                    : null,
            }, referentiel, mode)
        {
            Societe = 8, Profil = "DLP", Empreinte = "E", VerrouDetenu = verrou, DetenteurVerrou = detenteur, EnCommande = enCommande,
        };
    }

    // ---------- Aides ----------

    private static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private IRenderedComponent<PageSaisieDevis> Page(string? requete = null, CleDevis? cle = null)
    {
        var c = cle ?? Cle;
        if (requete is not null)
            Services.GetRequiredService<NavigationManager>().NavigateTo($"ventes/devis/{c.Numero}/{c.Version}/{c.Hypothese}/{c.TypeCout}/saisie?{requete}");
        var page = Render<PageSaisieDevis>(p => p
            .Add(x => x.Numero, c.Numero).Add(x => x.Version, c.Version).Add(x => x.Hypothese, c.Hypothese).Add(x => x.TypeCout, c.TypeCout));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".chargement")));
        return page;
    }

    // Adresse avant toute navigation de la page (la requête de l'ouverture, ou la racine)
    private string AdresseDepart(string? requete = null) =>
        requete is null ? "" : $"ventes/devis/{Cle.Numero}/{Cle.Version}/{Cle.Hypothese}/{Cle.TypeCout}/saisie?{requete}";

    private void ModifierQuantite(IRenderedComponent<PageSaisieDevis> page, int quantite) =>
        Changer(page.Find(".prix-quantite input"), quantite.ToString());

    private static string Modifications(IRenderedComponent<PageSaisieDevis> page) =>
        page.Find("fieldset.barre-outils .aide").TextContent.Trim();

    private async Task Repondre<T>(IRenderedComponent<T> ecran, bool ok) where T : IComponent
    {
        ecran.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await ecran.InvokeAsync(() => Dialogues.Repondre(ok));
        Traiter();
    }

    // ---------- Ouverture ----------

    [Fact]
    public void Ouverture_en_saisie_sans_modification()
    {
        var page = Page();

        Assert.Equal([$"Ouvrir {Cle.Libelle} Modifier"], saisie.Appels);
        Assert.Contains("En saisie", page.Find(".badge-saisie").TextContent);
        Assert.Equal("Aucune modification", Modifications(page));
        var enregistrer = Bouton(page, "Enregistrer");
        Assert.True(enregistrer.HasAttribute("disabled"));
        Assert.Equal("Aucune modification à enregistrer", enregistrer.GetAttribute("title"));
        Assert.True(Bouton(page, "Annuler les modifications").HasAttribute("disabled"));
    }

    // Règle de David (13/11) : au moins un élément complété, c'est-à-dire une ligne de fabrication valorisée
    [Fact]
    public void Enregistrement_refuse_sans_ligne_de_fabrication_valorisee()
    {
        var sansLigne = Session(mode: ModeSaisie.Copie, complet: false, elements: 1);
        sansLigne.ModifierQuantite(2000);
        Assert.Equal($"Éléments : {SessionSaisieDevis.ElementCompleteManquant}", sansLigne.RaisonNonEnregistrable);

        // Devis existant déjà sans ligne valorisée à l'ouverture (forfait, devis repris) : sa modification reste possible
        var existant = Session(complet: false, elements: 1);
        existant.ModifierQuantite(2000);
        Assert.Null(existant.RaisonNonEnregistrable);

        // Ligne présente mais non valorisée (opération absente du paramétrage) : toujours refusé
        var nonValorisee = Session(mode: ModeSaisie.Copie, complet: false, elements: 1, preparer: (d, _) =>
        {
            var e = d.Elements[0];
            var etape = new EtapeProcess(e) { Ordre = 1, Etape = "FAC" };
            var rub = new RubriqueChoisie(etape) { DetailAConstituer = false };
            rub.LignesFabrication.Add(new LigneFabricationOperation(e) { regle = new RegleCalcul { Id = "RO", typeBase = TypeBase.Exemplaires, UtilisationNombre = true }, NumeroLigne = 1 });
            etape.RubriquesChoisies.Add(rub);
            e.EtapesProcess.Add(etape);
        });
        nonValorisee.ModifierQuantite(2000);
        Assert.Contains(SessionSaisieDevis.ElementCompleteManquant, nonValorisee.RaisonNonEnregistrable);

        var complet = Session();
        complet.ModifierQuantite(2000);
        Assert.Null(complet.RaisonNonEnregistrable);
    }

    [Fact]
    public void Devis_absent_ou_inaccessible()
    {
        saisie.Ouvrir = (_, _, _) => null;

        var page = Page();

        Assert.Contains("Le devis 14119/0/1 n'existe pas ou ne vous est pas accessible.", page.Markup);
        Assert.Empty(page.FindAll(".bandeau-prix"));
    }

    [Fact]
    public void Saisie_refusee_affiche_le_message_du_service()
    {
        saisie.Ouvrir = (_, _, _) => throw new InvalidOperationException("Hypothèse 9 atteinte : nouvelle hypothèse impossible.");

        var page = Page("mode=hypothese");

        Assert.Equal("⚠ Hypothèse 9 atteinte : nouvelle hypothèse impossible.", page.Find("p.erreur").TextContent.Trim());
        Assert.Equal([$"Ouvrir {Cle.Libelle} Hypothese"], saisie.Appels);
    }

    [Fact]
    public void Erreur_de_base_a_l_ouverture()
    {
        saisie.Ouvrir = (_, _, _) => throw new TimeoutException("délai dépassé");

        var page = Page();

        Assert.Equal("⚠ L'ouverture du devis a échoué : délai dépassé", page.Find("p.erreur").TextContent.Trim());
    }

    [Fact]
    public void Devis_verrouille_par_un_autre_simulation_seulement()
    {
        saisie.Ouvrir = (c, m, _) => Session(c, m, verrou: false, detenteur: "JULIEN");

        var page = Page();

        Assert.Equal("Simulation", page.Find(".badge-simulation").TextContent.Trim());
        Assert.Contains("en cours de modification par JULIEN", page.Find(".alerte-verrou").TextContent);
        ModifierQuantite(page, 2000);
        Assert.Equal("1 modification(s)", Modifications(page));
        Assert.True(Bouton(page, "Enregistrer").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Devis_verrouille_par_un_autre_son_verrou_n_est_pas_libere()
    {
        saisie.Ouvrir = (c, m, _) => Session(c, m, verrou: false, detenteur: "JULIEN");
        Page();

        await DisposeComponentsAsync();

        Assert.DoesNotContain($"Liberer {Cle.Libelle}", saisie.Appels);
    }

    [Fact]
    public void Copie_vers_un_autre_client_transmise_au_service()
    {
        var page = Page("mode=copie&dest=C&gen=411100&cli=20");

        Assert.Equal([$"Ouvrir {Cle.Libelle} Copie C 411100/20/0", "NumeroProvisoire"], saisie.Appels);
        Assert.Contains("Copie du devis 14119/0/1", page.Find(".badge-saisie").TextContent);
        Assert.NotNull(Bouton(page, "Créer la copie"));
    }

    [Fact]
    public void Chaque_onglet_s_affiche()
    {
        var page = Page();

        foreach (var titre in new[] { "Éléments", "Fabrication", "Livraison", "Récap", "En-tête" })
        {
            Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith(titre, StringComparison.Ordinal)));
            Assert.StartsWith(titre, page.Find("nav.onglets button.actif").TextContent.Trim());
        }
        Assert.Empty(page.FindAll("p.erreur"));
    }

    // ---------- Modification et annulation ----------

    [Fact]
    public async Task Modifier_la_quantite_puis_annuler()
    {
        var page = Page();

        ModifierQuantite(page, 2000);
        Assert.Equal("1 modification(s)", Modifications(page));
        Assert.Contains("modifie", page.Find(".prix-quantite").ClassName);
        Assert.False(Bouton(page, "Enregistrer").HasAttribute("disabled"));

        Clic(Bouton(page, "Annuler les modifications"));
        await Repondre(page, false);
        Assert.Equal("1 modification(s)", Modifications(page));

        Clic(Bouton(page, "Annuler les modifications"));
        await Repondre(page, true);
        Assert.Equal("Aucune modification", Modifications(page));
        Assert.Equal("1000", page.Find(".prix-quantite input").GetAttribute("value"));
    }

    // Recette du 27/11 : outil de l'élément (D6001C) et texte technique du devis (D50002) saisis, puis annulés
    [Fact]
    public async Task Outil_et_texte_technique_modifies_puis_annules()
    {
        var page = Page();   // ouverte sur l'onglet En-tête

        Changer(page.Find("input[data-colonne='D50002.DETXT1']"), "VERNIS SELECTIF");
        Assert.Contains("modifie", page.Find("input[data-colonne='D50002.DETXT1']").ParentElement!.ClassName);

        Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith("Éléments", StringComparison.Ordinal)));
        Changer(page.Find("input[data-colonne='D6001C.DDNOUT']"), "1234");
        Assert.Equal("1234", page.Find("input[data-colonne='D6001C.DDNOUT']").GetAttribute("value"));
        Assert.Contains("modifie", page.Find("input[data-colonne='D6001C.DDNOUT']").ParentElement!.ClassName);
        Assert.Equal("2 modification(s)", Modifications(page));

        Clic(Bouton(page, "Annuler les modifications"));
        await Repondre(page, true);
        Assert.Equal("Aucune modification", Modifications(page));
        Assert.Equal("", page.Find("input[data-colonne='D6001C.DDNOUT']").GetAttribute("value"));
    }

    // ---------- Guide création (30/11) ----------

    [Fact]
    public void Guide_absent_en_modification()
    {
        var page = Page();
        Assert.Empty(page.FindAll("button.bouton-guide"));
    }

    [Fact]
    public void Guide_ferme_a_l_ouverture_puis_ouvert_et_ferme_par_son_bouton()
    {
        var page = Page("mode=copie");   // création d'un devis
        Assert.Empty(page.FindAll(".fenetre-guide"));

        Clic(page.Find("button.bouton-guide"));
        Assert.Single(page.FindAll(".fenetre-guide"));
        Assert.StartsWith("Étape 1 sur", page.Find(".fenetre-guide header .aide").TextContent.Trim());
        Assert.Equal("Guide création", page.Find(".fenetre-guide header strong").TextContent.Trim());

        // « Toutes les étapes » : ce qui est complété ; une étape choisie s'affiche, « Étape en cours » y ramène
        Clic(page.FindAll(".fenetre-guide .lien-guide").Single(b => b.TextContent.Contains("Toutes les étapes")));
        var etapes = page.FindAll(".fenetre-guide .etapes-guide button");
        Assert.Equal("Client, produit et quantité", etapes[0].QuerySelectorAll("span")[1].TextContent.Trim());
        Clic(page.FindAll(".fenetre-guide .etapes-guide button").Single(b => b.TextContent.Contains("Livraison")));
        Assert.Equal("Livraison", page.Find(".fenetre-guide .titre-etape-guide").TextContent.Trim());
        Clic(page.FindAll(".fenetre-guide .lien-guide").Single(b => b.TextContent.Contains("Étape en cours")));
        Assert.Equal("Client, produit et quantité", page.Find(".fenetre-guide .titre-etape-guide").TextContent.Trim());

        Clic(page.Find(".fenetre-guide .fermer-guide"));
        Assert.Empty(page.FindAll(".fenetre-guide"));
    }

    [Fact]
    public void Guide_montre_l_etape_en_cours_et_sa_ligne_surligne_la_zone()
    {
        var page = Page("mode=copie");   // création d'un devis, onglet En-tête
        Changer(page.Find("input[data-colonne='D5000F.DEDES1']"), "");
        Clic(page.Find("button.bouton-guide"));

        Assert.Equal("Client, produit et quantité", page.Find(".fenetre-guide .titre-etape-guide").TextContent.Trim());
        var ligne = page.FindAll(".fenetre-guide button.ligne-guide").Single(b => b.TextContent.Contains("Désignation obligatoire (1005)"));
        Assert.Equal("✕", ligne.QuerySelector(".icone-ligne")!.TextContent.Trim());

        Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith("Livraison", StringComparison.Ordinal)));
        Clic(page.FindAll(".fenetre-guide button.ligne-guide").Single(b => b.TextContent.Contains("(1005)")));
        Assert.StartsWith("En-tête", page.Find("nav.onglets button.actif").TextContent.Trim());
        var appel = JSInterop.Invocations.Last(x => x.Identifier == "netprintSurligner");
        Assert.Equal(new[] { ".champ-saisie [data-colonne='D5000F.DEDES1']" }, (IReadOnlyList<string>)appel.Arguments[0]!);

        // Désignation ressaisie : l'en-tête reste l'étape en cours tant que ses points (date, étude) ne sont pas vus
        Changer(page.Find("input[data-colonne='D5000F.DEDES1']"), "Dépliant");
        Assert.Equal("Client, produit et quantité", page.Find(".fenetre-guide .titre-etape-guide").TextContent.Trim());
        Assert.DoesNotContain(page.FindAll(".fenetre-guide button.ligne-guide"), b => b.TextContent.Contains("(1005)"));
        Assert.Equal(2, page.FindAll(".fenetre-guide .vu-guide input").Count);   // date de la demande, n° d'étude
        Changer(page.FindAll(".fenetre-guide .vu-guide input")[0], true);
        Changer(page.FindAll(".fenetre-guide .vu-guide input")[1], true);
        Assert.NotEqual("Client, produit et quantité", page.FindAll(".fenetre-guide .titre-etape-guide").FirstOrDefault()?.TextContent.Trim());
    }

    // Règle « au moins une ligne valorisée » : le guide dit, élément par élément, s'il manque des lignes
    [Fact]
    public void Guide_fabrication_element_sans_ligne()
    {
        var session = Session(mode: ModeSaisie.Creation, elements: 1, complet: false);

        var fabrication = ResteAFaireDevis.Etapes(session, recapConsulte: true).Single(x => x.Onglet == ResteAFaireDevis.OngletFabrication);

        Assert.Equal(EtatEtape.AFaire, fabrication.Etat);
        var ligne = Assert.Single(fabrication.Lignes, l => l.Texte.StartsWith("Élément 1 · Couverture : aucune ligne de fabrication", StringComparison.Ordinal));
        Assert.Same(session.Devis.Elements[0], ligne.Element);
        Assert.Contains(fabrication.Lignes, l => l.Cle == "element1.rubriques" && l.Obligatoire);
    }

    // Retours de Dennis du 30/11 : points de l'élément ; « O » à renseigner et vu, « N » vu seulement
    [Fact]
    public void Guide_points_de_l_element()
    {
        var session = Session(mode: ModeSaisie.Creation, elements: 1);
        var e = session.Devis.Elements[0];
        e.SansImpression = false;
        e.CouleursRecto = 0;
        var vus = new HashSet<string> { "element1.recto", "element1.forme" };

        var etape = ResteAFaireDevis.Etapes(session, recapConsulte: true, vus).Single(x => x.Onglet == ResteAFaireDevis.OngletElements);

        LigneGuide Point(string cle) => etape.Lignes.Single(l => l.Cle == cle);
        Assert.Equal(EtatEtape.AFaire, Point("element1.recto").Etat);       // O vu mais non renseigné
        Assert.Equal(EtatEtape.AVerifier, Point("element1.poses").Etat);    // O calculé, pas encore vu
        Assert.Equal(EtatEtape.Fait, Point("element1.forme").Etat);         // N vu, sans valeur
        Assert.Equal(EtatEtape.AVerifier, Point("element1.machine").Etat);  // N pas encore vu

        e.CouleursRecto = 4;
        etape = ResteAFaireDevis.Etapes(session, recapConsulte: true, vus).Single(x => x.Onglet == ResteAFaireDevis.OngletElements);
        Assert.Equal(EtatEtape.Fait, Point("element1.recto").Etat);
    }

    [Theory]
    [InlineData("Quantité devisée obligatoire (528)", ".prix-quantite", null)]
    [InlineData("Fabricant obligatoire (520)", null, "Fabricant")]
    [InlineData("Sens d'enroulement : 1 à 8 (071)", null, "Sens d'enroulement")]
    [InlineData("Votre profil ne peut faire des devis que pour le représentant 12", null, "Représentant")]
    [InlineData("Message sans zone (9999)", null, null)]
    public void Guide_zones_des_controles_de_l_en_tete(string message, string? selecteur, string? libelle)
    {
        var zones = ResteAFaireDevis.ZonesEntete(message);
        Assert.Equal(selecteur is null ? Array.Empty<string>() : new[] { selecteur }, zones.Selecteurs);
        Assert.Equal(libelle is null ? Array.Empty<string>() : new[] { libelle }, zones.Libelles);
    }

    // ---------- Enregistrement ----------

    [Fact]
    public async Task Enregistrer_demande_confirmation_puis_ouvre_la_fiche()
    {
        var retenue = new TaskCompletionSource();
        saisie.Retenue = retenue;
        var page = Page();
        ModifierQuantite(page, 2000);

        Clic(Bouton(page, "Enregistrer"));
        page.WaitForAssertion(() => Assert.StartsWith("Enregistrer le devis 14119/0/1 ?", Dialogues.Courante?.Message));
        await Repondre(page, true);

        // Pendant l'écriture : bouton grisé, libellé « Enregistrement… »
        page.WaitForAssertion(() => Assert.True(Bouton(page, "Enregistrement…").HasAttribute("disabled")));

        await page.InvokeAsync(() => retenue.SetResult());
        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && n.Message == "Devis 14119/0/1 enregistré.");
        Assert.Contains($"Enregistrer {Cle.Libelle}", saisie.Appels);
        // Verrou libéré par l'enregistrement lui-même : rien à libérer en quittant la page
        await DisposeComponentsAsync();
        Assert.DoesNotContain($"Liberer {Cle.Libelle}", saisie.Appels);
    }

    [Fact]
    public async Task Enregistrer_confirmation_refusee_n_ecrit_rien()
    {
        var page = Page();
        ModifierQuantite(page, 2000);

        Clic(Bouton(page, "Enregistrer"));
        await Repondre(page, false);

        Assert.DoesNotContain(saisie.Appels, a => a.StartsWith("Enregistrer"));
        Assert.Equal(AdresseDepart(), Adresse);
    }

    [Fact]
    public async Task Enregistrement_refuse_par_le_service_reste_sur_la_saisie()
    {
        saisie.Enregistrer = _ => "Le devis a été modifié par ailleurs depuis l'ouverture de la saisie : rien n'a été écrit.";
        var page = Page();
        ModifierQuantite(page, 2000);

        Clic(Bouton(page, "Enregistrer"));
        await Repondre(page, true);

        page.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("modifié par ailleurs")));
        Assert.Equal(AdresseDepart(), Adresse);
        Assert.False(Bouton(page, "Enregistrer").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Erreur_a_l_enregistrement_rien_n_est_ecrit()
    {
        saisie.Enregistrer = _ => throw new InvalidOperationException("SQL0913");
        var page = Page();
        ModifierQuantite(page, 2000);

        Clic(Bouton(page, "Enregistrer"));
        await Repondre(page, true);

        page.WaitForAssertion(() => Assert.Contains(Notifications.Liste,
            n => n.Genre == "erreur" && n.Message == "L'enregistrement a échoué, rien n'a été écrit : SQL0913"));
        Assert.Equal(AdresseDepart(), Adresse);
    }

    [Fact]
    public async Task Creer_la_copie_ouvre_le_nouveau_devis()
    {
        var creee = new CleDevis(15001, 0, 1, "C");
        saisie.Enregistrer = s => { s.CleCreee = creee; return null; };
        var page = Page("mode=copie");

        Clic(Bouton(page, "Créer la copie"));
        page.WaitForAssertion(() => Assert.StartsWith("Créer la copie du devis 14119/0/1", Dialogues.Courante?.Message));
        await Repondre(page, true);

        page.WaitForAssertion(() => Assert.Equal("ventes/devis/15001/0/1/C", Adresse));
        Assert.Contains(Notifications.Liste, n => n.Message == "Devis 15001/0/1 créé.");
    }

    // ---------- Retour et libération du verrou ----------

    [Fact]
    public void Retour_sans_modification_libere_le_verrou()
    {
        var page = Page();

        Clic(Bouton(page, "← Fiche du devis"));

        Assert.Null(Dialogues.Courante);
        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
        Assert.Single(saisie.Appels, $"Liberer {Cle.Libelle}");
    }

    [Fact]
    public async Task Retour_avec_modifications_demande_confirmation()
    {
        var page = Page();
        ModifierQuantite(page, 2000);

        Clic(Bouton(page, "← Fiche du devis"));
        Assert.Equal("Les modifications ne sont pas enregistrées. Quitter la saisie ?", Dialogues.Courante?.Message);
        await Repondre(page, false);
        Assert.DoesNotContain($"Liberer {Cle.Libelle}", saisie.Appels);
        Assert.Equal(AdresseDepart(), Adresse);

        Clic(Bouton(page, "← Fiche du devis"));
        await Repondre(page, true);
        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
        Assert.Contains($"Liberer {Cle.Libelle}", saisie.Appels);
    }

    [Fact]
    public async Task Retour_d_une_copie_non_creee_demande_confirmation()
    {
        var page = Page("mode=copie");

        Clic(Bouton(page, "← Fiche du devis"));

        Assert.Equal("Le devis n'a pas été créé. Quitter sans le créer ?", Dialogues.Courante?.Message);
        await Repondre(page, true);
        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
    }

    [Fact]
    public void Retour_quand_la_liberation_du_verrou_echoue()
    {
        saisie.Liberer = _ => throw new InvalidOperationException("base indisponible");
        var page = Page();

        Clic(Bouton(page, "← Fiche du devis"));

        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message == "Verrou du devis non libéré : base indisponible");
    }

    // La réactualisation enregistre le devis lui-même : pas de « devis non créé » au retour
    [Fact]
    public void Retour_d_une_reactualisation_sans_modification()
    {
        var page = Page("mode=reactualisation");

        Clic(Bouton(page, "← Fiche du devis"));

        Assert.Null(Dialogues.Courante);
        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
    }

    [Fact]
    public async Task Fermeture_de_la_page_libere_le_verrou()
    {
        Page();

        await DisposeComponentsAsync();

        Assert.Contains($"Liberer {Cle.Libelle}", saisie.Appels);
    }

    [Fact]
    public async Task Erreur_a_la_liberation_du_verrou_a_la_fermeture_ignoree()
    {
        saisie.Liberer = _ => throw new InvalidOperationException("base indisponible");
        Page();

        await DisposeComponentsAsync();

        Assert.Contains($"Liberer {Cle.Libelle}", saisie.Appels);
    }

    // ---------- Fenêtre « Nouveau devis » ----------

    private IRenderedComponent<FenetreNouveauDevis> NouveauDevis() => Render<FenetreNouveauDevis>();

    [Fact]
    public void Nouveau_devis_compte_general_de_la_session_prepositionne()
    {
        var f = NouveauDevis();
        Assert.Equal("411000", f.FindAll("input[title='Compte général']")[0].GetAttribute("value"));
        Assert.True(string.IsNullOrEmpty(f.FindAll("input[title='Compte client (auxiliaire)']")[0].GetAttribute("value")));
    }

    [Fact]
    public void Nouveau_devis_erreurs_du_controle_affichees()
    {
        saisie.Controler = _ => (["Catégorie obligatoire (1003)", "Client 411100 20 inconnu"], []);
        var f = NouveauDevis();

        Soumettre(f.Find("form"));

        f.WaitForAssertion(() => Assert.Equal("⚠ Catégorie obligatoire (1003) · Client 411100 20 inconnu", f.Find("p.erreur").TextContent.Trim()));
        Assert.Equal(AdresseDepart(), Adresse);
    }

    [Fact]
    public void Nouveau_devis_ouvre_la_saisie_avec_l_ecran_0()
    {
        DemandeCreation? demande = null;
        saisie.Controler = d => { demande = d; return ([], []); };
        var f = NouveauDevis();

        Changer(f.FindAll("input[title='Compte général']")[0], "411100");
        Changer(f.FindAll("input[title='Compte client (auxiliaire)']")[0], "376");
        Changer(f.Find("input[maxlength='2']"), "de");
        Soumettre(f.Find("form"));

        f.WaitForAssertion(() => Assert.StartsWith("ventes/devis/nouveau?type=C&cat=DE&scat=&date=", Adresse));
        Assert.EndsWith("&gen=411100&cli=376", Adresse);
        Assert.Equal(("C", 411100, 376, "DE"), (demande!.TypeCout, demande.General, demande.Client, demande.Categorie));
    }

    [Fact]
    public async Task Nouveau_devis_avertissement_a_confirmer()
    {
        saisie.Controler = _ => ([], ["Client en qualité 2 (à surveiller)"]);
        var f = NouveauDevis();

        Soumettre(f.Find("form"));
        f.WaitForAssertion(() => Assert.Equal("Client en qualité 2 (à surveiller). Continuer quand même ?", Dialogues.Courante?.Message));
        await Repondre(f, false);

        Assert.Equal(AdresseDepart(), Adresse);
        Assert.False(f.Find("button[type=submit]").HasAttribute("disabled"));
    }

    [Fact]
    public void Nouveau_devis_depuis_un_modele_exige_le_modele()
    {
        var f = NouveauDevis();

        Changer(f.Find("select"), "M");
        Soumettre(f.Find("form"));

        Assert.Equal("⚠ N° de modèle obligatoire", f.Find("p.erreur").TextContent.Trim());
        Assert.Empty(saisie.Appels);
    }

    [Fact]
    public void Nouveau_devis_erreur_de_base_au_controle()
    {
        saisie.Controler = _ => throw new InvalidOperationException("SQL0913");
        var f = NouveauDevis();

        Soumettre(f.Find("form"));

        f.WaitForAssertion(() => Assert.Equal("⚠ Contrôle impossible : SQL0913", f.Find("p.erreur").TextContent.Trim()));
    }

    // ---------- Forçage d'un devis passé en commande (retour de Dennis du 24/11) ----------

    [Fact]
    public async Task Devis_en_commande_se_modifie_par_forcage_apres_confirmation()
    {
        saisie.Ouvrir = (c, m, _) => Session(c, m, verrou: false, enCommande: true);
        var page = Page();
        Assert.Contains("modification refusée", page.Find(".alerte-verrou").TextContent);

        Clic(Bouton(page, "Forcer la modification"));
        await Repondre(page, ok: true);

        page.WaitForAssertion(() => Assert.Contains($"Ouvrir {Cle.Libelle} Modifier forcé", saisie.Appels));
    }

    [Fact]
    public async Task Forcage_annule_ne_rouvre_pas_le_devis()
    {
        saisie.Ouvrir = (c, m, _) => Session(c, m, verrou: false, enCommande: true);
        var page = Page();

        Clic(Bouton(page, "Forcer la modification"));
        await Repondre(page, ok: false);

        Assert.DoesNotContain(saisie.Appels, a => a.EndsWith("forcé", StringComparison.Ordinal));
    }

    [Fact]
    public void Devis_ordinaire_sans_bouton_de_forcage()
    {
        var page = Page();
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Forcer la modification"));
    }
}

// Service de saisie simulé : ouvre la session d'essai, note les appels ; un enregistrement peut être retenu jusqu'à ce que le
// test le libère (état « en cours » de la page). Les autres lectures ne sont pas utilisées par ces tests.
internal sealed class SaisieDevisSimulee : ISaisieDevis
{
    public Func<CleDevis, ModeSaisie, DestinationCopie?, SessionSaisieDevis?> Ouvrir { get; set; } =
        (c, m, _) => EcranSaisieDevisTests.Session(c, m);
    public Func<SessionSaisieDevis, string?> Enregistrer { get; set; } = _ => null;
    public Action<SessionSaisieDevis> Liberer { get; set; } = _ => { };
    public Func<DemandeCreation, (IReadOnlyList<string>, IReadOnlyList<string>)> Controler { get; set; } = _ => ([], []);
    public Func<DemandeCreation, SessionSaisieDevis> OuvrirCreation { get; set; } =
        _ => EcranSaisieDevisTests.Session(new CleDevis(0, 0, 1, "C"), ModeSaisie.Creation);
    public Func<IReadOnlyList<LigneFrais>, string?> AppliquerFrais { get; set; } = _ => null;
    public Func<CoefficientsPrix> CoefficientsCategorie { get; set; } = () => CoefficientsPrix.Vide;
    // Lecture de l'étude (ETU010E) : null = inconnue
    public Func<int, EtudeDevis?> Etude { get; set; } = _ => new EtudeDevis(0, "");
    // Lecture d'une étude retenue jusqu'à ce que le test la libère
    public Dictionary<int, TaskCompletionSource> RetenuesEtude { get; } = [];
    public Func<CriteresArticleFrais, List<ArticleFrais>> Articles { get; set; } = _ => [];
    public Func<HypotheseAuto, ResultatHypotheseAuto> HypotheseAuto { get; set; } = h => new(h.Quantite, null, null);
    public TaskCompletionSource? Retenue { get; set; }
    public List<string> Appels { get; } = [];

    public async Task<SessionSaisieDevis?> OuvrirAsync(CleDevis cle, ModeSaisie mode = ModeSaisie.Modifier, DestinationCopie? destination = null,
        bool forcer = false, CancellationToken ct = default)
    {
        Appels.Add($"Ouvrir {cle.Libelle} {mode}" + (destination is { } d ? $" {d.TypeCout} {d.General}/{d.Client}/{d.Prospect}" : "")
            + (forcer ? " forcé" : ""));
        await Task.Yield();
        return Ouvrir(cle, mode, destination);
    }

    public async Task<(IReadOnlyList<string> Erreurs, IReadOnlyList<string> Avertissements)> ControlerCreationAsync(DemandeCreation d,
        CancellationToken ct = default)
    {
        Appels.Add("Controler");
        await Task.Yield();
        return Controler(d);
    }

    public async Task<string?> EnregistrerAsync(SessionSaisieDevis s, CancellationToken ct = default)
    {
        Appels.Add($"Enregistrer {s.Cle.Libelle}");
        await (Retenue?.Task ?? Task.CompletedTask);
        await Task.Yield();
        var erreur = Enregistrer(s);
        if (erreur is null) (s.EstEnregistre, s.VerrouDetenu) = (true, false);   // PRTLCK libéré par l'enregistrement
        return erreur;
    }

    // Comme le service : seulement si la session détient le verrou, qu'elle rend (même en cas d'erreur)
    public async Task LibererAsync(SessionSaisieDevis s)
    {
        if (!s.VerrouDetenu) return;
        Appels.Add($"Liberer {s.Cle.Libelle}");
        await Task.Yield();
        try { Liberer(s); }
        finally { s.VerrouDetenu = false; }
    }

    public async Task<SessionSaisieDevis> OuvrirCreationAsync(DemandeCreation d, CancellationToken ct = default)
    {
        Appels.Add($"OuvrirCreation {d.TypeCout} {d.General}/{d.Client}/{d.Prospect} {d.Categorie}/{d.SousCategorie} {d.Date:yyyyMMdd}");
        await Task.Yield();
        return OuvrirCreation(d);
    }

    public async Task ChangerEtudeAsync(SessionSaisieDevis s, int etude)
    {
        // Comme le service : lecture seulement pour une étude pas encore lue
        if (etude != 0 && !s.EtudeLue(etude))
        {
            Appels.Add($"Etude {etude}");
            if (RetenuesEtude.TryGetValue(etude, out var retenue)) await retenue.Task;
            await Task.Yield();
            s.NoterEtude(etude, Etude(etude));
        }
        s.Devis.etude = etude;
        s.EnteteChange();
    }

    public Task<List<PapierCatalogue>> PapiersAsync(SessionSaisieDevis s, string sorte, string sousSorte) => throw new NotSupportedException();
    public Task<PapierCatalogue?> PapierParCodeAsync(SessionSaisieDevis s, int code) => throw new NotSupportedException();
    public Task<string?> SaisirOutilAsync(SessionSaisieDevis s, ElementDevis e, int rang, int outil)
    {
        s.SaisirOutil(e, rang, outil);
        return Task.FromResult<string?>(null);
    }

    public async Task<CoefficientsPrix> CoefficientsCategorieAsync(SessionSaisieDevis s)
    {
        Appels.Add($"Coefficients {s.CategorieDevis}");
        await Task.Yield();
        return CoefficientsCategorie();
    }

    public async Task<List<ArticleFrais>> ArticlesAsync(SessionSaisieDevis s, CriteresArticleFrais criteres)
    {
        Appels.Add($"Articles {criteres.Article}");
        await Task.Yield();
        return Articles(criteres);
    }

    public IReadOnlyDictionary<string, string> Ateliers { get; set; } = new Dictionary<string, string>();
    public async Task<IReadOnlyDictionary<string, string>> AteliersAsync(SessionSaisieDevis s)
    {
        Appels.Add("Ateliers");
        await Task.Yield();
        return Ateliers;
    }

    public IReadOnlyList<EtudeTrouvee> Etudes { get; set; } = [];
    public async Task<IReadOnlyList<EtudeTrouvee>> EtudesAsync(SessionSaisieDevis s)
    {
        Appels.Add("Etudes");
        await Task.Yield();
        return Etudes;
    }

    public IReadOnlyList<ChapitreCahierDesCharges> Cahier { get; set; } = [];
    public async Task<IReadOnlyList<ChapitreCahierDesCharges>> CahierDesChargesAsync(SessionSaisieDevis s)
    {
        Appels.Add("CahierDesCharges");
        await Task.Yield();
        return Cahier;
    }

    public int? NumeroProvisoire { get; set; }
    public async Task<int?> NumeroProvisoireAsync(SessionSaisieDevis s)
    {
        Appels.Add("NumeroProvisoire");
        await Task.Yield();
        return NumeroProvisoire;
    }

    public async Task<string?> DesignationArticleAsync(SessionSaisieDevis s, string code)
    {
        Appels.Add($"Designation {code}");
        await Task.Yield();
        return null;
    }

    // Comme le service : contrôle simulé, puis contrôle et application de la session
    public async Task<string?> AppliquerFraisAsync(SessionSaisieDevis s, IReadOnlyList<LigneFrais> lignes)
    {
        Appels.Add("AppliquerFrais");
        await Task.Yield();
        if (AppliquerFrais(lignes) is { } erreur) return erreur;
        // Désignations des articles SPF010 : celles saisies (pas de lecture de la base)
        return s.AppliquerFrais(lignes, lignes.Where(l => l.Article.Trim() != "").DistinctBy(l => l.Article.Trim().ToUpperInvariant())
            .ToDictionary(l => l.Article.Trim().ToUpperInvariant(), l => l.Designation));
    }

    public async Task<IReadOnlyList<ResultatHypotheseAuto>> CreerHypothesesAutoAsync(CleDevis source, IReadOnlyList<HypotheseAuto> hypotheses,
        bool recalculCadences = false, CancellationToken ct = default)
    {
        Appels.Add($"Hypotheses {source.Libelle} {string.Join(",", hypotheses.Select(h => h.Quantite))}");
        await Task.Yield();
        return [.. hypotheses.Select(HypotheseAuto)];
    }
}
