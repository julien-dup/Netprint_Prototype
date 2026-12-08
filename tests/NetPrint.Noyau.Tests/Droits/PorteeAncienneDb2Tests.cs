using NetPrint.Noyau.Droits;
using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Tests.Droits;

// Traduction d'une ligne B000F en portée (PorteeAncienneDb2.Depuis), sans base : NP11F n'a aucun profil limité exploitable,
// cette lecture n'est donc prouvée que par ces tests (le SQL, lui, est celui d'origine)
public class PorteeAncienneDb2Tests
{
    [Fact]
    public void Pas_de_ligne_donne_tout() => Assert.Equal(Portee.Tout, PorteeAncienneDb2.Depuis(null, 0));

    [Fact]
    public void Profil_limite_avec_representant_est_limite_a_ce_representant() =>
        Assert.Equal(new Portee(true, 12), PorteeAncienneDb2.Depuis("O", 12));

    [Fact]
    public void Profil_limite_sans_representant_reste_limite_au_representant_0() =>
        Assert.Equal(new Portee(true, 0), PorteeAncienneDb2.Depuis("O", 0));

    [Theory]
    [InlineData("N")]
    [InlineData("")]
    [InlineData("o")]
    public void ILIMIT_autre_que_O_donne_tout_representant_ignore(string ilimit) =>
        Assert.Equal(Portee.Tout, PorteeAncienneDb2.Depuis(ilimit, 12));
}
