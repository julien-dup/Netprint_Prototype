using System.Reflection;
using NetArchTest.Rules;
using NetPrint.Modules.Ventes;
using NetPrint.Noyau;
using NetPrint.Socle.Session;

namespace NetPrint.Architecture.Tests;

// Règles du monolithe modulaire (cadrage, « Structure de la solution ») :
//   1. Dépendances dans un seul sens : Module → Noyau → Socle.
//   2. Deux modules ne se référencent jamais ; ils passent par les Contrats de l'autre.
//   3. Les écrans n'accèdent jamais à la base : ils passent par les services du module.
public class ReglesArchitecture
{
    private static readonly Assembly Socle = typeof(SessionNetPrint).Assembly;
    private static readonly Assembly Noyau = typeof(NoyauModule).Assembly;

    // À compléter à chaque nouveau module
    private static readonly Assembly[] Modules =
    [
        typeof(VentesModule).Assembly,
        typeof(NetPrint.Modules.Production.ProductionModule).Assembly,
        typeof(NetPrint.Modules.Logistique.LogistiqueModule).Assembly,
        typeof(NetPrint.Modules.Facturation.FacturationModule).Assembly,
        typeof(NetPrint.Modules.SortiesFabrication.SortiesFabricationModule).Assembly,
        typeof(NetPrint.Modules.Atelier.AtelierModule).Assembly,
        typeof(NetPrint.Modules.Atelier.ProduitsFinis.ProduitsFinisModule).Assembly,
        typeof(NetPrint.Modules.Atelier.StocksArticles.StocksArticlesModule).Assembly,
    ];

    public static TheoryData<string> NomsModules()
    {
        var donnees = new TheoryData<string>();
        foreach (var m in Modules) donnees.Add(m.GetName().Name!);
        return donnees;
    }

    private static Assembly Module(string nom) => Modules.Single(m => m.GetName().Name == nom);

    [Fact]
    public void Le_socle_ne_depend_ni_du_noyau_ni_des_modules()
    {
        var r = Types.InAssembly(Socle).ShouldNot().HaveDependencyOnAny("NetPrint.Noyau", "NetPrint.Modules").GetResult();
        Assert.True(r.IsSuccessful, Detail(r));
    }

    [Fact]
    public void Le_noyau_ne_depend_d_aucun_module()
    {
        var r = Types.InAssembly(Noyau).ShouldNot().HaveDependencyOn("NetPrint.Modules").GetResult();
        Assert.True(r.IsSuccessful, Detail(r));
    }

    [Theory]
    [MemberData(nameof(NomsModules))]
    public void Un_module_ne_reference_que_les_contrats_des_autres_modules(string nomModule)
    {
        var interdits = Module(nomModule).GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(n => n.StartsWith("NetPrint.Modules.")
                        && !n.EndsWith(".Contrats")
                        && !n.EndsWith(".Partage")   // Partage d'un module à client WebAssembly : contrats lisibles par le navigateur
                        && n != nomModule
                        // Famille de la tablette d'atelier (NetPrint.Modules.Atelier.<Famille>) : extension de son socle
                        && !(nomModule.StartsWith("NetPrint.Modules.Atelier.") && n == "NetPrint.Modules.Atelier"))
            .ToList();
        Assert.True(interdits.Count == 0, $"{nomModule} référence directement : {string.Join(", ", interdits)}");
    }

    [Theory]
    [MemberData(nameof(NomsModules))]
    public void Les_ecrans_n_accedent_jamais_a_la_base(string nomModule)
    {
        var r = Types.InAssembly(Module(nomModule))
            .That().ResideInNamespace($"{nomModule}.Ecrans")
            .ShouldNot().HaveDependencyOnAny("System.Data", "Npgsql", "NetPrint.Socle.Donnees", $"{nomModule}.Donnees")
            .GetResult();
        Assert.True(r.IsSuccessful, Detail(r));
    }

    private static string Detail(TestResult r) =>
        r.IsSuccessful ? "" : "Types en infraction : " + string.Join(", ", r.FailingTypeNames ?? []);

    // 4. Les connexions DB2 s'ouvrent par le point unique du Socle (cnx.OuvrirAsync / cnx.Ouvrir) : plafond de connexions
    //    simultanées et requête exécutée hors du fil de l'écran. Une ouverture directe (OpenAsync, Open) y échappe.
    [Fact]
    public void Les_connexions_Db2_s_ouvrent_par_le_Socle()
    {
        var racine = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(racine, "NetPrint_Prototype.slnx")))
            racine = Path.GetDirectoryName(racine) ?? throw new InvalidOperationException("Racine du dépôt introuvable.");
        string[] exclus = ["/obj/", "/bin/", "/NetPrint.Reprise/", "/NetPrint.ConversionOffres/", "/NetPrint.Socle/Donnees/"];

        var directes = Directory.EnumerateFiles(Path.Combine(racine, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(f => f.Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => !exclus.Any(f.Contains))
            .SelectMany(f => File.ReadLines(f).Select((ligne, i) => (f, i, ligne)))
            .Where(x => x.ligne.Contains(".OpenAsync(") || x.ligne.Contains(".Open()"))
            .Select(x => $"{x.f[(racine.Length + 1)..]}:{x.i + 1}")
            .ToList();

        Assert.True(directes.Count == 0, "Ouverture directe d'une connexion (utiliser cnx.OuvrirAsync) : " + string.Join(", ", directes));
    }
}
