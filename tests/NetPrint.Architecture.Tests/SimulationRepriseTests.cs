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
        var rapport = await portee.ServiceProvider.GetRequiredService<IRepriseDroits>().SimulerAsync();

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
        // Écart voulu (décision de David du 09/12/2026) : le profil NP11, livré avec NetPrint, reçoit l'administration des
        // utilisateurs et des connexions sur toutes les sociétés, quoi que dise l'ancien système (constat « Administrateur livré »)
        static bool AdministrateurLivre(NetPrint.Noyau.Droits.Reprise.EcartReprise e) =>
            // … et l'accès aux sociétés que l'ancien système lui interdisait, avec ce qu'il y gagne : tout ce qu'il gagne est voulu
            e.Profil == NetPrint.Noyau.Droits.Reprise.RepriseDroits.ProfilAdministrateur && e.Aujourdhui == "refusé";
        var inattendus = rapport.Ecarts.Where(e => !AdministrateurLivre(e))
            .Where(e => e.Sujet != "portée des données" || !aTrancher.Contains($"{e.Profil}, société {e.Societe}")).ToList();
        Assert.True(inattendus.Count == 0, $"{inattendus.Count} écart(s) inattendu(s) :\n" + string.Join("\n", inattendus.Take(40)));
    }

    // Écrit dans les tables DRT* de la base de test (données d'essai : rien d'autre n'est touché) : à la demande
    private sealed class EcritureSurLaBaseAttribute : FactAttribute
    {
        public EcritureSurLaBaseAttribute()
        {
            if (string.IsNullOrWhiteSpace(Configuration.GetConnectionString("Db2")))
                Skip = "Pas de connexion DB2 de test (ConnectionStrings:Db2) sur ce poste.";
            else if (Environment.GetEnvironmentVariable("NETPRINT_TESTS_ECRITURE") != "1")
                Skip = "Écrit dans les tables DRT* de NP11F : lancer avec NETPRINT_TESTS_ECRITURE=1 (tables créées par le script db/db2/20261208-1700).";
        }
    }

    // La reprise écrite, relue dans la base et rejouée : mêmes réponses qu'aujourd'hui, mêmes identifiants au second passage
    [EcritureSurLaBase]
    public async Task La_reprise_ecrite_puis_rejouee_repond_comme_aujourd_hui()
    {
        await using var fournisseur = Fournisseur();
        await using var portee = fournisseur.CreateAsyncScope();
        var reprise = portee.ServiceProvider.GetRequiredService<IRepriseDroits>();

        var premier = await reprise.ExecuterAsync("TESTS");
        var second = await reprise.ExecuterAsync("TESTS");
        sortie.WriteLine(second.Texte());

        Assert.NotNull(premier.Ecriture);
        Assert.Equal(0, second.Ecriture!.UtilisateursCrees);                  // rejouée : tout le monde est retrouvé par son origine
        Assert.Equal(0, second.Ecriture.UtilisateursRetires);
        Assert.Equal(0, second.Ecriture.ServicesCrees);
        Assert.Equal(premier.Reprise.Modele.Utilisateurs.Select(u => (u.Id, u.Origine)), second.Reprise.Modele.Utilisateurs.Select(u => (u.Id, u.Origine)));
        Assert.Equal(premier.Reprise.Modele.Presences.Count, second.Reprise.Modele.Presences.Count);
        Assert.Equal(premier.Reprise.Modele.Exceptions.Count, second.Reprise.Modele.Exceptions.Count);
        Assert.True(second.ComparaisonsDroits > 0 && second.DroitsRefusesAujourdhui > 0, "Comparaison vide.");

        var aTrancher = second.Reprise.Constats.Where(c => c.Nature == "Représentant à trancher").Select(c => c.Sujet).ToHashSet();
        var inattendus = second.Ecarts.Where(e => e.Sujet != "portée des données" || !aTrancher.Contains($"{e.Profil}, société {e.Societe}")).ToList();
        Assert.True(inattendus.Count == 0, $"{inattendus.Count} écart(s) inattendu(s) :\n" + string.Join("\n", inattendus.Take(40)));
    }
}
