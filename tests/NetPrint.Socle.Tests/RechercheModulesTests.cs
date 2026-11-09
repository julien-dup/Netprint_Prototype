using NetPrint.Socle.Modules;

namespace NetPrint.Socle.Tests;

// Lot Portail-c : modules trouvés par la recherche du haut
public class RechercheModulesTests
{
    private static DescriptionModule M(string code, string nom, int ordre, string domaine, string description) =>
        new(code, nom, "/" + code, "", ordre, typeof(RechercheModulesTests).Assembly, description, domaine);

    private static readonly DescriptionModule[] Modules =
    [
        M("FACT", "Factures", 8, DomainesModule.Facturation, "Consultation des factures et avoirs."),
        M("BL", "Bons de livraison", 6, DomainesModule.Logistique, "Bons de livraison : consultation, saisie, BL divers."),
        M("PREBL", "Pré-BL palettes", 5, DomainesModule.Logistique, "Pré-BL des palettes code-barre."),
        M("LIV", "Livraisons à effectuer", 3, DomainesModule.Logistique, "Lignes à livrer : création du BL et fiche de préparation."),
        M("DEVIS", "Devis", 1, DomainesModule.Ventes, "Devis : consultation, saisie. À venir : création, offres."),
    ];

    private static string[] Codes(string saisie) =>
        RechercheGlobale.RechercherModules(Modules, saisie).Select(m => m.Code).ToArray();

    [Fact]
    public void Sigle_du_nom_en_premier_puis_nom_puis_description()
    {
        Assert.Equal(new[] { "BL", "PREBL", "LIV" }, Codes("BL"));
    }

    [Theory]
    [InlineData("creation")]
    [InlineData("Création")]
    public void Partie_a_venir_de_la_description_ignoree_et_accents_ignores(string saisie)
    {
        Assert.Equal(new[] { "LIV" }, Codes(saisie));
    }

    [Fact]
    public void Tous_les_mots_doivent_commencer_un_mot_du_module()
    {
        Assert.Equal(new[] { "BL" }, Codes("bons liv"));
        Assert.Empty(Codes("bons factures"));
    }

    [Fact]
    public void Debut_de_mot_et_domaine()
    {
        Assert.Equal(new[] { "FACT" }, Codes("fact"));
        Assert.Equal(new[] { "DEVIS" }, Codes("ventes"));
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("d")]
    [InlineData("")]
    public void Numero_ou_saisie_trop_courte_ne_cherche_pas_les_modules(string saisie)
    {
        Assert.Empty(Codes(saisie));
    }
}
