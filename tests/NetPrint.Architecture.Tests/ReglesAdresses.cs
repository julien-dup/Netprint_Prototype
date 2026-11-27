using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using NetPrint.Socle.Session;
using NetPrint.Web.Commun;

namespace NetPrint.Architecture.Tests;

// Règle du 27/11/2026 (CLAUDE.md, règle 7 ; docs/guide-technique/fondations/adresses-protegees.md) : une adresse qui porte
// un identifiant ne circule qu'en jeton (« j/<jeton> », « api/j/<jeton> »), lisible seulement par son utilisateur.
//   - tout écran à identifiant (@page avec paramètre) doit être retrouvé depuis son adresse claire (TableRoutes) ;
//   - le jeton ne se lit que pour la même société et le même profil ;
//   - un écran des modules ne lit jamais Navigation.Uri brute : l'adresse peut être un jeton (JetonsAdresses.Lisible).
public partial class ReglesAdresses
{
    // À compléter à chaque nouveau module (comme ReglesArchitecture)
    private static readonly Assembly[] Modules =
    [
        typeof(NetPrint.Modules.Ventes.VentesModule).Assembly,
        typeof(NetPrint.Modules.Production.ProductionModule).Assembly,
        typeof(NetPrint.Modules.Logistique.LogistiqueModule).Assembly,
        typeof(NetPrint.Modules.Facturation.FacturationModule).Assembly,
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
                if (table.Trouver(exemple)?.Ecran != type) fautifs.Add($"{type.Name} ({route.Template}) : {exemple}");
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
}
