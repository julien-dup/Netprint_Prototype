using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.Tests;

// Version de la requête : celle de la session si elle est encore ouverte, sinon la seule ouverte (conception § 6.4)
public class VersionCouranteTests
{
    private static readonly VersionAtelier A = new("A", "Version A", "F1", "/atelier/a", [new(1, "Fonction a", "da", "/atelier/a/f")]);
    private static readonly VersionAtelier B = new("B", "Version B", "F2", "/atelier/b", [new(1, "Fonction b", "db", "/atelier/b/f")]);

    // Tablette connectée avant le lot S0 : pas de version dans la session, une seule ouverte (point d'attention 1)
    [Fact]
    public void Session_sans_version_et_une_seule_version_autorisee_la_prend() => Assert.Same(A, VersionCourante.Choisir("", [A]));

    [Fact]
    public void Session_sans_version_et_deux_versions_aucune() => Assert.Null(VersionCourante.Choisir("", [A, B]));

    // Version retirée du paramètre de la société après la connexion (point d'attention 4)
    [Fact]
    public void Version_de_session_retiree_du_parametre_aucune() => Assert.Null(VersionCourante.Choisir("B", [A]));

    [Fact]
    public void Version_de_session_autorisee_la_renvoie() => Assert.Same(B, VersionCourante.Choisir("b", [A, B]));

    [Fact]
    public void Aucune_version_ouverte_aucune() => Assert.Null(VersionCourante.Choisir("", []));
}
