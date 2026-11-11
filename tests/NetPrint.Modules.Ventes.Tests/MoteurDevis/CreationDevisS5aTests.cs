using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Création d'un devis et élément vierge (écran 0, SPPROD, SPRECA, SPAVDF de DEV100), lot S5a.
// Valeurs attendues calculées à la main (voir docs/compte-rendu-S5a.md).
public class CreationDevisS5aTests
{
    private static readonly DefautsTypeProduit Tp = new()
    {
        Enlevement = "A", TypePort = "D", Transporteur = 5, Lieux = 3, TypeAdresse = "", Fractions = 2, Espacement = 1, Facturation = "1",
        Identiques = 5, ElementIdentifiant = "N", Pages = 4, TypePli = "D2", FondPerdu = "O", TailleFondPerdu = 3.5m,
        Cahiers = 2, Unite = "MI",
    };

    private static TiersCreation Client(string qualite = "1", int fermeture = 0, string monnaie = "E", string modeTransport = "", int transporteur = 7) =>
        new("Imprimerie Test", fermeture, qualite, monnaie, modeTransport, transporteur, 2.00m, 1.50m, 60, 0);

    private static DonneesCreation Donnees(TiersCreation? tiers, int client = 12, int prospect = 0, string type = "C",
        string? typeProduit = "1", string? sousCategorie = "Brochures", DefautsTypeProduit? defauts = null) =>
        new(type, 411000, client, prospect, tiers, "F", typeProduit, "Catalogues", sousCategorie, defauts ?? Tp);

    // ---------- Écran 0 : contrôles ----------
    [Fact]
    public void Client_inexistant_ferme_ou_interdit()
    {
        Assert.Contains("(3)", CreationDevis.Controler(Donnees(null)).Erreurs.Single());
        Assert.Contains("(74)", CreationDevis.Controler(Donnees(Client(fermeture: 20260101))).Erreurs.Single());
        Assert.Contains("(66)", CreationDevis.Controler(Donnees(Client("3"))).Erreurs.Single());
        Assert.Contains("(66)", CreationDevis.Controler(Donnees(Client("4"))).Erreurs.Single());
        Assert.Contains("(3)", CreationDevis.Controler(Donnees(null, client: 0)).Erreurs.Single());
    }

    [Fact]
    public void Qualite_2_avertissement_seulement()
    {
        var (erreurs, avertissements) = CreationDevis.Controler(Donnees(Client("2")));
        Assert.Empty(erreurs);
        Assert.Contains("(15)", avertissements.Single());
        var prospect = CreationDevis.Controler(Donnees(Client("2"), client: 0, prospect: 88));
        Assert.Empty(prospect.Erreurs);
        Assert.Contains("(69)", prospect.Avertissements.Single());
        Assert.Contains("(70)", CreationDevis.Controler(Donnees(Client("3"), client: 0, prospect: 88)).Erreurs.Single());
        Assert.Contains("(4)", CreationDevis.Controler(Donnees(null, client: 0, prospect: 88)).Erreurs.Single());
    }

    [Fact]
    public void Categorie_sous_categorie_type_de_produit()
    {
        Assert.Contains("(5)", CreationDevis.Controler(Donnees(Client(), typeProduit: null)).Erreurs.Single());
        Assert.Contains("(6)", CreationDevis.Controler(Donnees(Client(), sousCategorie: null)).Erreurs.Single());
        Assert.Contains("(46)", CreationDevis.Controler(Donnees(Client()) with { Defauts = null }).Erreurs.Single());
        // Devis type : pas de tiers
        Assert.Empty(CreationDevis.Controler(Donnees(null, client: 0, type: "T")).Erreurs);
    }

