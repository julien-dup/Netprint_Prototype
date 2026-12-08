using NetPrint.Noyau.Droits;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;

namespace NetPrint.Noyau.Tests.Droits;

public class CatalogueDroitsTests
{
    private static Droit D(string code) => new(code, "Libellé " + code, "Groupe", new TraductionAncienne.ToujoursPermis());

    private static DescriptionModule Module(string code, string droitAcces, params Droit[] droits) =>
        new(code, code, "/" + code, "x", 1, typeof(CatalogueDroitsTests).Assembly, DroitAcces: droitAcces, Droits: droits);

    [Fact]
    public void Reunit_les_droits_des_modules_et_du_noyau()
    {
        var catalogue = new CatalogueDroits([Module("a", "a.acces", D("a.acces"), D("a.x")), Module("b", "", D("b.y"))]);

        var codes = catalogue.Tous.Select(d => d.Code).ToHashSet();
        Assert.Contains("a.acces", codes);
        Assert.Contains("a.x", codes);
        Assert.Contains("b.y", codes);
        foreach (var d in DroitsNoyau.Tous) Assert.Contains(d.Code, codes);
        Assert.Equal("Libellé a.x", catalogue.Lire("a.x").Libelle);
    }

    [Fact]
    public void Droit_du_noyau_de_connexions_Microsoft()
    {
        var droit = new CatalogueDroits([]).Lire(DroitsNoyau.ConnexionsMicrosoft);
        Assert.Equal("Administration", droit.Groupe);
        Assert.Equal(new TraductionAncienne.LigneExigee("PRTENTRA"), droit.Ancien);
    }

    [Fact]
    public void Doublon_refuse()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            new CatalogueDroits([Module("a", "", D("a.x")), Module("b", "", D("a.x"))]));
        Assert.Equal("Droit déclaré deux fois : « a.x ».", e.Message);
    }

    [Fact]
    public void Doublon_avec_le_noyau_refuse() =>
        Assert.Throws<InvalidOperationException>(() => new CatalogueDroits([Module("a", "", D(DroitsNoyau.ConnexionsMicrosoft))]));

    [Fact]
    public void Droit_d_acces_non_declare_refuse() =>
        Assert.Throws<InvalidOperationException>(() => new CatalogueDroits([Module("a", "a.acces", D("a.x"))]));

    [Fact]
    public void Droit_d_acces_declare_par_un_autre_module_refuse() =>
        Assert.Throws<InvalidOperationException>(() =>
            new CatalogueDroits([Module("a", "b.acces", D("a.x")), Module("b", "", D("b.acces"))]));

    [Fact]
    public void Droit_d_acces_de_forme_Atelier_refuse()
    {
        var atelier = new Droit("a.acces", "Accès", "Groupe", new TraductionAncienne.Atelier("AUTO_PF"));
        var e = Assert.Throws<InvalidOperationException>(() => new CatalogueDroits([Module("a", "a.acces", atelier)]));
        Assert.Contains("forme Atelier", e.Message);
        Assert.Contains("a.acces", e.Message);
    }

    [Fact]
    public void Droit_de_forme_Atelier_accepte_hors_droit_d_acces()
    {
        var atelier = new Droit("a.saisir", "Saisir", "Groupe", new TraductionAncienne.Atelier("AUTO_PF"));
        var catalogue = new CatalogueDroits([Module("a", "a.acces", D("a.acces"), atelier)]);
        Assert.Same(atelier, catalogue.Lire("a.saisir"));
    }

    [Fact]
    public void Lire_un_droit_inconnu_leve()
    {
        var e = Assert.Throws<InvalidOperationException>(() => new CatalogueDroits([]).Lire("inconnu.droit"));
        Assert.Equal("Droit inconnu : « inconnu.droit ».", e.Message);
    }
}
