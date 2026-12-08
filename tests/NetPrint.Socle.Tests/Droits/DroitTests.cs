using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;

namespace NetPrint.Socle.Tests.Droits;

public class DroitTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Commandes.Creer")]
    [InlineData("commandes creer")]
    [InlineData("commandes")]
    public void Droit_refuse_un_code_mal_forme(string code)
    {
        Assert.Throws<ArgumentException>(() => new Droit(code, "LibellÃ©", "Groupe", new TraductionAncienne.ToujoursPermis()));
    }

    [Theory]
    [InlineData("commandes.creer")]
    [InlineData("commandes.forcer-encours")]
    public void Droit_accepte_un_code_bien_forme(string code)
    {
        var droit = new Droit(code, "LibellÃ©", "Groupe", new TraductionAncienne.ToujoursPermis());
        Assert.Equal(code, droit.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void Option_refuse_un_rang_hors_de_1_a_8(int rang)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TraductionAncienne.Option("DOS500C", rang));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void Option_accepte_les_rangs_1_et_8(int rang) => Assert.Equal(rang, new TraductionAncienne.Option("DOS500C", rang).Rang);

    [Fact]
    public void Option_refuse_un_programme_vide() =>
        Assert.Throws<ArgumentException>(() => new TraductionAncienne.Option("", 1));

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void OptionEtTotal_refuse_un_rang_hors_de_2_a_8(int rang)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TraductionAncienne.OptionEtTotal("DEV100", rang));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public void OptionEtTotal_accepte_les_rangs_2_et_8(int rang) =>
        Assert.Equal(rang, new TraductionAncienne.OptionEtTotal("DEV100", rang).Rang);

    [Fact]
    public void OptionEtTotal_refuse_un_programme_vide() =>
        Assert.Throws<ArgumentException>(() => new TraductionAncienne.OptionEtTotal("", 2));

    [Fact]
    public void AucunTotal_refuse_un_programme_vide() =>
        Assert.Throws<ArgumentException>(() => new TraductionAncienne.AucunTotal(""));

    [Fact]
    public void Droit_refuse_un_code_null() =>
        Assert.Throws<ArgumentException>(() => new Droit(null!, "L", "G", new TraductionAncienne.ToujoursPermis()));

    [Fact]
    public void AucunTotal_exige_au_moins_un_programme()
    {
        Assert.Throws<ArgumentException>(() => new TraductionAncienne.AucunTotal());
    }

    [Fact]
    public void AccesRefuse_est_une_regle_metier()
    {
        Assert.IsAssignableFrom<RegleMetierException>(new AccesRefuseException("x"));
    }

    [Fact]
    public void DescriptionModule_sans_droits_a_une_liste_vide()
    {
        var module = new DescriptionModule("X", "X", "/x", "", 1, typeof(DroitTests).Assembly);
        Assert.Empty(module.DroitsDeclares);
        Assert.Equal("", module.DroitAcces);
    }
}
