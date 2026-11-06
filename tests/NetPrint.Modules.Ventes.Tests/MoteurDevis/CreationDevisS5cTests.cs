using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5c : contrôles 799 / 1727 / 1726 (SPCTR4), largeur de tirage par défaut en roto fixe (SPMACH), chemin de
// façonnage (78), représentant imposé par le profil, enseigne (1450)
public class CreationDevisS5cTests
{
    private static readonly ReferentielEntete Referentiel = new(
        new Dictionary<int, RepresentantDevis> { [12] = new(12, "DUPONT", 4.5m, 1.25m), [30] = new(30, "MARTIN", 3m, 1m) },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["JD"] = "JULIEN" },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private static readonly AdressesClient Client = new(false, AdresseLivraison.Vide, 0, 0, null,
        [new AdresseLivraison(12, "", "USINE", "ZI NORD", "", "37000", "TOURS", 2, "37")]);

    private static EtatEntete Valide() => new(
        "DEPLIANT", "", 20261105, "N", 0, "M. DURAND", "", "", 0, 12, 4.5m, "JD", 210, 297, 0, "M", 0, 0, 1, 0, 0,
        "E", 1, 0, "", 0, "", 5, "");

    private static List<string> Controler(EtatEntete e, ReferentielEntete r, int? impose = null) =>
        EnteteDevis.Controler(e, 5000, null, false, r, Client, null, 1, "1", false, impose);

    // ---------- SPCTR4 14013–14030 ----------
    [Theory]
    [InlineData(0, "O", "", 799)]
    [InlineData(4, "", "", 1727)]
    [InlineData(4, "X", "", 1727)]
    [InlineData(4, "N", "X", 1726)]
    [InlineData(4, "O", "D", 0)]
    [InlineData(4, "N", "G", 0)]
    [InlineData(4, "N", "", 0)]
    public void Pages_fond_perdu_et_depassant(int pages, string fond, string depassant, int attendu) =>
        Assert.Equal(attendu, ImpositionDevis.ControlerZonesElement(pages, fond, depassant));

    [Fact]
    public void Messages_des_controles()
    {
        Assert.Contains("(799)", ImpositionDevis.Message(799));
        Assert.Contains("(1727)", ImpositionDevis.Message(1727));
        Assert.Contains("(1726)", ImpositionDevis.Message(1726));
    }

    // ---------- SPMACH : MTTYPE 2, largeur de tirage par défaut seulement si RTYPD ≠ 2 ----------
    private static MachineImpression RotoFixe() => new()
    {
        Id = "R1",
        Type = TypeMachineImpression.rotoFixe,
        FormatMiniSupport = new FormatBase(100, 100, FormatBase.UNITEMM),
        FormatMaxiSupport = new FormatBase(700, 500, FormatBase.UNITEMM),
        FormatMaxiImpression = new FormatBase(750, 480, FormatBase.UNITEMM),
    };

    private static ElementDevis ElementSansTirage(string typeProduit) =>
        new(new Devis { Categorie = new CategorieProduit { Id = "01", produit = typeProduit } }, 1, "Corps")
        { formatTirage = new FormatBase(0, 0, FormatBase.UNITEMM) };

    [Fact]
    public void Roto_fixe_largeur_par_defaut_hors_continu()
    {
        // Produit plat : largeur maxi d'impression 750 prise par défaut, > largeur maxi 700 → 421
        Assert.Contains("(421)", ImpressionDevis.ControlerFormats(ElementSansTirage("4"), RotoFixe()));
        // Produit continu (type 2) : pas de largeur par défaut (DEV100), pas d'erreur
        Assert.Null(ImpressionDevis.ControlerFormats(ElementSansTirage("2"), RotoFixe()));
    }

    // ---------- Chemin de façonnage (SPCAT, 78) ----------
    [Fact]
    public void Chemin_de_faconnage_inexistant()
    {
        DonneesCreation D(bool inconnu) => new("T", 0, 0, 0, null, "EUR", "1", "Catalogues", "Brochures", new DefautsTypeProduit(), inconnu);
        Assert.Contains("(78)", CreationDevis.Controler(D(true)).Erreurs.Single());
        Assert.Empty(CreationDevis.Controler(D(false)).Erreurs);
    }

    [Fact]
    public void Chemin_garde_par_le_modele()
    {
        var d = new DemandeCreation("C", 411000, 12, 0, "", "", new DateTime(2026, 11, 6), 4512, "CH01");
        Assert.Equal("CH01", (d with { Categorie = "01" }).CheminFaconnage);
    }

    // ---------- Représentant imposé par le profil ----------
    [Fact]
    public void Representant_impose_remplace_celui_de_la_fiche_avec_son_taux()
    {
        var c = EnteteDevis.DefautsCopie(Valide(), new DefautsEnteteClient(false, 12, 2m, "JD", "N"), [], Referentiel, "B", "1", null, 30);
        Assert.Equal(30, c.Representant);
        Assert.Equal(3m, c.TauxCommission);
        var meme = EnteteDevis.DefautsCopie(Valide(), new DefautsEnteteClient(false, 12, 2m, "JD", "N"), [], Referentiel, "B", "1", null, 12);
        Assert.Equal(12, meme.Representant);
        Assert.Equal(2m, meme.TauxCommission);
    }

    [Fact]
    public void Representant_different_refuse_pour_un_profil_limite()
    {
        Assert.Contains(Controler(Valide(), Referentiel, 30), x => x.Contains("représentant 30"));
        Assert.Empty(Controler(Valide(), Referentiel, 12));
        Assert.Empty(Controler(Valide(), Referentiel));
    }

    // ---------- Enseigne (DEOPT4, 1450) ----------
    [Fact]
    public void Enseigne_controlee_si_societe_par_enseigne()
    {
        var r = Referentiel with { Enseignes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["A"] = "ENSEIGNE A" } };
        Assert.Contains(Controler(Valide() with { Enseigne = "B" }, r), x => x.Contains("(1450)"));
        Assert.Empty(Controler(Valide() with { Enseigne = "A" }, r));
        Assert.Empty(Controler(Valide(), r));
        // Société sans enseigne : zone non contrôlée
        Assert.Empty(Controler(Valide() with { Enseigne = "B" }, Referentiel));
    }

    [Fact]
    public void Enseigne_lue_et_ecrite_dans_DEOPT4()
    {
        var d = new Devis { Option4 = "a" };
        var e = EtatEntete.De(d);
        Assert.Equal("A", e.Enseigne);
        (e with { Enseigne = "C" }).Appliquer(d);
        Assert.Equal("C", d.Option4);
    }
}