    // ---------- Valeurs de l'en-tête ----------
    [Fact]
    public void Entete_client_a_livrer_sans_type_adresse()
    {
        var v = CreationDevis.Entete(Donnees(Client()), "CA", "BR", new DateTime(2026, 11, 6), "julien");
        Assert.Equal(411000, v["RGEN"]);
        Assert.Equal(12, v["RCLI"]);
        Assert.Equal(0, v["RPROSP"]);
        Assert.Equal(2026, v["DEDATA"]);
        Assert.Equal("JULIEN", v["DEPROF"]);
        Assert.Equal("E", v["DEMON"]);
        Assert.Equal("N", v["DEOPT1"]);
        Assert.Equal(2, v["DENCAH"]);
        Assert.Equal("MI", v["DEUNIT"]);
        // VDCLAL A, transporteur VDTRS (5) prioritaire sur celui du client (7) ; type d'adresse vide → F, 1 lieu, 1 fraction, franco
        Assert.Equal("A", v["DECLAL"]);
        Assert.Equal(5, v["DETRS"]);
        Assert.Equal("F", v["DEFAC"]);
        Assert.Equal(1, v["DELIEU"]);
        Assert.Equal(1, v["DEFRAC"]);
        Assert.Equal("F", v["DEPORT"]);
        Assert.Equal(1, v["DEMOIS"]);
        Assert.Equal("1", v["DEFATL"]);
    }

    [Fact]
    public void Entete_client_enlevement_et_transporteur_du_client()
    {
        var v = CreationDevis.Entete(Donnees(Client(modeTransport: "E", monnaie: ""), defauts: Tp with { Transporteur = 0 }), "CA", "BR",
            new DateTime(2026, 11, 6), "J");
        Assert.Equal("E", v["DECLAL"]);
        Assert.Equal("", v["DEPORT"]);
        Assert.Equal(0, v["DETRS"]);
        Assert.Equal(0, v["DELIEU"]);
        Assert.Equal("", v["DEFAC"]);
        Assert.Equal(2, v["DEFRAC"]);
        Assert.Equal("F", v["DEMON"]);      // monnaie de la société
        var w = CreationDevis.Entete(Donnees(Client(), defauts: Tp with { Transporteur = 0 }), "CA", "BR", new DateTime(2026, 11, 6), "J");
        Assert.Equal(7, w["DETRS"]);
    }

    [Fact]
    public void Entete_prospect_et_devis_type()
    {
        var p = CreationDevis.Entete(Donnees(Client(transporteur: 0), client: 0, prospect: 88), "CA", "BR", new DateTime(2026, 11, 6), "J");
        Assert.Equal(0, p["RGEN"]);
        Assert.Equal(88, p["RPROSP"]);
        Assert.Equal("F", p["DEMON"]);
        Assert.Equal(5, p["DETRS"]);        // DTRANS nul → VDTRS
        Assert.Equal("", p["DEFAC"]);       // pas d'ajustement pour un prospect
        Assert.Equal(3, p["DELIEU"]);
        var t = CreationDevis.Entete(Donnees(null, client: 0, type: "T"), "CA", "BR", new DateTime(2026, 11, 6), "J");
        Assert.Equal(0, t["RCLI"]);
        Assert.False(t.ContainsKey("DECLAL"));
    }

    // ---------- Élément vierge (SPAVDF) ----------
    [Fact]
    public void Element_vierge_valeurs_par_defaut()
    {
        var v = CreationDevis.Element(Tp);
        Assert.Equal("O", v["DDFOND"]);
        Assert.Equal(3.5m, v["DDTFON"]);
        Assert.Equal(4, v["DDPAGE"]);
        Assert.Equal("D2", v["DDPLI"]);
        Assert.Equal("N", v["DDVIR"]);
        Assert.Equal(1, v["DDCON"]);
    }

    [Fact]
    public void Ajout_imposition_4_et_identiques()
    {
        var d = new Devis
        {
            LiasseParCarnet = 2, CarollGauche = 3, CarollGaucheDT = "O", CarollDroite = 0, CarollDroiteDT = "",
            typeProduit = new TypeProduit { MethodeImposition = "4" }, formatFini = new FormatFini(210.75m, 297.4m, 0m),
        };
        var a = CreationDevis.Ajout(d, Tp);
        Assert.Equal(5, a.Identiques);              // VAIDEM > 0 et VDIDEM ≠ O
        Assert.Equal(210m, a.LargeurTirage);        // Z-ADD 6,2 → 4,0
        Assert.Equal(297m, a.HauteurTirage);
        Assert.Equal(1, a.Poses);
        Assert.Equal(3, CreationDevis.Colonnes(a)["DDCAGL"]);
        Assert.Equal("O", CreationDevis.Colonnes(a)["DDCAGD"]);

        var b = CreationDevis.Ajout(d, Tp with { ElementIdentifiant = "O" });
        Assert.Equal(2, b.Identiques);              // liasses par carnet de l'en-tête
        d.typeProduit.MethodeImposition = "1";
        var c = CreationDevis.Ajout(d, Tp);
        Assert.Null(c.LargeurTirage);
        Assert.Null(c.Poses);
        Assert.False(CreationDevis.Colonnes(c).ContainsKey("DDPOSE"));
    }

