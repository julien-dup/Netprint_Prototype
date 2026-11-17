using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Saisie dans les onglets de la page de saisie du devis (en-tête, éléments, fabrication, livraison, récap) et création
// d'un nouveau devis (route /ventes/devis/nouveau). Même session d'essai que EcranSaisieDevisTests, ici avec deux éléments
// (format fini du devis, sans papier ni machine) ; le service de saisie est simulé.
public sealed class EcranSaisieDevisOngletsTests : ContexteEcran
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");
    private readonly SaisieDevisSimulee saisie = new();
    private SessionSaisieDevis? session;

    public EcranSaisieDevisOngletsTests()
    {
        Services.AddSingleton<ISaisieDevis>(saisie);
        Services.AddScoped<EtatConsultationDevis>();
        Services.AddSingleton<NetPrint.Web.Commun.ISourceGlossaire, GlossaireDevis>();
        Services.AddSingleton<NetPrint.Web.Commun.Glossaire>();
        saisie.Ouvrir = (c, m, _) => session = EcranSaisieDevisTests.Session(c, m, elements: 2);
    }

    // ---------- Aides ----------

    private IRenderedComponent<PageSaisieDevis> Page(string onglet = "En-tête")
    {
        var page = Render<PageSaisieDevis>(p => p
            .Add(x => x.Numero, Cle.Numero).Add(x => x.Version, Cle.Version).Add(x => x.Hypothese, Cle.Hypothese).Add(x => x.TypeCout, Cle.TypeCout));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".chargement")));
        Onglet(page, onglet);
        // Récap : libellés d'ateliers et cahier des charges lus à l'ouverture de l'onglet (attendre leur affichage)
        if (onglet == "Récap") page.WaitForAssertion(() => Assert.Contains("CahierDesCharges", saisie.Appels));
        return page;
    }

    private void Onglet(IRenderedComponent<PageSaisieDevis> page, string titre) =>
        Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith(titre, StringComparison.Ordinal)));

    private static IElement OngletAffiche(IRenderedComponent<PageSaisieDevis> page, string titre) =>
        page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith(titre, StringComparison.Ordinal));

    private static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().StartsWith(texte, StringComparison.Ordinal)
                                            || b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    // Zone de saisie (label.champ-saisie) par son libellé
    private static IElement Champ(IRenderedComponent<PageSaisieDevis> page, string libelle) =>
        page.FindAll("label.champ-saisie").Single(l => Espaces(l.QuerySelector("span")?.TextContent.Trim()) == libelle);

    // Espaces insécables des nombres en français (« 1 000 ») ramenés à l'espace simple
    private static string Espaces(string? texte) => (texte ?? "").Replace((char)0x202F, ' ').Replace((char)0x00A0, ' ');

    private static IElement Zone(IRenderedComponent<PageSaisieDevis> page, string libelle) =>
        Champ(page, libelle).QuerySelector("input, select")!;

    private static string Modifications(IRenderedComponent<PageSaisieDevis> page) =>
        page.Find("fieldset.barre-outils .aide").TextContent.Trim();

    private static string RaisonEnregistrer(IRenderedComponent<PageSaisieDevis> page) =>
        page.FindAll("fieldset.barre-outils button.bouton-principal").Single().GetAttribute("title") ?? "";

    private async Task Repondre<T>(IRenderedComponent<T> ecran, bool ok) where T : IComponent
    {
        ecran.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await ecran.InvokeAsync(() => Dialogues.Repondre(ok));
        Traiter();
    }

    // ---------- En-tête ----------

    // Recette du 13/11 : zones de l'élément masquées par le type de produit (AA0002 : VDIDEM, VDNBPA, VDTYPL à « N »,
    // 3e côté de TPOPT1), même avec une valeur (par défaut ou enregistrée), comme DEV100
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Elements_zones_masquees_par_le_type_de_produit(bool affichees)
    {
        saisie.Ouvrir = (c, m, _) => session = EcranSaisieDevisTests.Session(c, m, elements: 1, preparer: (d, _) =>
        {
            d.typeProduit = new NetPrint.Modules.Ventes.Moteur.Modele.TypeProduit
            {
                Id = "1", AfficheElementsIdentiques = affichees, AfficheNombrePages = affichees, AfficheTypePli = affichees, Affiche3emeCote = affichees,
            };
            d.Elements[0].TypePli = "R";   // valeurs par défaut gardées mais zones masquées, comme DEV100
        });
        var page = Page("Éléments");

        var libelles = page.FindAll("label.champ-saisie span").Select(x => Espaces(x.TextContent.Trim())).ToList();
        Assert.Equal(affichees, libelles.Contains("Pages"));
        Assert.Equal(affichees, libelles.Contains("Type de pli"));
        // Revue d'ergonomie du 16/11 : format fini sur une ligne, le 3e côté en troisième zone
        Assert.Equal(affichees, page.FindAll("input[aria-label='Fini : 3e côté']").Count == 1);
        Assert.Equal(affichees, libelles.Contains("Éléments identiques"));
    }

    // Recette du 13/11 : interlocuteur choisi dans les contacts du client ; revue du 16/11 : par la même fenêtre de choix (⋯ / F4)
    // que l'en-tête d'un dossier
    [Fact]
    public async Task Entete_interlocuteur_choisi_dans_les_contacts()
    {
        saisie.Ouvrir = (c, m, _) => session = EcranSaisieDevisTests.Session(c, m, elements: 2,
            contacts: [new ContactClient(1, "Mme DURAND", false), new ContactClient(2, "M. MARTIN", true)]);
        var page = Page();
        var fenetres = Services.GetRequiredService<NetPrint.Web.Commun.FenetresChoix>();

        var bouton = Champ(page, "Interlocuteur").QuerySelector("button.bouton-liste")!;
        Assert.Equal("⋯", bouton.TextContent.Trim());
        Clic(bouton);
        page.WaitForAssertion(() => Assert.Equal(NetPrint.Noyau.ListesDeChoix.ListeChoix.Contact, fenetres.Courante?.Liste));
        await page.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(
            new NetPrint.Noyau.ListesDeChoix.LigneChoix(["M. MARTIN"], ["M. MARTIN", "", ""])));

        page.WaitForAssertion(() => Assert.Equal("M. MARTIN", session!.Devis.ContactNom));
        Assert.Contains("modifie", Champ(page, "Interlocuteur").ClassName);
        Assert.DoesNotContain("🔍", page.Markup);
    }

    // Recette du 13/11 : n° d'étude choisi dans les études du client (filtre par mots de la désignation)
    [Fact]
    public void Entete_etude_choisie_dans_les_etudes_du_client()
    {
        saisie.Etudes = [new EtudeTrouvee(812, new DateTime(2026, 10, 2), "ETIQUETTE VIN ROUGE", 0, false),
                         new EtudeTrouvee(640, null, "CONTRE-ETIQUETTE", 4410, true)];
        var page = Page();

        Clic(Champ(page, "N° d'étude").QuerySelector("button")!);
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".fenetre-etudes tbody tr").Count));
        page.Find(".fenetre-etudes input").Input("vin");
        Assert.Single(page.FindAll(".fenetre-etudes tbody tr"));
        Clic(page.Find(".fenetre-etudes tbody tr"));

        page.WaitForAssertion(() => Assert.Contains("Etude 812", saisie.Appels));
        Assert.Empty(page.FindAll(".fenetre-etudes"));
    }

    [Fact]
    public void Entete_designation_videe_bloque_l_enregistrement()
    {
        var page = Page();

        Changer(Zone(page, "Désignation"), "");

        Assert.Contains("modifie", Champ(page, "Désignation").ClassName);
        Assert.Contains("avec-erreur", OngletAffiche(page, "En-tête").ClassName);
        Assert.Contains("Désignation obligatoire (1005)", page.Find("ul.erreurs-livraison").TextContent);
        Assert.Equal("En-tête : Désignation obligatoire (1005)", RaisonEnregistrer(page));
        Assert.True(page.Find("fieldset.barre-outils button.bouton-principal").HasAttribute("disabled"));

        Changer(Zone(page, "Désignation"), "Dépliant");
        Assert.Empty(page.FindAll("ul.erreurs-livraison"));
        Assert.Equal("Aucune modification", Modifications(page));
    }

    [Fact]
    public void Entete_commission_modifiee_compte_une_modification()
    {
        var page = Page();

        Changer(Zone(page, "Commission (%)"), "5");

        Assert.Contains("modifie", Champ(page, "Commission (%)").ClassName);
        Assert.Equal("1 modification(s)", Modifications(page));
        Assert.Equal(5m, session!.Devis.TauxCommRep);
    }

    [Fact]
    public void Entete_quantite_juste_et_representant_proposes_par_listes()
    {
        var page = Page();

        Assert.Equal(["O", "N"], Zone(page, "Quantité juste").QuerySelectorAll("option").Select(o => o.GetAttribute("value")));
        Assert.Contains(Zone(page, "Représentant").QuerySelectorAll("option"), o => o.TextContent.Contains("12 · DUPONT"));

        Changer(Zone(page, "Quantité juste"), "O");
        Assert.Contains("modifie", Champ(page, "Quantité juste").ClassName);
    }

    [Fact]
    public void Entete_n_d_etude_lu_par_le_service()
    {
        var page = Page();

        Changer(Zone(page, "N° d'étude"), "812");

        page.WaitForAssertion(() => Assert.Contains("modifie", Champ(page, "N° d'étude").ClassName));
        Assert.Contains("Etude 812", saisie.Appels);
    }

    // Une erreur de lecture de l'étude ne doit pas couper la session (gestionnaire d'événement asynchrone de la page)
    [Fact]
    public void Entete_erreur_de_lecture_de_l_etude_notifiee()
    {
        saisie.Etude = _ => throw new InvalidOperationException("SQL0913");
        var page = Page();

        Changer(Zone(page, "N° d'étude"), "812");

        page.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message == "Lecture de l'étude 812 impossible : SQL0913"));
        Assert.Equal(0, session!.Devis.etude);
        Assert.Equal("0", Zone(page, "N° d'étude").GetAttribute("value"));   // n° saisi effacé de l'écran
    }

    [Fact]
    public void Entete_etude_inconnue_refusee()
    {
        saisie.Etude = _ => null;
        var page = Page();

        Changer(Zone(page, "N° d'étude"), "999");

        page.WaitForAssertion(() => Assert.Contains("Étude 999 inconnue (2500)", page.Find("ul.erreurs-livraison").TextContent));
    }

    // Deux n° saisis de suite : la lecture lente du premier ne remplace pas le second
    [Fact]
    public void Entete_derniere_etude_saisie_l_emporte()
    {
        var lente = new TaskCompletionSource();
        saisie.RetenuesEtude[812] = lente;
        var page = Page();

        Changer(Zone(page, "N° d'étude"), "812");
        Changer(Zone(page, "N° d'étude"), "813");
        page.WaitForAssertion(() => Assert.Equal(813, session!.Devis.etude));
        page.InvokeAsync(() => lente.SetResult());

        page.WaitForAssertion(() => Assert.Contains("Etude 812", saisie.Appels));
        Traiter();
        Assert.Equal(813, session!.Devis.etude);
    }

    [Fact]
    public async Task Entete_hypotheses_automatiques_creees_apres_l_enregistrement()
    {
        saisie.HypotheseAuto = h => h.Quantite == 5000
            ? new(5000, new CleDevis(14119, 0, 2, "C"), null)
            : new(h.Quantite, null, "9 hypothèses au plus");
        var page = Page();

        Changer(page.Find(".grille-hypotheses input[aria-label='Quantité 1']"), "5000");
        Changer(page.Find(".grille-hypotheses input[aria-label='Quantité 2']"), "10000");
        Clic(page.Find("fieldset.barre-outils button.bouton-principal"));

        page.WaitForAssertion(() => Assert.Contains("Puis 2 hypothèse(s) automatique(s) : quantités 5 000, 10 000.", Espaces(Dialogues.Courante?.Message)));
        await Repondre(page, true);

        page.WaitForAssertion(() => Assert.Equal("ventes/devis/14119/0/1/C", Adresse));
        Assert.Contains("Hypotheses 14119/0/1 5000,10000", saisie.Appels);
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && Espaces(n.Message) == "Hypothèse 14119/0/2 créée (quantité 5 000).");
        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && Espaces(n.Message) == "Hypothèse pour la quantité 10 000 non créée : 9 hypothèses au plus");
    }

    // ---------- Éléments ----------

    private static IReadOnlyList<IElement> BoutonsElements(IRenderedComponent<PageSaisieDevis> page) => page.FindAll(".selecteur-elements button");

    [Fact]
    public void Elements_un_bouton_par_element_et_saisie_d_un_element()
    {
        var page = Page("Éléments");

        Assert.Equal(["1 · Couverture", "2 · Intérieur 2"], BoutonsElements(page).Select(b => b.TextContent.Trim()));
        Assert.Contains("actif", BoutonsElements(page)[0].ClassName);

        Clic(BoutonsElements(page)[1]);
        Changer(Zone(page, "Pages"), "8");

        Assert.Contains("modifie", Champ(page, "Pages").ClassName);
        Assert.Contains("avec-modification", BoutonsElements(page)[1].ClassName);
        Assert.DoesNotContain("avec-modification", BoutonsElements(page)[0].ClassName);
        Assert.Equal(8, session!.Devis.Elements[1].Pages);
    }

    [Fact]
    public void Elements_designation_de_l_element()
    {
        var page = Page("Éléments");

        Changer(page.Find(".barre-fabrication input"), "Couverture vernie");

        Assert.Equal("1 · Couverture vernie", BoutonsElements(page)[0].TextContent.Trim());
        Assert.Contains("modifie", page.Find(".barre-fabrication label").ClassName);
    }

    [Fact]
    public async Task Elements_copier_puis_annuler_les_modifications()
    {
        var page = Page("Éléments");

        Clic(Bouton(page, "⧉ Copier l'élément"));

        Assert.Equal(3, BoutonsElements(page).Count);
        Assert.Contains("actif", BoutonsElements(page)[2].ClassName);
        Assert.Contains("1 copie(s)", page.Find(".barre-fabrication .aide").TextContent);
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && n.Message.StartsWith("Élément 3 · copie Couverture"));

        Clic(Bouton(page, "↺ Annuler les modifications"));
        await Repondre(page, true);
        Assert.Equal(2, BoutonsElements(page).Count);
        Assert.Contains("actif", BoutonsElements(page)[0].ClassName);
    }

    [Fact]
    public async Task Elements_supprimer_avec_confirmation_jusqu_au_dernier()
    {
        var page = Page("Éléments");
        Clic(BoutonsElements(page)[1]);

        Clic(Bouton(page, "✕ Supprimer l'élément"));
        Assert.Equal("Supprimer l'élément 2 · Intérieur 2 et toutes ses lignes ? (effectif à l'enregistrement)", Dialogues.Courante?.Message);
        await Repondre(page, false);
        Assert.Equal(2, BoutonsElements(page).Count);

        Clic(Bouton(page, "✕ Supprimer l'élément"));
        await Repondre(page, true);
        Assert.Equal(["1 · Couverture"], BoutonsElements(page).Select(b => b.TextContent.Trim()));
        Assert.True(Bouton(page, "✕ Supprimer l'élément").HasAttribute("disabled"));
        Assert.Contains("1 suppression(s)", page.Find(".barre-fabrication .aide").TextContent);
    }

    [Fact]
    public void Elements_ajout_sans_parametres_du_type_de_produit_refuse()
    {
        var page = Page("Éléments");

        Clic(Bouton(page, "＋ Ajouter un élément"));

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("pas d'élément vierge (46)"));
        Assert.Equal(2, BoutonsElements(page).Count);
    }

    [Fact]
    public void Elements_texte_libre_de_l_element()
    {
        var page = Page("Éléments");

        Clic(Bouton(page, "📝 Texte libre…"));
        Assert.Contains("Texte libre · 1 · Couverture", page.Find(".saisie-texte-libre .titre-fenetre").TextContent);
        Changer(page.Find(".saisie-texte-libre input.texte-ligne"), "Vernis sélectif");
        Clic(page.FindAll(".saisie-texte-libre button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Empty(page.FindAll(".saisie-texte-libre"));
        Assert.Contains("(1)", Bouton(page, "📝 Texte libre…").TextContent);
        Assert.Contains("modifie", Bouton(page, "📝 Texte libre…").ClassName);
    }

    [Fact]
    public void Elements_choisir_le_papier_ouvre_la_fenetre_du_papier()
    {
        var page = Page("Éléments");

        Clic(page.Find(".papier-element button"));

        Assert.Contains("Papier de l'élément 1 · Couverture", page.Find(".fenetre-papier .titre-fenetre").TextContent);
        Clic(page.FindAll(".fenetre-papier button").Single(b => b.TextContent.Trim() == "Fermer"));
        Assert.Empty(page.FindAll(".fenetre-papier"));
    }

    // ---------- Fabrication ----------

    [Fact]
    public void Fabrication_rubriques_de_l_element()
    {
        var page = Page("Fabrication");

        Assert.Equal(2, BoutonsElements(page).Count);
        Assert.True(Bouton(page, "❓ Réponses…").HasAttribute("disabled"));   // aucune rubrique à questions
        Clic(Bouton(page, "🧩 Rubriques…"));

        Assert.Contains("Rubriques · 1 · Couverture", page.Find(".fenetre-rubriques .titre-fenetre").TextContent);
        Assert.Contains("Aucun tableau de rubriques", page.Find(".fenetre-rubriques").TextContent);
        Clic(page.FindAll(".fenetre-rubriques button").Single(b => b.TextContent.Trim() == "Annuler"));
        Assert.Empty(page.FindAll(".fenetre-rubriques"));
    }

    // ---------- Livraison ----------

    [Fact]
    public void Livraison_a_livrer_demande_les_conditions()
    {
        var page = Page("Livraison");
        Assert.Empty(page.FindAll(".tableau-livraisons"));

        Changer(Zone(page, "Enlèvement / à livrer"), "A");

        Assert.Contains("avec-erreur", OngletAffiche(page, "Livraison").ClassName);
        var erreurs = page.Find("ul.erreurs-livraison").TextContent;
        Assert.Contains("Port : dû (D), avancé (A) ou franco (F) (552)", erreurs);
        Assert.Contains("Nombre de lieux de livraison obligatoire (553)", erreurs);
        Assert.StartsWith("Livraison : Port", RaisonEnregistrer(page));

        Changer(Zone(page, "Port"), "D");
        Changer(Zone(page, "Nombre de lieux"), "1");
        Changer(Zone(page, "Adresse"), "F");
        Changer(Zone(page, "Nombre de fractions"), "1");
        Changer(Zone(page, "Facturation"), "1");
        // Conditions complètes : restent les contrôles des lignes (livraison du lieu annoncé à saisir)
        var reste = page.Find("ul.erreurs-livraison").TextContent;
        foreach (var code in new[] { "(552)", "(553)", "(575)", "(556)", "(574)" }) Assert.DoesNotContain(code, reste);
        Assert.Contains("0 adresse(s) livrée(s) pour 1 lieu(x)", reste);
    }

    [Fact]
    public void Livraison_ajouter_et_supprimer_une_livraison()
    {
        var page = Page("Livraison");
        Changer(Zone(page, "Enlèvement / à livrer"), "A");

        Clic(Bouton(page, "＋ Ajouter une livraison"));
        Assert.Single(page.FindAll(".tableau-livraisons tbody tr"));
        Assert.Equal("Livraison ajoutée", page.Find(".tableau-livraisons tbody tr").GetAttribute("title"));

        Clic(page.Find(".tableau-livraisons tbody tr button"));
        Assert.Empty(page.FindAll(".tableau-livraisons tbody tr"));
    }

    // ---------- Récap ----------

    // Recette du 13/11 : cahier des charges du client affiché dans le récap, lu une seule fois
    [Fact]
    public void Recap_cahier_des_charges_du_client()
    {
        saisie.Cahier = [new ChapitreCahierDesCharges("DEV", "Devis-Commande", ["ARC à envoyer au donneur d'ordre."]),
                         new ChapitreCahierDesCharges("CON", "Conditionnement Adhésif", ["NE JAMAIS DÉPASSER 0260MM", "X 1000 EN 1.5L"])];
        var page = Page("Récap");

        page.WaitForAssertion(() => Assert.Equal(["Devis-Commande", "Conditionnement Adhésif"], page.FindAll(".cahier-des-charges h4").Select(h => h.TextContent)));
        Assert.Equal("NE JAMAIS DÉPASSER 0260MM\nX 1000 EN 1.5L", page.FindAll(".cahier-des-charges pre")[1].TextContent);
        Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith("En-tête", StringComparison.Ordinal)));
        Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith("Récap", StringComparison.Ordinal)));
        Assert.Single(saisie.Appels, a => a == "CahierDesCharges");
    }

    [Theory]
    [InlineData("O", "N", "N", "N", "N", true)]
    [InlineData("N", "N", "N", "N", "N", false)]
    [InlineData("N", "", "N", "N", "N", true)]     // indicateur à blanc : affiché, comme A550R
    public void Recap_cahier_chapitre_affiche_comme_A550R(string devis, string dossier, string bl, string facture, string recap, bool affiche) =>
        Assert.Equal(affiche, CahierDesCharges.Affiche(devis, dossier, bl, facture, recap));

    [Fact]
    public void Recap_pv_remis_par_unite_et_par_total()
    {
        var page = Page("Récap");

        Changer(Zone(page, "PV remis par le mille"), "120");
        Assert.Equal("120", Zone(page, "PV remis pour 1 000").GetAttribute("value"));
        Assert.Contains("modifie", Champ(page, "PV remis par le mille").ClassName);

        Changer(Zone(page, "PV remis pour 1 000"), "150");
        Assert.Equal("150", Zone(page, "PV remis par le mille").GetAttribute("value"));
        Assert.Equal(150m, session!.Devis.PVRemisEnUV);
    }

    [Fact]
    public void Recap_texte_libre_du_devis()
    {
        var page = Page("Récap");

        Clic(Bouton(page, "📝 Texte libre du devis…"));
        Changer(page.Find(".saisie-texte-libre input.texte-ligne"), "Prix valable 3 mois");
        Clic(page.FindAll(".saisie-texte-libre button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Contains("(1)", Bouton(page, "📝 Texte libre du devis…").TextContent);
        Assert.Equal("1 modification(s)", Modifications(page));
    }

    [Fact]
    public void Recap_frais_annexes_appliques_par_le_service()
    {
        var page = Page("Récap");

        Clic(Bouton(page, "💶 Frais annexes…"));
        var ligne = page.Find(".saisie-frais-annexes tbody tr");
        Changer(ligne.QuerySelector("input.designation")!, "Transport express");
        Changer(ligne.QuerySelectorAll("input[type=number]")[0], "1");
        Changer(ligne.QuerySelectorAll("input[type=number]")[1], "80");
        Clic(page.FindAll(".saisie-frais-annexes button").Single(b => b.TextContent.Trim() == "Valider"));

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".saisie-frais-annexes")));
        Assert.Contains("AppliquerFrais", saisie.Appels);
        Assert.Contains("(1)", Bouton(page, "💶 Frais annexes…").TextContent);
        Assert.Contains("Frais annexes : 80,00 €", page.Find(".barre-fabrication .aide").TextContent);
    }

    [Fact]
    public void Recap_frais_annexes_refuses_restent_dans_la_fenetre()
    {
        saisie.AppliquerFrais = _ => "Ligne 1 : article 999 inconnu";
        var page = Page("Récap");

        Clic(Bouton(page, "💶 Frais annexes…"));
        Clic(page.FindAll(".saisie-frais-annexes button").Single(b => b.TextContent.Trim() == "Valider"));

        page.WaitForAssertion(() => Assert.Equal("⚠ Ligne 1 : article 999 inconnu", page.Find(".saisie-frais-annexes p.erreur").TextContent.Trim()));
        Assert.Contains("(0)", Bouton(page, "💶 Frais annexes…").TextContent);
    }

    [Fact]
    public void Recap_coefficients_prix_recharges_de_la_categorie()
    {
        saisie.CoefficientsCategorie = () => new CoefficientsPrix("1", [1.2m, 1.1m, 0, 0, 0, 0, 0, 0, 0, 0]);
        var page = Page("Récap");

        Clic(Bouton(page, "📐 Coefficients prix…"));
        Clic(page.FindAll(".saisie-coefficients-prix button").Single(b => b.TextContent.Contains("Recharger")));
        page.WaitForAssertion(() => Assert.Equal("1.2", page.Find(".saisie-coefficients-prix tbody input").GetAttribute("value")));
        Clic(page.FindAll(".saisie-coefficients-prix button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Contains($"Coefficients {session!.CategorieDevis}", saisie.Appels);   // catégorie du devis (aucune ici)
        Assert.Empty(page.FindAll(".saisie-coefficients-prix"));
        Assert.Contains("modifie", Bouton(page, "📐 Coefficients prix…").ClassName);
    }

    [Fact]
    public void Recap_marges_par_poste_s_ouvrent_et_se_ferment()
    {
        var page = Page("Récap");

        Clic(Bouton(page, "📊 Marges par poste…"));
        Assert.NotNull(page.Find(".saisie-marges-postes"));
        Clic(page.FindAll(".saisie-marges-postes button").Single(b => b.TextContent.Trim() == "Annuler"));

        Assert.Empty(page.FindAll(".saisie-marges-postes"));
        Assert.Equal("Aucune modification", Modifications(page));
    }

    // ---------- Création d'un nouveau devis ----------

    private IRenderedComponent<PageSaisieDevis> Creation(string requete)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"ventes/devis/nouveau?{requete}");
        var page = Render<PageSaisieDevis>();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".chargement")));
        return page;
    }

    [Fact]
    public void Creation_ouvre_une_saisie_avec_l_ecran_0()
    {
        var page = Creation("type=C&cat=DE&scat=PL&date=20261111&gen=411100&cli=376");

        Assert.Equal(["OuvrirCreation C 411100/376/0 DE/PL 20261111", "NumeroProvisoire"], saisie.Appels);
        Assert.Contains("Nouveau devis (n° définitif à l'enregistrement)", page.Find(".badge-saisie").TextContent);
        Assert.NotNull(Bouton(page, "💾 Valider le devis"));
        Assert.Equal("← Devis", page.Find("fieldset.barre-outils button").TextContent.Trim());
    }

    [Fact]
    public void Creation_depuis_un_modele()
    {
        DemandeCreation? demande = null;
        saisie.OuvrirCreation = d => { demande = d; return EcranSaisieDevisTests.Session(new CleDevis(0, 0, 1, "C"), ModeSaisie.Creation); };

        var page = Creation("type=C&modele=4521&date=20261111");

        Assert.Equal(4521, demande?.Modele);
        Assert.Contains("Nouveau devis depuis le modèle 4521", page.Find(".badge-saisie").TextContent);
    }

    // Recette du 13/11 : n° probable lu dans le compteur (sans le réserver), suivi de « provisoire » ; compteur illisible :
    // « Nouveau devis »
    [Theory]
    [InlineData(15003, "15003/0/1")]
    [InlineData(null, "Nouveau devis")]
    public void Creation_numero_provisoire_dans_le_bandeau(int? numero, string attendu)
    {
        saisie.NumeroProvisoire = numero;
        var page = Creation("type=C&cat=DE&date=20261111&gen=411100&cli=376");

        page.WaitForAssertion(() => Assert.Equal(attendu, page.Find(".bandeau-complement b").TextContent.Trim()));
        Assert.Equal("provisoire", page.Find(".bandeau-complement .badge-provisoire").TextContent.Trim());
        Assert.Contains("NumeroProvisoire", saisie.Appels);
    }

    [Fact]
    public void Creation_impossible_affiche_le_message()
    {
        saisie.OuvrirCreation = _ => throw new InvalidOperationException("Paramètres du type de produit non trouvés (46)");

        var page = Creation("type=C&cat=ZZ&date=20261111");

        Assert.Equal("⚠ Paramètres du type de produit non trouvés (46)", page.Find("p.erreur").TextContent.Trim());
    }

    [Fact]
    public async Task Creation_creer_le_devis_ouvre_sa_fiche()
    {
        saisie.Enregistrer = s => { s.CleCreee = new CleDevis(15002, 0, 1, "C"); return null; };
        var page = Creation("type=C&cat=DE&date=20261111&gen=411100&cli=376");

        Clic(Bouton(page, "💾 Valider le devis"));
        page.WaitForAssertion(() => Assert.StartsWith("Valider le nouveau devis (n° attribué maintenant) ?", Dialogues.Courante?.Message));
        await Repondre(page, true);

        page.WaitForAssertion(() => Assert.Equal("ventes/devis/15002/0/1/C", Adresse));
        Assert.Contains(Notifications.Liste, n => n.Message == "Devis 15002/0/1 créé.");
    }

    [Fact]
    public async Task Creation_retour_sans_creer_revient_a_la_liste()
    {
        var page = Creation("type=C&cat=DE&date=20261111");

        Clic(page.Find("fieldset.barre-outils button"));
        Assert.Equal("Le devis n'a pas été créé. Quitter sans le créer ?", Dialogues.Courante?.Message);
        await Repondre(page, true);

        page.WaitForAssertion(() => Assert.Equal("ventes/devis", Adresse));
    }
}
