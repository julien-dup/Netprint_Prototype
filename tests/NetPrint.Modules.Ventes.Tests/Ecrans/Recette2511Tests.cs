using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Recette de Dennis du 25/11 (devis 15458, étiquettes) : papier obligatoire sur un élément ajouté, prix du papier et gâche
// fixe depuis l'onglet Fabrication.
public sealed class Recette2511Tests : ContexteEcran
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");
    private readonly SaisieDevisSimulee saisie = new();
    private SessionSaisieDevis? session;

    public Recette2511Tests()
    {
        Services.AddSingleton<ISaisieDevis>(saisie);
        Services.AddScoped<EtatConsultationDevis>();
        Services.AddSingleton<ISourceGlossaire, GlossaireDevis>();
        Services.AddSingleton<Glossaire>();
        saisie.Ouvrir = (c, m, _) => session = EcranSaisieDevisTests.Session(c, m, elements: 1, avecElementVierge: true);
    }

    private IRenderedComponent<PageSaisieDevis> Page()
    {
        var page = Render<PageSaisieDevis>(p => p
            .Add(x => x.Numero, Cle.Numero).Add(x => x.Version, Cle.Version).Add(x => x.Hypothese, Cle.Hypothese).Add(x => x.TypeCout, Cle.TypeCout));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".chargement")));
        return page;
    }

    private static void Onglet(IRenderedComponent<PageSaisieDevis> page, string titre) =>
        page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith(titre, StringComparison.Ordinal)).Click();

    private Notifications Notifications => Services.GetRequiredService<Notifications>();

    // ---------- Papier obligatoire ----------

    [Fact]
    public void Element_ajoute_sans_papier_non_enregistrable_jusqu_au_choix_du_papier()
    {
        var s = EcranSaisieDevisTests.Session(Cle, elements: 1, avecElementVierge: true);
        var (ajout, erreur) = s.AjouterElement();
        Assert.Null(erreur);

        Assert.True(s.PapierManquant(ajout!));
        Assert.Contains($"élément {ajout!.Id} : papier non renseigné", s.ErreursElements);
        Assert.False(s.PapierManquant(s.Devis.Elements[0]));   // élément existant : jamais bloqué

        Assert.Null(s.ChoisirPapier(ajout, new ChoixPapier(SansPapier: true)));
        Assert.False(s.PapierManquant(ajout));
    }

    [Fact]
    public void On_ne_quitte_pas_un_element_ajoute_sans_papier()
    {
        var page = Page();
        Onglet(page, "Éléments");
        Clic(page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Ajouter un élément", StringComparison.Ordinal)));

        Clic(page.FindAll(".selecteur-elements button")[0]);    // retour au premier élément : refusé
        Onglet(page, "Fabrication");                             // autre onglet : refusé
        Traiter();

        Assert.Contains("actif", page.FindAll(".selecteur-elements button")[1].ClassName);
        Assert.Contains("actif", page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith("Éléments", StringComparison.Ordinal)).ClassName);
        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("renseignez son papier"));
    }

    [Fact]
    public void Element_sans_papier_garde_grammage_et_format_saisis()
    {
        var s = EcranSaisieDevisTests.Session(Cle, elements: 1);
        var e = s.Devis.Elements[0];

        Assert.Null(s.ChoisirPapier(e, new ChoixPapier(SansPapier: true,
            NonCode: new PapierNonCodeSaisi("*", "", 160, "", 200, 0, 0, "", 141, "µ"))));

        var p = EtatPapier.De(e);
        Assert.Equal(("*", 160, 200m, 0m, "B", 141m), (p.Sorte, p.Grammage, p.Laize, p.Hauteur, p.FeuilleOuBobine, p.Epaisseur));
        Assert.True(e.SansPapier);
    }

    // ---------- Prix du papier et gâche fixe ----------

    [Fact]
    public void Prix_papier_et_gache_fixe_controles_puis_appliques()
    {
        var s = EcranSaisieDevisTests.Session(Cle, elements: 1, preparer: (d, r) =>
            new EtatPapier("CF", "14", "B", "F", 924, "BLG", 544, 740, 1040, 14, "10", 4, "TO", 0, 1185m, "", 1, "", "").Appliquer(d.Elements[0], r));
        var e = s.Devis.Elements[0];

        Assert.Equal("Le prix du papier est obligatoire", s.AppliquerPrixPapierGache(e, 0, "TO", 300));
        Assert.StartsWith("Unité d'achat « ML » refusée", s.AppliquerPrixPapierGache(e, 1100, "ML", 300));
        Assert.Equal("Tours de gâche fixe : valeur négative", s.AppliquerPrixPapierGache(e, 1100, "TO", -1));

        Assert.Null(s.AppliquerPrixPapierGache(e, 1100, "kg", 620));
        Assert.Equal((1100m, "KG", 620), (EtatPapier.De(e).PrixAchat, EtatPapier.De(e).UniteAchat, e.ToursGacheFixe));
    }

    [Fact]
    public void Element_sans_papier_seule_la_gache_fixe_se_modifie()
    {
        var s = EcranSaisieDevisTests.Session(Cle, elements: 1);
        var e = s.Devis.Elements[0];

        Assert.Equal("Élément sans papier", s.RaisonSansPrixPapier(e));
        Assert.Null(s.AppliquerPrixPapierGache(e, 0, "", 250));
        Assert.Equal(250, e.ToursGacheFixe);
    }

    [Fact]
    public void Bouton_prix_papier_gache_fixe_de_l_onglet_fabrication()
    {
        var page = Page();
        Onglet(page, "Fabrication");
        Traiter();

        Clic(page.FindAll(".barre-fabrication button").Single(b => b.TextContent.Contains("Prix papier / gâche fixe")));
        Changer(page.Find(".saisie-prix-papier-gache input[data-colonne='D60001.DDNTRG']"), "620");
        Clic(page.FindAll(".saisie-prix-papier-gache button").Single(b => b.TextContent.Trim() == "Valider"));

        Assert.Empty(page.FindAll(".saisie-prix-papier-gache"));
        Assert.Equal(620, session!.Devis.Elements[0].ToursGacheFixe);
    }
}
