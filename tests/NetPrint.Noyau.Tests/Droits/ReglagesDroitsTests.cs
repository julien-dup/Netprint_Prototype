using Microsoft.Extensions.Configuration;
using NetPrint.Noyau.Droits;

namespace NetPrint.Noyau.Tests.Droits;

public class ReglagesDroitsTests
{
    private static IConfiguration Config(string? modele) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(modele is null ? [] : new Dictionary<string, string?> { ["Droits:Modele"] = modele })
            .Build();

    [Fact]
    public void Absent_donne_Ancien() => Assert.Equal(ModeleDroits.Ancien, ReglagesDroits.Lire(Config(null)));

    [Theory]
    [InlineData("ancien")]
    [InlineData("Ancien")]
    [InlineData(" ANCIEN ")]
    public void Ancien_sans_tenir_compte_de_la_casse(string valeur) =>
        Assert.Equal(ModeleDroits.Ancien, ReglagesDroits.Lire(Config(valeur)));

    [Theory]
    [InlineData("Nouveau")]
    [InlineData("nouveau")]
    public void Nouveau_donne_Nouveau(string valeur)
    {
        Assert.Equal(ModeleDroits.Nouveau, ReglagesDroits.Lire(Config(valeur)));
        Assert.True(ReglagesDroits.NouveauDemande(Config(valeur)));
        Assert.False(ReglagesDroits.NouveauDemande(Config("Ancien")));
        Assert.False(ReglagesDroits.NouveauDemande(Config(null)));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("1")]
    [InlineData("Ancien,Nouveau")]
    public void Valeur_inconnue_refusee(string valeur)
    {
        var e = Assert.Throws<InvalidOperationException>(() => ReglagesDroits.Lire(Config(valeur)));
        Assert.Equal($"Droits:Modele inconnu : « {valeur} » (Ancien ou Nouveau).", e.Message);
    }
}