    // ---------- Taux du pied (SPRECA) ----------
    private static readonly ParametresTauxPied Par = new(0.50m, 0.75m, 15.00m, 0.12m, 1.00m, 1.50m, 2.00m);

    [Fact]
    public void Taux_du_pied_client()
    {
        // W30 = (3 - 1) × 2 = 4 ; stockage 4 × 0,50 / 2 = 1,00 ; financiers (facturation 1) 4 × 0,75 / 2 = 1,50 ; 60 jours → TFM(8)
        var t = CreationDevis.TauxPied(Par, Client(), false, false, 3, 2, "1", 3.5m);
        Assert.Equal(1.00m, t.FraisStockage);
        Assert.Equal(1.50m, t.FraisFinanciers);
        Assert.Equal(2.00m, t.Ristourne);
        Assert.Equal(1.50m, t.Escompte);
        Assert.Equal(1.00m, t.MajorationReglement);
        Assert.Equal(15.00m, t.FraisAdministratifs);
        Assert.Equal(0.12m, t.Manutention);
        Assert.Equal(3.5m, t.Commission);
        Assert.Equal(0m, t.FraisGeneraux);
    }

    [Theory]
    [InlineData(120, 0, "2.00")]
    [InlineData(150, 0, "2.00")]
    [InlineData(90, 0, "1.50")]
    [InlineData(45, 0, "1.00")]
    [InlineData(30, 15, "1.00")]
    [InlineData(30, 31, "1.00")]
    [InlineData(30, 10, "0")]
    [InlineData(0, 0, "0")]
    public void Majoration_des_conditions_de_reglement(int jours, int le, string attendu)
    {
        var t = CreationDevis.TauxPied(Par, Client() with { NombreJours = jours, JourLe = le }, false, false, 0, 0, "", 0);
        Assert.Equal(decimal.Parse(attendu, System.Globalization.CultureInfo.InvariantCulture), t.MajorationReglement);
    }

    [Fact]
    public void Taux_du_pied_troncature_prospect_et_devis_type()
    {
        // W30 = 3 × 3 = 9 ; 9 × 0,33 = 2,97 ; / 2 = 1,485 → 1,48 ; facturation ≠ 1 : pas de frais financiers
        var t = CreationDevis.TauxPied(Par with { FraisStockageParMois = 0.33m }, Client(), false, false, 4, 3, "2", 0);
        Assert.Equal(1.48m, t.FraisStockage);
        Assert.Equal(0m, t.FraisFinanciers);
        // Prospect : ni ristourne ni escompte, majoration selon ses conditions
        var p = CreationDevis.TauxPied(Par, Client(), false, true, 0, 0, "", 0);
        Assert.Equal(0m, p.Ristourne);
        Assert.Equal(0m, p.Escompte);
        Assert.Equal(1.00m, p.MajorationReglement);
        // Devis type : rien du tiers
        var d = CreationDevis.TauxPied(Par, Client(), true, false, 0, 0, "", 0);
        Assert.Equal(0m, d.Ristourne);
        Assert.Equal(0m, d.MajorationReglement);
        Assert.Equal(15.00m, d.FraisAdministratifs);
    }

    // DEV100 : SELECT sur CNBJOU, « WHENGE 120 » (Devis2017 ne majorait qu'à 120 jours exactement)
    [Theory]
    [InlineData(150, 0, 3.0)]
    [InlineData(120, 0, 3.0)]
    [InlineData(90, 0, 2.0)]
    [InlineData(60, 0, 1.0)]
    [InlineData(45, 0, 1.0)]
    [InlineData(30, 15, 1.0)]
    [InlineData(30, 31, 1.0)]
    [InlineData(30, 10, 0.0)]
    [InlineData(100, 0, 0.0)]
    [InlineData(0, 0, 0.0)]
    public void Majoration_de_reglement_a_partir_de_120_jours(int jours, int jourLe, double attendu) =>
        Assert.Equal((decimal)attendu, CalculDev100.MajorationReglement(jours, jourLe, 1m, 2m, 3m));
}
