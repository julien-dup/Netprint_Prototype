using NetPrint.Socle.Modules;

namespace NetPrint.Socle.Tests;

public class DomainesModuleTests
{
    internal static DescriptionModule M(string code, int ordre, string domaine = "") =>
        new(code, code, "/" + code, "", ordre, typeof(DomainesModuleTests).Assembly, Domaine: domaine);

    [Fact]
    public void Bandes_dans_l_ordre_du_flux_et_autres_en_dernier()
    {
        var groupes = DomainesModule.Regrouper([
            M("FACT", 1, DomainesModule.Facturation),
            M("SANS", 0),
            M("BL", 6, DomainesModule.Logistique),
            M("DIVERS", 2, "Divers"),
            M("CDE", 2, DomainesModule.Ventes),
            M("LIV", 3, DomainesModule.Logistique),
            M("DEVIS", 1, DomainesModule.Ventes)]);

        Assert.Equal(["Ventes", "Logistique", "Facturation", "Divers", "Autres"], groupes.Select(g => g.Domaine));
        Assert.Equal(["DEVIS", "CDE"], groupes[0].Modules.Select(m => m.Code));
        Assert.Equal(["LIV", "BL"], groupes[1].Modules.Select(m => m.Code));
        Assert.Equal(["SANS"], groupes[4].Modules.Select(m => m.Code));
    }
}

public class ModulesOuvertsTests
{
    private static DescriptionModule M(string code) => DomainesModuleTests.M(code, 1);

    [Fact]
    public void Ordre_d_ouverture_et_derniere_adresse_conservee()
    {
        var o = new ModulesOuverts();
        o.Ouvrir(M("DEVIS"), "ventes/devis");
        o.Ouvrir(M("BL"), "logistique/bl");
        o.Ouvrir(M("DEVIS"), "ventes/devis/12/1/1/C");

        Assert.Equal(["DEVIS", "BL"], o.Liste.Select(x => x.Module.Code));
        Assert.Equal("ventes/devis/12/1/1/C", o.Liste[0].Adresse);

        o.Fermer("DEVIS");
        Assert.Equal("BL", Assert.Single(o.Liste).Module.Code);
    }

    [Fact]
    public void Au_dela_du_maximum_le_moins_recemment_utilise_est_retire()
    {
        var o = new ModulesOuverts();
        for (var i = 0; i < ModulesOuverts.Maximum; i++) o.Ouvrir(M("M" + i), "m" + i);
        o.Ouvrir(M("M0"), "m0/fiche");          // M0 réutilisé : M1 devient le moins récent
        o.Ouvrir(M("NOUVEAU"), "nouveau");

        Assert.Equal(ModulesOuverts.Maximum, o.Liste.Count);
        Assert.DoesNotContain(o.Liste, x => x.Module.Code == "M1");
        Assert.Equal("NOUVEAU", o.Liste[^1].Module.Code);
    }
}
