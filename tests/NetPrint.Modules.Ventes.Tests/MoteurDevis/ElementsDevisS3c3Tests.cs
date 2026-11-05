using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Copie d'élément, texte libre et frais annexes (lot S3c-3)
public class ElementsDevisS3c3Tests
{
    private static ElementDevis Element()
    {
        var devis = new Devis { Quantite = 5000 };
        var e = new ElementDevis(devis, 2, "Couverture") { Poses = 4, Quantite = 5000, TailleFondPerdu = 3, PapierStocke = "O" };
        e.support = new SupportDevis { PrixAchat = 1.5m };
        var etape = new EtapeProcess(e) { Ordre = 10, Etape = "IMP" };
        var rub = new RubriqueChoisie(etape) { DetailAConstituer = false };
        rub.Reponses[0] = 7;
        rub.LignesFabrication.Add(new LigneFabricationOperation(e) { Nombre = 2, Cadence = 4000, NumeroLigne = 5, GacheProgressive = 1.5m });
        etape.RubriquesChoisies.Add(rub);
        e.EtapesProcess.Add(etape);
        e.LignesImpression.Add(new LigneFabricationOperation(e) { Cadence = 9000, NumeroLigne = 1 });
        e.TexteLibre.Add(new LigneTexteLibre(1, "Pelliculage mat", true));
        e.ImpressionAConstituer = false;
        e.CadenceARecalculer = false;
        return e;
    }

    [Fact]
    public void Copie_complete_et_independante()
    {
        var e = Element();
        var c = ElementsDevis.Copier(e, 7);
        Assert.Equal(7, c.Id);
        Assert.Equal("copie Couverture", c.Designation);
        Assert.Equal(3, c.TailleFondPerdu);
        Assert.Equal("O", c.PapierStocke);
        Assert.False(c.ImpressionAConstituer);
        Assert.False(c.CadenceARecalculer);
        var l = Assert.Single(c.EtapesProcess[0].RubriquesChoisies[0].LignesFabrication);
        Assert.Equal(5, l.NumeroLigne);
        Assert.Equal(1.5m, l.GacheProgressive);
        Assert.Same(c, l.Element);
        Assert.Equal(1, c.LignesImpression[0].NumeroLigne);
        Assert.Equal(7m, c.EtapesProcess[0].RubriquesChoisies[0].Reponses[0]);
        // Support et texte recopiés, pas partagés
        Assert.NotSame(e.support, c.support);
        c.support.PrixAchat = 9;
        Assert.Equal(1.5m, e.support.PrixAchat);
        c.TexteLibre[0].Texte = "autre";
        Assert.Equal("Pelliculage mat", e.TexteLibre[0].Texte);
    }

    [Fact]
    public void Designation_de_copie_tronquee_a_25() =>
        Assert.Equal("copie Une très longue dés", ElementsDevis.DesignationCopie("Une très longue désignation"));

    [Fact]
    public void Texte_normalise_jusqu_a_la_derniere_ligne_non_vide()
    {
        var lignes = new List<LigneTexteLibre>
        {
            new(0, "  ligne 1   ", false), new(0, "", false), new(0, new string('x', 80), true), new(0, "  ", false), new(0, "", false),
        };
        var n = ElementsDevis.Normaliser(lignes, 50);
        Assert.Equal(3, n.Count);
        Assert.Equal("  ligne 1", n[0].Texte);
        Assert.Equal(74, n[2].Texte.Length);
        Assert.True(n[2].Gras);
        Assert.Equal(new[] { 1, 2, 3 }, n.Select(x => x.NumeroLigne));
        Assert.True(ElementsDevis.TextesIdentiques(lignes, n, 50));
        Assert.Single(ElementsDevis.Normaliser(lignes, 1));
    }

    [Theory]
    [InlineData(3, "10.00", "0", "30.00")]
    [InlineData(3, "3.33", "15", "11.48")]     // 11,4885 tronqué
    [InlineData(0, "10", "0", "0")]
    public void Prix_de_vente_des_frais(int qte, string pu, string marge, string attendu)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(decimal.Parse(attendu, c), FraisAnnexesDevis.PrixVente(qte, decimal.Parse(pu, c), decimal.Parse(marge, c)));
    }

    [Fact]
    public void Controle_des_frais_spctl19()
    {
        var articles = new Dictionary<string, string> { ["TRANSP"] = "Transport express" };
        var ok = new List<LigneFrais> { new() { Article = "transp", Quantite = 2, PrixUnitaire = 10, Marge = 10 }, new() };
        Assert.Null(FraisAnnexesDevis.Controler(ok, articles));
        Assert.Equal("Transport express", ok[0].Designation);
        Assert.Equal(22m, ok[0].PrixVente);

        Assert.Contains("article ou désignation", FraisAnnexesDevis.Controler([new() { Quantite = 1, PrixUnitaire = 1 }], articles));
        Assert.Contains("quantité", FraisAnnexesDevis.Controler([new() { Designation = "x", PrixUnitaire = 1 }], articles));
        Assert.Contains("inconnu", FraisAnnexesDevis.Controler([new() { Article = "ZZ", Quantite = 1, PrixUnitaire = 1 }], articles));
        Assert.Contains("prix unitaire", FraisAnnexesDevis.Controler([new() { Designation = "x", Quantite = 1 }], articles));
    }
}
