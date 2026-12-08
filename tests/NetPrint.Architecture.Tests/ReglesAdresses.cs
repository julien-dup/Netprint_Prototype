using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Facturation;
using NetPrint.Modules.Logistique;
using NetPrint.Modules.Production;
using NetPrint.Modules.SortiesFabrication;
using NetPrint.Modules.Ventes;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Web.Commun;

namespace NetPrint.Architecture.Tests;

// Règle du 27/11/2026 (CLAUDE.md, règle 7 ; docs/guide-technique/fondations/adresses-protegees.md) : une adresse qui porte
// un identifiant ne circule qu'en jeton (« j/<jeton> », « api/j/<jeton> »), lisible seulement par son utilisateur.
//   - tout écran à identifiant (@page avec paramètre) doit être retrouvé depuis son adresse claire (TableRoutes) ;
//   - le jeton ne se lit que pour la même société et le même profil ;
//   - un écran des modules ne lit jamais Navigation.Uri brute : l'adresse peut être un jeton (JetonsAdresses.Lisible) ;
//   - chaque module déclare son ou ses programmes PRT000P1 (DescriptionModule.Programme), sauf exception justifiée.
public partial class ReglesAdresses
{
    // À compléter à chaque nouveau module (comme ReglesArchitecture)
    private static readonly Assembly[] Modules =
    [
        typeof(NetPrint.Modules.Ventes.VentesModule).Assembly,
        typeof(NetPrint.Modules.Production.ProductionModule).Assembly,
        typeof(NetPrint.Modules.Logistique.LogistiqueModule).Assembly,
        typeof(NetPrint.Modules.Facturation.FacturationModule).Assembly,
        typeof(NetPrint.Modules.SortiesFabrication.SortiesFabricationModule).Assembly,
    ];

    [GeneratedRegex(@"\{(?<nom>[^}:?]+)(?::(?<contrainte>[^}?]+))?\??\}")]
    private static partial Regex Parametre();

    private static readonly UtilisateurConnecte Julien = new("NP11", 8, "PRINTOR", 411100, 0);

    [Fact]
    public void Chaque_ecran_a_identifiant_est_retrouve_depuis_son_adresse_claire()
    {
        var table = new TableRoutes(Modules);
        var fautifs = new List<string>();
        var ecrans = 0;
        foreach (var type in Modules.SelectMany(a => a.GetExportedTypes()).Where(t => typeof(IComponent).IsAssignableFrom(t)))
            foreach (var route in type.GetCustomAttributes<RouteAttribute>().Where(r => r.Template.Contains('{')))
            {
                ecrans++;
                var exemple = Parametre().Replace(route.Template.Trim('/'),
                    m => m.Groups["contrainte"].Value is "int" or "long" ? "123" : "A1");
                var trouve = table.Trouver(exemple);
                if (trouve?.Ecran != type) { fautifs.Add($"{type.Name} ({route.Template}) : {exemple}"); continue; }
                // Valeurs du type exact du paramètre de l'écran (incident du 27/11 : n° passé en long à un int)
                foreach (var (nom, valeur) in trouve.Parametres)
                {
                    var attendu = type.GetProperty(nom)!.PropertyType;
                    if (valeur.GetType() != (Nullable.GetUnderlyingType(attendu) ?? attendu))
                        fautifs.Add($"{type.Name}.{nom} : {valeur.GetType().Name} au lieu de {attendu.Name}");
                }
            }
        Assert.True(ecrans > 30, $"Écrans à identifiant trouvés : {ecrans}");
        Assert.True(fautifs.Count == 0,
            $"Écran à identifiant non retrouvé par TableRoutes (gabarit à prendre en charge) :{Environment.NewLine}{string.Join(Environment.NewLine, fautifs)}");
    }

    [Fact]
    public void Le_jeton_garde_l_adresse_et_ne_se_lit_que_par_son_utilisateur()
    {
        var jetons = new JetonsAdresses(new EphemeralDataProtectionProvider());
        const string claire = "ventes/devis/14119/0/1/C/saisie?mode=hypothese";

        var protegee = jetons.Proteger(Julien, claire);

        Assert.StartsWith("j/", protegee);
        Assert.EndsWith("?mode=hypothese", protegee);
        Assert.DoesNotContain("14119", protegee);
        Assert.Equal(claire, jetons.Clair(Julien, protegee));
        Assert.Equal(claire, jetons.Clair(Julien, "/" + protegee));
        Assert.Equal(claire, jetons.Lisible(protegee));
        Assert.Null(jetons.Clair(Julien with { Profil = "DENNIS" }, protegee));    // autre profil
        Assert.Null(jetons.Clair(Julien with { Societe = 29 }, protegee));         // autre société
        Assert.Null(jetons.Clair(Julien, protegee[..^20] + "?mode=hypothese"));   // jeton abîmé
        Assert.Null(jetons.Clair(Julien, "j/inventé"));
        Assert.Equal("ventes/devis", jetons.Clair(Julien, "/ventes/devis"));      // adresse non protégée : inchangée
    }

