using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Tests;

// Versions ouvertes à un opérateur : paramètre ATELIER / VERSIONS de la société et droits AUTO_* (conception § 6.4)
public class VersionsAtelierTests
{
    private static readonly VersionAtelier A = new("A", "Version A", "F1", "/atelier/a",
        [new(1, "Fonction a", "da", "/atelier/a/f"), new(2, "Masquée a", "dm", Masquee: true)]);
    private static readonly VersionAtelier B = new("B", "Version B", "F2", "/atelier/b", [new(1, "Fonction b", "db", "/atelier/b/f")]);
    private static readonly VersionAtelier[] Connues = [A, B];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Parametre_vide_ou_absent_aucune_version(string? parametre) =>
        Assert.Empty(VersionsAtelier.Autorisees(parametre, Connues, ["da", "db"]));

    [Fact]
    public void Une_version_avec_un_droit() =>
        Assert.Equal([A], VersionsAtelier.Autorisees("A", Connues, ["da"]));

    [Fact]
    public void Casse_espaces_doublons() =>
        Assert.Equal([A, B], VersionsAtelier.Autorisees(" a , B ,A", Connues, ["da", "db"]));

    [Fact]
    public void Ordre_du_parametre() =>
        Assert.Equal([B, A], VersionsAtelier.Autorisees("B,A", Connues, ["da", "db"]));

    [Fact]
    public void Code_inconnu_ignore_et_signale()
    {
        var signales = new List<string>();
        Assert.Equal([A], VersionsAtelier.Autorisees("A,ZZZ", Connues, ["da"], signales.Add));
        Assert.Equal(["ZZZ"], signales);
    }

    // Société à deux versions, opérateur avec des droits sur une seule : pas d'écran de choix (point d'attention 2)
    [Fact]
    public void Version_sans_droit_de_l_operateur_exclue() =>
        Assert.Equal([A], VersionsAtelier.Autorisees("A,B", Connues, ["da"]));

    [Fact]
    public void Fonctions_masquees_ne_comptent_pas() =>
        Assert.Empty(VersionsAtelier.Autorisees("A", Connues, ["dm"]));
}
