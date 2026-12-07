using NetPrint.Noyau.Utilisateurs;

namespace NetPrint.Noyau.Tests;

public class CorrespondancesEntraTests
{
    private const string Tenant = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Objet = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    private static CorrespondanceEntra Ligne(int societe, string profil) =>
        new(Tenant, Objet, societe, profil, "Essai", DateTime.Now, "ADMIN", null);

    [Fact]
    public void Resolution_prefere_la_ligne_de_la_societe()
    {
        var lignes = new[] { Ligne(0, "DLP"), Ligne(8, "DLP8") };
        Assert.Equal("DLP8", ResolutionProfil.Profil(lignes, 8));
        Assert.Equal("DLP", ResolutionProfil.Profil(lignes, 31));
    }

    [Fact]
    public void Resolution_sans_ligne_ni_toutes_donne_null()
    {
        Assert.Null(ResolutionProfil.Profil([Ligne(8, "DLP8")], 31));
        Assert.Null(ResolutionProfil.Profil([], 8));
    }

    [Fact]
    public void NormaliserGuid_accepte_majuscules_et_espaces()
    {
        Assert.Equal("3f2504e0-4f89-11d3-9a0c-0305e82c3301",
            ControleCorrespondance.NormaliserGuid(" 3F2504E0-4F89-11D3-9A0C-0305E82C3301 "));
        Assert.Null(ControleCorrespondance.NormaliserGuid("abc"));
        Assert.Null(ControleCorrespondance.NormaliserGuid(""));
    }

    [Fact]
    public void Erreurs_signale_chaque_zone()
    {
        Assert.Equal(4, ControleCorrespondance.Erreurs("x", "y", 10000, "PROFILTROPLONG").Count);
        Assert.Empty(ControleCorrespondance.Erreurs(Tenant, Objet, 0, "DLP"));
    }
}