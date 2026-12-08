using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NetPrint.Modules.Facturation;
using NetPrint.Modules.Logistique;
using NetPrint.Modules.Production;
using NetPrint.Modules.SortiesFabrication;
using NetPrint.Modules.Ventes;
using NetPrint.Noyau;
using NetPrint.Noyau.Droits.Reprise;
using Xunit.Abstractions;

namespace NetPrint.Architecture.Tests;

// Simulation de la reprise des droits sur la base de test (NP11F, lecture seule), avec le catalogue de tous les modules :
// ce projet est le seul qui les référence tous. Rien n'est écrit en base ; le rapport est écrit dans le dossier temporaire.
// Ignoré sans connexion DB2 de test (ConnectionStrings:Db2 des user secrets de NetPrint.Web, ou variable d'environnement).
public class SimulationRepriseTests(ITestOutputHelper sortie)
{
    private static readonly IConfiguration Configuration = new ConfigurationBuilder()
        .AddUserSecrets("7f179701-3678-4b3f-b705-60054599b14e")   // UserSecretsId de NetPrint.Web
        .AddEnvironmentVariables()
        .Build();

    private sealed class SurLaBaseAttribute : FactAttribute
    {
        public SurLaBaseAttribute()
        {
            if (string.IsNullOrWhiteSpace(Configuration.GetConnectionString("Db2")))
                Skip = "Pas de connexion DB2 de test (ConnectionStrings:Db2) sur ce poste.";
        }
    }

    private sealed class EnvironnementProduction : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "NetPrint.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider Fournisseur()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Configuration);
        services.AddSingleton<IHostEnvironment>(new EnvironnementProduction());
        services.AddLogging();
        services.AddModuleVentes().AddModuleProduction().AddModuleLogistique().AddModuleFacturation().AddModuleSortiesFabrication();
        services.AddNoyau();
        return services.BuildServiceProvider();
    }

    [SurLaBase]
    public async Task La_reprise_simulee_repond_comme_aujourd_hui()
    {
        await using var fournisseur = Fournisseur();
        await using var portee = fournisseur.CreateAsyncScope();
        var rapport = await portee.ServiceProvider.GetRequiredService<ISimulationReprise>().SimulerAsync();

        var texte = rapport.Texte();
        var fichier = Path.Combine(Path.GetTempPath(), "netprint-reprise-simulation.txt");
        await File.WriteAllTextAsync(fichier, texte);
        sortie.WriteLine(texte);
        sortie.WriteLine("Rapport écrit dans " + fichier);

        // La comparaison n'est pas vide, et elle a rencontré des refus (sinon elle ne prouverait que « tout permis »)
        Assert.True(rapport.ComparaisonsDroits > 0 && rapport.ComparaisonsSocietes > 0 && rapport.ComparaisonsPortee > 0, "Comparaison vide.");
        Assert.True(rapport.DroitsRefusesAujourdhui > 0, "Aucun droit refusé aujourd'hui dans les données : la preuve serait vide.");
        Assert.True(rapport.SocietesRefuseesAujourdhui > 0, "Aucune société refusée aujourd'hui dans les données.");

        // La portée limitée n'est prouvée ici que si la base a un profil AI00F limité dans B000F : sinon c'est dit, pas tu
        if (rapport.PorteesLimiteesAujourdhui == 0)
            sortie.WriteLine("ATTENTION : aucune portée limitée aujourd'hui sur cette base ; la limite au représentant n'est prouvée que par les tests sans base.");

        // Seuls écarts admis : la portée d'un profil que la reprise a signalé « à trancher » (plusieurs lignes B000F divergentes,
        // dont la lecture d'aujourd'hui prend une au hasard)
        var aTrancher = rapport.Reprise.Constats.Where(c => c.Nature == "Représentant à trancher").Select(c => c.Sujet).ToHashSet();
        var inattendus = rapport.Ecarts.Where(e => e.Sujet != "portée des données" || !aTrancher.Contains($"{e.Profil}, société {e.Societe}")).ToList();
        Assert.True(inattendus.Count == 0, $"{inattendus.Count} écart(s) inattendu(s) :\n" + string.Join("\n", inattendus.Take(40)));
    }
}