    [Fact]
    public void Le_jeton_d_une_api_garde_le_prefixe_api()
    {
        var jetons = new JetonsAdresses(new EphemeralDataProtectionProvider());

        var protegee = jetons.Proteger(Julien, "api/logistique/bl/3412/pdf?apercu=1");

        Assert.StartsWith("api/j/", protegee);
        Assert.Equal("api/logistique/bl/3412/pdf?apercu=1", jetons.Clair(Julien, protegee));
    }

    [Fact]
    public void Les_ecrans_des_modules_lisent_leur_adresse_en_clair()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "NetPrint_Prototype.slnx"))) dossier = dossier.Parent;
        Assert.True(dossier is not null, "Racine de la solution (NetPrint_Prototype.slnx) introuvable");
        var s = Path.DirectorySeparatorChar;
        var fautifs = Directory.EnumerateFiles(Path.Combine(dossier.FullName, "src", "Modules"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                        && !f.Contains($"{s}bin{s}") && !f.Contains($"{s}obj{s}"))
            .SelectMany(f => File.ReadLines(f).Select((ligne, i) => (f, ligne, i)))
            .Where(x => x.ligne.Contains("Navigation.Uri", StringComparison.Ordinal) && !x.ligne.Contains("Lisible(", StringComparison.Ordinal))
            .Select(x => $"{Path.GetFileName(x.f)}, ligne {x.i + 1}")
            .ToList();
        Assert.True(fautifs.Count == 0,
            "L'adresse d'un écran peut être un jeton : la lire par JetonsAdresses.Lisible(Navigation.ToBaseRelativePath(Navigation.Uri)) :"
            + Environment.NewLine + string.Join(Environment.NewLine, fautifs));
    }

    // Modules sans programme PRT000P1 identifié (27/11, liste de PRT000P1 relue avec Julien) : à compléter dès qu'un code existe
    private static readonly Dictionary<string, string> ModulesSansProgramme = new()
    {
        ["VENTES-CLIENTS"] = "aucun code PCxxx ni programme 5250 de consultation des clients dans PRT000P1",
        ["LOGISTIQUE-PREBL"] = "aucun code PCxxx ni programme 5250 des pré-BL palettes dans PRT000P1",
    };

    [Fact]
    public void Chaque_module_declare_son_programme_PRT000P1()
    {
        var services = new ServiceCollection().AddModuleVentes().AddModuleProduction().AddModuleLogistique().AddModuleFacturation()
            .AddModuleSortiesFabrication();
        var modules = services.Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>().ToList();
        Assert.NotEmpty(modules);
        var fautifs = modules.Where(m => m.Programmes.Count == 0 && m.DroitAcces == "" && !ModulesSansProgramme.ContainsKey(m.Code))
            .Select(m => $"{m.Code} ({m.Nom})").ToList();
        Assert.True(fautifs.Count == 0,
            "Déclarer le programme PRT000P1 du module (DescriptionModule.Programme : programme 5250 et/ou code PCxxx de l'application "
            + "WinDev remplacée) ou son droit d'accès (DescriptionModule.DroitAcces, service unique de droits), ou l'ajouter à ModulesSansProgramme avec la raison : " + string.Join(", ", fautifs));
        Assert.All(ModulesSansProgramme.Keys, code => Assert.Contains(modules, m => m.Code == code && m.Programmes.Count == 0 && m.DroitAcces == ""));
    }

    [Theory]
    [InlineData("ventes/devis/14119/0/1/C/saisie", "VENTES")]
    [InlineData("ventes/offres/envoi", "VENTES")]
    [InlineData("ventes/commandes/1234/A", "VENTES-COMMANDES")]
    [InlineData("production/dossiers/1234/A/entete", "PRODUCTION-DOSSIERS")]
    [InlineData("facturation/automatique", "FACTURATION")]
    [InlineData("logistique/bl/3412/pdf", "LOGISTIQUE-BL")]
    [InlineData("fabrication/sorties", "FABRICATION-SORTIES")]
    public void Module_d_une_adresse(string adresse, string code)
    {
        var services = new ServiceCollection().AddModuleVentes().AddModuleProduction().AddModuleLogistique().AddModuleFacturation()
            .AddModuleSortiesFabrication();
        var modules = services.Select(d => d.ImplementationInstance).OfType<DescriptionModule>().ToList();
        Assert.Equal(code, DescriptionModule.DeLAdresse(modules, adresse)?.Code);
    }
}
