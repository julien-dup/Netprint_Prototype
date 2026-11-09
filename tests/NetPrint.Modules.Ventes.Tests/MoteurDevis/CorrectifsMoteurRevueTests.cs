using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Revue du module devis (09/11) : écarts du moteur avec DEV100 corrigés
public class CorrectifsMoteurRevueTests
{
    private static ElementDevis Feuille4Sur4() => new(new Devis(), 1, "Intérieur")
    {
        FeuilleOuBobine = "F", CouleursRecto = 4, CouleursVerso = 4, VersoIdentique = "N", FraisFixesMultiplies = "N", Poses = 1,
        formatTirage = new FormatBase(450, 640),
    };

    [Fact]
    public void Gache_par_groupe_diminuee_de_la_retiration_seulement_en_methode_2()
    {
        // MULGACFIX : 8 groupes (4/4), 50 tours par groupe ; méthode 2 (PGMETHG) : retiration (min 4, 4) déduite
        var ri = new RubriqueImpression { GacheFixeParGroupe = 50 };
        Assert.Equal(200, PapierMachineDevis.GacheImpression(Feuille4Sur4(), ri, 0, retirationDeduite: true));
        Assert.Equal(400, PapierMachineDevis.GacheImpression(Feuille4Sur4(), ri, 0, retirationDeduite: false));
    }

    [Fact]
    public void Frais_generaux_du_papier_client_selon_le_type_de_produit()
    {
        Assert.True(CalculDev100.BaseFraisGenerauxPapier("A", null));
        Assert.False(CalculDev100.BaseFraisGenerauxPapier("S", new TypeProduit()));
        Assert.True(CalculDev100.BaseFraisGenerauxPapier("C", new TypeProduit { FraisGenerauxPapierClient = true }));
        Assert.False(CalculDev100.BaseFraisGenerauxPapier("C", new TypeProduit { FraisGenerauxPapierClient = false }));
    }

    [Fact]
    public void Critere_tours_avec_la_gache_variable()
    {
        // 10 000 ex., 1 pose, gâche 5 % : E4NTR = 10 500 (Devis2017 : 10 000)
        var e = new ElementDevis(new Devis { Quantite = 10000 }, 1, "Intérieur") { Quantite = 10000, ElementsIdentiques = 1, Poses = 1, GacheVariable = 5,
            formatTirage = new FormatBase(450, 300) };
        Assert.Equal(10500, CriteresTableau.Valeur("TR", e, null, 0));
    }

    [Fact]
    public void Criteres_de_hauteur_en_pouces_convertis_en_millimetres()
    {
        // Hauteur de tirage 114 = 11 pouces 4/6 = 296 mm (poucetomm)
        var e = new ElementDevis(new Devis { CodeHauteur = "P" }, 1, "Intérieur") { formatTirage = new FormatBase(450, 114) };
        Assert.Equal(296, CriteresTableau.Valeur("HT", e, null, 0));
        Assert.Equal(450 * 296 / 100m, CriteresTableau.Valeur("ST", e, null, 0));
    }

    [Fact]
    public void Criteres_du_format_fini_comme_tabmac()
    {
        // Hauteur de l'élément nulle : format du devis (E1) ; mm tronqués (HAUM 4,0) ; surface tronquée puis arrondie
        var d = new Devis { formatFini = new FormatFini(210.75m, 297.4m, 0) };
        var e = new ElementDevis(d, 1, "Intérieur") { formatFini = new FormatFini(100, 0, 0) };
        Assert.Equal(297, CriteresTableau.Valeur("HF", e, null, 0));
        Assert.Equal(210.75m + 297, CriteresTableau.Valeur("AB", e, null, 0));
        Assert.Equal(625.93m, CriteresTableau.Valeur("SF", e, null, 0));
    }

    [Fact]
    public void Critere_feuilles_au_centieme()
    {
        // 1 001 tours sur 2 feuilles : 500,50 (DIV(H) dans ABCORD 10,2)
        var e = new ElementDevis(new Devis { Quantite = 1001 }, 1, "Intérieur") { Quantite = 1001, ElementsIdentiques = 1, Poses = 1, NbFeuilles = 2,
            formatTirage = new FormatBase(450, 300) };
        Assert.Equal(500.5m, CriteresTableau.Valeur("FE", e, null, 0));
    }
}
