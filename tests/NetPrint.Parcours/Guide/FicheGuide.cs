using System.Text;
using Microsoft.Playwright;

namespace NetPrint.Parcours.Guide;

// Guide utilisateur produit par les parcours (essai du 02/12) : un parcours joue une tâche dans l'application réelle et
// écrit, étape par étape, une fiche « comment faire » illustrée (docs/guide-utilisateur/pas-a-pas) ; un relevé de l'écran
// affiché écrit sa fiche de référence (docs/guide-utilisateur/reference). Les libellés des boutons et des zones sont lus
// dans l'écran : la fiche suit l'application. Joué seulement avec NETPRINT_PARCOURS_GUIDE=1 (sinon un passage ordinaire
// des parcours réécrirait la documentation et les images).
public sealed class FicheGuide(string nom, string titre, string introduction)
{
    private readonly StringBuilder etapes = new();
    private int numero;

    // Dossier du guide où la fiche et ses captures sont écrites (docs/guide-utilisateur ; un brouillon peut aller ailleurs)
    public string Racine { get; init; } = Depot.Guide;
    public string Images => Path.Combine(Racine, "images");

    // Données réelles remplacées sur les captures (NP11F est une copie de données de clients) : nom du client,
    // désignations… Appliqué à la page juste avant chaque capture (l'écran a pu se redessiner entre deux étapes)
    public Dictionary<string, string> Anonymes { get; } = [];

    // Une étape : son texte (Markdown) et la capture d'une partie de l'écran, l'élément utile encadré en rouge
    public async Task EtapeAsync(string texte, ILocator? zone = null, ILocator? surligner = null)
    {
        numero++;
        etapes.AppendLine($"## {numero}. {texte.Split('\n', 2)[0]}").AppendLine();
        if (texte.Contains('\n')) etapes.AppendLine(texte.Split('\n', 2)[1].Trim()).AppendLine();
        if (zone is null) return;
        var image = $"{nom}-{numero}.png";
        await CaptureAsync(zone, surligner, Path.Combine(Images, image), Anonymes);
        etapes.AppendLine($"![Étape {numero}](../images/{image})").AppendLine();
    }

    // Texte ajouté à la suite de la dernière étape (lien, PDF joint : marque <!-- pdf: chemin --> lue par outils/guide_pdf.py)
    public void Ajouter(string markdown) => etapes.AppendLine(markdown.Trim()).AppendLine();

    public void Ecrire(string? aSavoir = null)
    {
        var texte = new StringBuilder()
            .AppendLine(Depot.EnteteGenere("pas à pas"))
            .AppendLine($"# {titre}").AppendLine()
            .AppendLine(introduction).AppendLine()
            .Append(etapes);
        if (aSavoir is not null) texte.AppendLine("## À savoir").AppendLine().AppendLine(aSavoir);
        Depot.Ecrire(Path.Combine(Racine, "pas-a-pas", nom + ".md"), texte.ToString());
    }

    // Cadre rouge posé le temps de la capture (outline : ne décale pas la mise en page)
    internal static async Task CaptureAsync(ILocator zone, ILocator? surligner, string fichier, IReadOnlyDictionary<string, string>? anonymes = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fichier)!);
        if (anonymes is { Count: > 0 })
            await zone.Page.EvaluateAsync(Anonymiser, anonymes.OrderByDescending(a => a.Key.Length).Select(a => new[] { a.Key, a.Value }).ToArray());
        if (surligner is not null)
            await surligner.EvaluateAsync("e => { e.dataset.npGuide = e.style.outline; e.style.outline = '3px solid #d32f2f'; e.style.outlineOffset = '2px'; }");
        await zone.ScreenshotAsync(new() { Path = fichier, Animations = ScreenshotAnimations.Disabled });
        if (surligner is not null)
            await surligner.EvaluateAsync("e => { e.style.outline = e.dataset.npGuide || ''; e.style.outlineOffset = ''; delete e.dataset.npGuide; }");
    }

    // Remplace dans les textes affichés et les bulles (les plus longs d'abord : une désignation contient parfois le nom)
    private const string Anonymiser = """
        paires => {
            const remplacer = t => paires.reduce((r, [de, par]) => r.split(de).join(par), t);
            const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
            for (let n = w.nextNode(); n; n = w.nextNode()) {
                const t = remplacer(n.data);
                if (t !== n.data) n.data = t;
            }
            for (const e of document.querySelectorAll('[title]')) e.title = remplacer(e.title);
        }
        """;
}

// Emplacements dans le dépôt (les parcours tournent depuis bin/…) et écriture des fichiers générés
internal static class Depot
{
    public static string Racine { get; } = TrouverRacine();
    public static string Guide => Path.Combine(Racine, "docs", "guide-utilisateur");
    public static string Images => Path.Combine(Guide, "images");

    public static string EnteteGenere(string genre) =>
        $"<!-- Fiche {genre} générée par les parcours Playwright (tests/NetPrint.Parcours/Guide) : ne pas la modifier à la main, " +
        "rejouer les parcours avec NETPRINT_PARCOURS_GUIDE=1. -->\n";

    public static void Ecrire(string fichier, string texte)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fichier)!);
        File.WriteAllText(fichier, texte.Replace("\r\n", "\n"), new UTF8Encoding(false));
    }

    private static string TrouverRacine()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NetPrint_Prototype.slnx"))) return d.FullName;
        throw new InvalidOperationException("Racine du dépôt (NetPrint_Prototype.slnx) introuvable.");
    }
}

// Parcours qui écrit le guide utilisateur : ignoré sans NETPRINT_PARCOURS_GUIDE=1
public sealed class FactGuideAttribute : FactAttribute
{
    public FactGuideAttribute()
    {
        if (Environnement.Absent is { } raison) Skip = raison;
        else if (Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_GUIDE") != "1")
            Skip = "Guide utilisateur : lancer avec NETPRINT_PARCOURS_GUIDE=1 (réécrit docs/guide-utilisateur, voir tests/NetPrint.Parcours/LISEZMOI.md).";
    }
}
