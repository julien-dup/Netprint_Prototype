using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Modules.Logistique.Services;

namespace NetPrint.Modules.Logistique.Tests;

// Éléments à facturer en plus d'un élément de BL (EXP011, F10 d'EXP010) : règles sans base
public class ReglesEnPlusTests
{
    private static readonly Dictionary<string, CodeLigneFacture> Codes = new()
    {
        ["A"] = new("A", "V", "VENTE"), ["B"] = new("B", "V", "AUTRE VENTE"), ["P"] = new("P", "P", "PORT TAXABLE"),
        ["9"] = new("9", "T", "TEXTE"), ["X"] = new("X", "T", "AUTRE TEXTE"), ["R"] = new("R", "R", "REMISE"),
    };
    private static readonly HashSet<string> Unites = ["UN", "LT", "LC"];
    private static readonly Dictionary<(string, string), ArticleEnPlus> Articles = new()
    {
        [("FRAIS", "")] = new("FRAIS DE CALAGE", false, false),
        [("STOCK", "")] = new("ETUI", true, false),
        [("VIEUX", "")] = new("ANCIEN", false, true),
    };

    private static List<string> Controler(params ElementEnPlus[] lignes) =>
        ReglesEnPlus.Controler(ReglesEnPlus.Normaliser(lignes, "A"), Codes, Unites, Articles);

    [Fact]
    public void Lignes_vides_retirees_et_code_de_vente_du_dossier_par_defaut()
    {
        var lignes = ReglesEnPlus.Normaliser(
            [new ElementEnPlus { CodeLigne = "A" }, new ElementEnPlus { Article = " frais ", Quantite = 2, Unite = "un", PrixUnitaire = 10 }, new ElementEnPlus { Designation = "   " }], "A");
        var l = Assert.Single(lignes);
        Assert.Equal(("A", "FRAIS", "UN"), (l.CodeLigne, l.Article, l.Unite));
    }

    [Fact]
    public void Vente_complete_et_designation_de_l_article()
    {
        var l = new ElementEnPlus { CodeLigne = "A", Article = "FRAIS", Quantite = 2, Unite = "UN", PrixUnitaire = 10 };
        Assert.Empty(Controler(l));
        Assert.Equal("FRAIS DE CALAGE", l.Designation);
        Assert.Empty(Controler(new ElementEnPlus { CodeLigne = "A", Article = ReglesEnPlus.ArticleDivers, Designation = "DIVERS", Unite = "LT", PrixUnitaire = 50 }));
    }

    [Theory]
    [InlineData("", 2, "UN", 10, "l'article est obligatoire")]
    [InlineData("INCONNU", 2, "UN", 10, "n'existe pas")]
    [InlineData("STOCK", 2, "UN", 10, "géré en stock")]
    [InlineData("VIEUX", 2, "UN", 10, "remplacé")]
    [InlineData("FRAIS", 0, "UN", 10, "quantité est obligatoire")]
    [InlineData("FRAIS", 2, "", 10, "unité est obligatoire")]
    [InlineData("FRAIS", 2, "XX", 10, "unité « XX » n'existe pas")]
    [InlineData("FRAIS", 2, "UN", 0, "prix unitaire est obligatoire")]
    public void Vente_incomplete_refusee(string article, int quantite, string unite, int prix, string message)
    {
        var erreurs = Controler(new ElementEnPlus { CodeLigne = "A", Article = article, Quantite = quantite, Designation = "X", Unite = unite, PrixUnitaire = prix });
        Assert.Contains(erreurs, e => e.StartsWith("Élément en plus 1 : ") && e.Contains(message));
    }

    [Fact]
    public void Meme_code_de_vente_sur_toutes_les_lignes_et_quantite_reprise_de_la_precedente()
    {
        var seconde = new ElementEnPlus { CodeLigne = "A", Article = "FRAIS", Unite = "UN", PrixUnitaire = 5 };
        Assert.Empty(Controler(new ElementEnPlus { CodeLigne = "A", Article = "FRAIS", Quantite = 3, Unite = "UN", PrixUnitaire = 10 }, seconde));
        Assert.Equal(3, seconde.Quantite);
        var erreurs = Controler(new ElementEnPlus { CodeLigne = "A", Article = "FRAIS", Quantite = 3, Unite = "UN", PrixUnitaire = 10 },
            new ElementEnPlus { CodeLigne = "B", Article = "FRAIS", Quantite = 3, Unite = "UN", PrixUnitaire = 10 });
        Assert.Contains(erreurs, e => e.StartsWith("Élément en plus 2 : ") && e.Contains("même sur toutes les lignes"));
    }

    [Fact]
    public void Port_texte_et_remise()
    {
        var port = new ElementEnPlus { CodeLigne = "P", PrixUnitaire = 25 };
        Assert.Empty(Controler(port));
        Assert.Equal("PORT TAXABLE", port.Designation);
        Assert.NotEmpty(Controler(new ElementEnPlus { CodeLigne = "P", Quantite = 1, PrixUnitaire = 25 }));
        Assert.Empty(Controler(new ElementEnPlus { CodeLigne = "9", Designation = "LIVRE EN DEUX FOIS" }));
        Assert.NotEmpty(Controler(new ElementEnPlus { CodeLigne = "9", Designation = "TEXTE", PrixUnitaire = 1 }));
        Assert.Contains(Controler(new ElementEnPlus { CodeLigne = "X", Designation = "TEXTE" }), e => e.Contains("code ligne 9"));
        Assert.Contains(Controler(new ElementEnPlus { CodeLigne = "R", PrixUnitaire = 5 }), e => e.Contains("non autorisé"));
        Assert.Contains(Controler(new ElementEnPlus { CodeLigne = "Z", PrixUnitaire = 5 }), e => e.Contains("n'existe pas"));
    }
}
