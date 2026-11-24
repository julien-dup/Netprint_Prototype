using System.Text.RegularExpressions;

namespace NetPrint.Architecture.Tests;

// Règle du 24/11/2026 (README, règle 6 ; CLAUDE.md, règle 6) : toute grille est exportable vers Excel au clic droit.
//   - une grille est un <table class="grille"> : c'est ce que export.js (Web.Commun) reconnaît ;
//   - une liste longue passe par <LignesGrille> de Web.Commun, jamais <Virtualize> en direct : sinon seules les lignes
//     visibles seraient exportées.
// Vérifié sur les sources .razor des modules (les règles 1 à 3 le sont sur les assemblages).
public partial class ReglesGrilles
{
    // Tableaux qui ne sont pas des grilles (petits tableaux de mise en page), hors export
    private static readonly string[] TableauxHorsGrilles = ["tableau-envois", "tableau-montants", "grille-hypotheses"];

    [GeneratedRegex(@"<Virtualize\b")]
    private static partial Regex BaliseVirtualize();

    [GeneratedRegex(@"<table\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex BaliseTable();

    [GeneratedRegex(@"\bclass\s*=\s*""([^""]*)""")]
    private static partial Regex AttributClasse();

    private static IEnumerable<string> EcransDesModules()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "NetPrint_Prototype.slnx"))) dossier = dossier.Parent;
        Assert.True(dossier is not null, "Racine de la solution (NetPrint_Prototype.slnx) introuvable");
        var separateur = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(Path.Combine(dossier.FullName, "src", "Modules"), "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{separateur}bin{separateur}") && !f.Contains($"{separateur}obj{separateur}"));
    }

    private static string Relatif(string chemin) => chemin[(chemin.IndexOf($"{Path.DirectorySeparatorChar}src{Path.DirectorySeparatorChar}", StringComparison.Ordinal) + 1)..];

    [Fact]
    public void Aucun_ecran_n_utilise_Virtualize_en_direct()
    {
        var fautifs = EcransDesModules().Where(f => BaliseVirtualize().IsMatch(File.ReadAllText(f))).Select(Relatif).ToList();
        Assert.True(fautifs.Count == 0,
            $"Utiliser <LignesGrille> de Web.Commun (export Excel de toutes les lignes) au lieu de <Virtualize> : {string.Join(", ", fautifs)}");
    }

    [Fact]
    public void Les_tableaux_des_ecrans_sont_des_grilles()
    {
        var fautifs = new List<string>();
        foreach (var fichier in EcransDesModules())
        {
            foreach (Match table in BaliseTable().Matches(File.ReadAllText(fichier)))
            {
                var classe = AttributClasse().Match(table.Value);
                var classes = classe.Success ? classe.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
                if (!classes.Contains("grille") && !classes.Any(TableauxHorsGrilles.Contains))
                    fautifs.Add($"{Relatif(fichier)} : {table.Value}");
            }
        }
        Assert.True(fautifs.Count == 0,
            $"Une grille est un <table class=\"grille …\"> (export Excel au clic droit) :{Environment.NewLine}{string.Join(Environment.NewLine, fautifs)}");
    }
}
