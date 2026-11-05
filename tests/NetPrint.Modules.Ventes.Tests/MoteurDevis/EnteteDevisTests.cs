using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// En-tête du devis (écran 1 de DEV100) : contrôles, commission du pied, valeurs par défaut d'une copie
public class EnteteDevisTests
{
    private static readonly ReferentielEntete Referentiel = new(
        new Dictionary<int, RepresentantDevis> { [12] = new(12, "DUPONT", 4.5m, 1.25m), [30] = new(30, "MARTIN", 3m, 1m) },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["JD"] = "JULIEN", ["AB"] = "ALAIN" },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["FSC"] = "Norme FSC" });

    private static readonly AdressesClient Client = new(false, AdresseLivraison.Vide, 0, 0, null,
        [new AdresseLivraison(12, "", "USINE", "ZI NORD", "", "37000", "TOURS", 2, "37")]);

    private static EtatEntete Valide() => new(
        "DEPLIANT", "", 20261105, "N", 0, "M. DURAND", "", "", 0, 12, 4.5m, "JD", 210, 297, 0, "M", 0, 0, 1, 0, 0,
        "E", 1, 0, "", 0, "", 5, "");

    private static List<string> Controler(EtatEntete e, TypeProduit? tp = null, int elements = 1, bool forcer = false, EtudeDevis? etude = null) =>
        EnteteDevis.Controler(e, 5000, tp, false, Referentiel, Client, etude, elements, "1", forcer);

    [Fact]
    public void En_tete_valide_sans_erreur() => Assert.Empty(Controler(Valide()));

    [Theory]
    [InlineData("1.25", "4.5", "5.63")]   // 0,0125 × 4,5 = 0,05625 arrondi à 0,0563
    [InlineData("1", "5", "5")]
    [InlineData("0.8", "3.33", "2.66")]   // 0,008 × 3,33 = 0,02664 → 0,0266
    public void Commission_du_pied_comme_FPIED(string coefficient, string taux, string attendu) =>
        Assert.Equal(D(attendu), EnteteDevis.TauxCommissionPied(D(coefficient), D(taux)));

    private static decimal D(string v) => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Designation_representant_fabricant_et_format_obligatoires()
    {
        var erreurs = Controler(Valide() with { Designation1 = "", Representant = 99, Fabricant = "ZZ", LargeurFini = 0, HauteurFini = 0 });
        Assert.Contains(erreurs, x => x.Contains("(1005)"));
        Assert.Contains(erreurs, x => x.Contains("(1085)"));
        Assert.Contains(erreurs, x => x.Contains("(520)"));
        Assert.Contains(erreurs, x => x.Contains("(525)"));
        Assert.Contains(erreurs, x => x.Contains("(526)"));
    }

    [Fact]
    public void Commission_sans_representant_refusee() =>
        Assert.Contains(Controler(Valide() with { Representant = 0 }), x => x.Contains("(535)"));

    [Fact]
    public void Format_ouvert_plus_petit_que_le_fini_refuse()
    {
        Assert.Contains(Controler(Valide() with { LargeurOuvert = 420, HauteurOuvert = 0 }), x => x.Contains("(570)"));
        Assert.Contains(Controler(Valide() with { LargeurOuvert = 100, HauteurOuvert = 150 }), x => x.Contains("(571)"));
        Assert.Empty(Controler(Valide() with { LargeurOuvert = 420, HauteurOuvert = 297 }));
    }

    [Fact]
    public void Etude_soldee_ou_inconnue_refusee()
    {
        Assert.Contains(Controler(Valide() with { Etude = 55 }), x => x.Contains("(2500)"));
        Assert.Contains(Controler(Valide() with { Etude = 55 }, etude: new EtudeDevis(0, "O")), x => x.Contains("(2500)"));
        Assert.Contains(Controler(Valide() with { Etude = 55 }, etude: new EtudeDevis(1234, "")), x => x.Contains("(2500)"));
        Assert.Empty(Controler(Valide() with { Etude = 55 }, etude: new EtudeDevis(0, "")));
    }

    [Fact]
    public void Norme_adresse_offre_et_sens_controles()
    {
        Assert.Contains(Controler(Valide() with { Norme = "XXX" }), x => x.Contains("(2405)"));
        Assert.Empty(Controler(Valide() with { Norme = "FSC", AdresseOffre = 12, SensEnroulement = "8" }));
        Assert.Contains(Controler(Valide() with { AdresseOffre = 13 }), x => x.Contains("(0007)"));
        Assert.Contains(Controler(Valide() with { SensEnroulement = "9" }), x => x.Contains("(071)"));
    }

    [Fact]
    public void Zones_du_type_de_produit()
    {
        var tp = new TypeProduit { AfficheGacheVariable = true, AfficheExemplairePli = true, AfficheCodeHauteur = true, AfficheNombreCahier = true };
        var erreurs = Controler(Valide() with { Gache = 0, TypePli = "X", NbPli = 0, CodeHauteur = "", Cahiers = 0 }, tp, forcer: true);
        foreach (var n in new[] { "(52)", "(530)", "(531)", "(527)", "(541)" }) Assert.Contains(erreurs, x => x.Contains(n));
        // Zones masquées par le type de produit : pas de contrôle
        Assert.Empty(Controler(Valide() with { Gache = 0, TypePli = "X", NbPli = 0, CodeHauteur = "" }, new TypeProduit()));
    }

    [Fact]
    public void Nombre_d_elements_controle_sauf_forcage()
    {
        Assert.Contains(Controler(Valide() with { Cahiers = 2 }, elements: 1), x => x.Contains("(1681)"));
        Assert.Contains(Controler(Valide() with { Cahiers = 1 }, elements: 2), x => x.Contains("(1680)"));
        Assert.Empty(Controler(Valide() with { Cahiers = 2 }, elements: 1, forcer: true));
        // Liasses par carnet : cahiers × liasses
        Assert.Empty(Controler(Valide() with { Cahiers = 1, Carbones = 1, LiassesParCarnet = 2 }, elements: 4));
    }

    [Fact]
    public void Copie_reprend_les_valeurs_du_client()
    {
        var source = Valide() with { Representant = 30, TauxCommission = 2, Fabricant = "AB", AdresseOffre = 12, QuantiteJuste = "N" };
        var contacts = new[] { new ContactClient(1, "M. A", false), new ContactClient(2, "MME B", true) };
        var c = EnteteDevis.DefautsCopie(source, new DefautsEnteteClient(false, 12, 0, "JD", "O"), contacts, Referentiel, "A", "1", null);
        Assert.Equal(12, c.Representant);
        Assert.Equal(4.5m, c.TauxCommission);    // CTXCO nul, méthode A : taux du représentant
        Assert.Equal("JD", c.Fabricant);
        Assert.Equal("MME B", c.Contact);
        Assert.Equal(0, c.AdresseOffre);
        Assert.Equal("O", c.QuantiteJuste);
        // SOP13 = 2 : fabricant du profil
        Assert.Equal("XY", EnteteDevis.DefautsCopie(source, new DefautsEnteteClient(false, 12, 3, "JD", "O"), [], Referentiel, "A", "2", "xy").Fabricant);
    }

    [Fact]
    public void Precalculs_a_refaire_si_format_ou_composition_changent()
    {
        var o = Valide();
        Assert.True((o with { HauteurFini = 300 }).PrecalculsAModifier(o));
        Assert.True((o with { LiassesParCarnet = 3 }).PrecalculsAModifier(o));
        Assert.False((o with { Gache = 8, Designation1 = "X" }).PrecalculsAModifier(o));
        Assert.Equal(2, (o with { Gache = 8, Designation1 = "X" }).Differences(o));
    }

    [Fact]
    public void Aller_retour_avec_le_modele()
    {
        var d = new Devis();
        var e = Valide() with { Norme = "FSC", CarollGaucheOn = "O", DateDemande = 20260230 };   // date invalide : non gardée
        e.Appliquer(d);
        Assert.Equal(e with { DateDemande = 0 }, EtatEntete.De(d));
    }
}
