using Microsoft.Extensions.Hosting;
using NetPrint.Noyau.Utilisateurs;
using NSubstitute;

namespace NetPrint.Noyau.Tests;

// Lecture PRT000P1 « ligne explicite » (droits nouveaux à refus par défaut : PRTENTRA, familles MCP). Lecture seule.
public class DroitsProgrammesDb2Tests
{
    [FactDb2]
    public async Task Profil_sans_ligne_ni_groupe_donne_null()
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        var droits = new DroitsProgrammesDb2(BaseDeTest.Configuration, env);
        // Profil inventé : absent d'AI00F (donc sans groupe) et sans ligne PRT000P1
        Assert.Null(await droits.LireExplicitesAsync(FamillesMcp.ProgrammeAdministration, "ZZESSAIENT"));
        Assert.Same(OptionsProgramme.Aucune, await droits.LireAsync(FamillesMcp.ProgrammeAdministration, "ZZESSAIENT"));
    }
}
