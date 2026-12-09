using Microsoft.Playwright;

namespace NetPrint.Parcours.Atelier;

// Compte de la tablette d'atelier (USERS_TAB) et données d'essai, par variables d'environnement (jamais de mot de passe dans
// le dépôt). Sans NETPRINT_PARCOURS_URL ni compte de l'atelier, les parcours de la tablette sont ignorés.
public static class EnvironnementAtelier
{
    public static string Login => Lire("NETPRINT_PARCOURS_ATELIER_LOGIN") ?? "";
    public static string MotDePasse => Lire("NETPRINT_PARCOURS_ATELIER_MDP") ?? "";
    public static string Societe => Lire("NETPRINT_PARCOURS_ATELIER_SOCIETE") ?? Environnement.Societe;

    // Données d'essai facultatives : unité existante, emplacement non vide, référence en stock, pré-BL non livré
    public static string? Sscc => Lire("NETPRINT_PARCOURS_ATELIER_SSCC");
    public static string? Emplacement => Lire("NETPRINT_PARCOURS_ATELIER_EMPLACEMENT");
    public static string? Reference => Lire("NETPRINT_PARCOURS_ATELIER_REFERENCE");
    public static string? PreBl => Lire("NETPRINT_PARCOURS_ATELIER_PREBL");

    public static string? Absent =>
        Environnement.Url is null ? "Parcours de la tablette : lancer avec NETPRINT_PARCOURS_URL (voir tests/NetPrint.Parcours/LISEZMOI.md)."
        : Login == "" || MotDePasse == "" || Societe == ""
            ? "Parcours de la tablette : NETPRINT_PARCOURS_ATELIER_LOGIN, NETPRINT_PARCOURS_ATELIER_MDP et NETPRINT_PARCOURS_SOCIETE (ou _ATELIER_SOCIETE) sont obligatoires."
        : null;

    // Version de la tablette à ouvrir quand le compte d'essai en a plusieurs (écran de choix) : PPG par défaut
    public static string Version => Lire("NETPRINT_PARCOURS_ATELIER_VERSION") ?? "PPG";

    // Parcours de StocksArticles : seulement si le compte d'essai a cette version (NETPRINT_PARCOURS_ATELIER_STOCKS = O)
    public static string? AbsentStocks =>
        Absent ?? (Lire("NETPRINT_PARCOURS_ATELIER_STOCKS") is null
            ? "Parcours de StocksArticles : NETPRINT_PARCOURS_ATELIER_STOCKS = O si le compte d'essai a la version STOCKSARTICLES."
            : null);

    public static string? Lire(string nom) => Environment.GetEnvironmentVariable(nom) is { Length: > 0 } v ? v : null;
}

// Parcours de la tablette : ignoré sans application ni compte de l'atelier
public sealed class FactAtelierAttribute : FactAttribute
{
    public FactAtelierAttribute()
    {
        if (EnvironnementAtelier.Absent is { } raison) Skip = raison;
    }
}

// Parcours de la tablette StocksArticles : ignoré sans compte de l'atelier ni NETPRINT_PARCOURS_ATELIER_STOCKS
public sealed class FactStocksArticlesAttribute : FactAttribute
{
    public FactStocksArticlesAttribute()
    {
        if (EnvironnementAtelier.AbsentStocks is { } raison) Skip = raison;
    }
}

// Parcours qui demande une donnée d'essai (variable d'environnement nommée) : ignoré sans elle
public sealed class FactAtelierDonneeAttribute : FactAttribute
{
    public FactAtelierDonneeAttribute(string variable)
    {
        if (EnvironnementAtelier.Absent is { } raison) Skip = raison;
        else if (EnvironnementAtelier.Lire(variable) is null) Skip = $"Parcours de la tablette : donnée d'essai {variable} absente.";
    }
}

[CollectionDefinition(Nom)]
public sealed class CollectionTablette : ICollectionFixture<TabletteAtelier>
{
    public const string Nom = "Tablette d'atelier";
}

// Un Chromium en tablette portrait (800 × 1280, tactile), une connexion de l'atelier pour tous les parcours : chaque test repart
// d'un onglet neuf avec le cookie de session. Indépendant du Navigateur du bureau (autre connexion, autre fenêtre).
public class TabletteAtelier : IAsyncLifetime
{
    public const int Largeur = 800;
    public const int Hauteur = 1280;

    private IPlaywright? playwright;
    private IBrowser? chromium;
    private string? session;

    // Version ouverte par ce Chromium (écran de choix quand le compte d'essai en a plusieurs) ; parcours actifs
    protected virtual string Version => EnvironnementAtelier.Version;
    protected virtual bool Actif => EnvironnementAtelier.Absent is null;

    public async Task InitializeAsync()
    {
        if (!Actif) return;
        playwright = await Playwright.CreateAsync();
        chromium = await playwright.Chromium.LaunchAsync(new() { Headless = !Environnement.Visible, IgnoreDefaultArgs = ["--hide-scrollbars"] });
        await using var contexte = await NouveauContexteAsync(null);
        var page = await contexte.NewPageAsync();
        if (await ConnecterAsync(page, EnvironnementAtelier.Login, EnvironnementAtelier.MotDePasse, EnvironnementAtelier.Societe) is { } refus)
            throw new InvalidOperationException("Connexion de l'atelier refusée : " + refus);
        await ChoisirAsync(page, Version);
        session = await contexte.StorageStateAsync();
    }

    // Page de connexion de l'atelier (lien donné au client : /atelier?societe=…) : null si la session est ouverte, sinon le
    // message de refus affiché
    public static async Task<string?> ConnecterAsync(IPage page, string login, string motDePasse, string societe)
    {
        await page.GotoAsync($"atelier?societe={Uri.EscapeDataString(societe)}");
        await page.FillAsync("input[name=profil]", login);
        await page.FillAsync("input[name=motDePasse]", motDePasse);
        await page.FillAsync("input[name=societe]", societe);
        await page.ClickAsync("button[type=submit]");
        try
        {
            await page.WaitForURLAsync(u => !SurConnexion(u) || u.Contains("erreur="), new() { Timeout = 30_000 });
        }
        catch (TimeoutException)
        {
            // Refusée : message de la page ci-dessous
        }
        if (!SurConnexion(page.Url)) return null;
        return await page.Locator(".erreur").CountAsync() > 0 ? (await page.InnerTextAsync(".erreur")).Trim() : "retour à la page de connexion";
    }

    // Écran de choix de l'application (société à plusieurs versions) : le bouton de la version ; sans écran de choix, la
    // session doit déjà être sur cette version (compte qui n'en a qu'une)
    public static async Task ChoisirAsync(IPage page, string version)
    {
        if (new Uri(page.Url).AbsolutePath.TrimEnd('/').EndsWith("/atelier/choix", StringComparison.OrdinalIgnoreCase))
        {
            var bouton = page.Locator($"form:has(input[name=code][value='{version}']) button");
            if (await bouton.CountAsync() == 0)
                throw new InvalidOperationException($"Écran de choix : la version {version} n'est pas proposée au compte d'essai.");
            await bouton.ClickAsync();
            await page.WaitForURLAsync(u => !new Uri(u).AbsolutePath.TrimEnd('/').EndsWith("/atelier/choix", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = 30_000 });
        }
        var session = await page.APIRequest.GetAsync("api/atelier/session");
        var texte = await session.TextAsync();
        if (!texte.Contains($"\"version\":\"{version}\"", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"La session de l'atelier n'est pas sur la version {version} : {texte}");
    }

    private static bool SurConnexion(string url) =>
        new Uri(url).AbsolutePath.TrimEnd('/').EndsWith("/atelier/connexion", StringComparison.OrdinalIgnoreCase);

    public Task<IBrowserContext> OuvrirSansSessionAsync() => NouveauContexteAsync(null);

    public async Task<EcranTablette> OuvrirAsync()
    {
        var contexte = await NouveauContexteAsync(session);
        try
        {
            return new EcranTablette(contexte, await contexte.NewPageAsync());
        }
        catch
        {
            await contexte.DisposeAsync();
            throw;
        }
    }

    private Task<IBrowserContext> NouveauContexteAsync(string? etat) =>
        chromium!.NewContextAsync(new()
        {
            BaseURL = Environnement.Url,
            IgnoreHTTPSErrors = true,
            Locale = "fr-FR",
            ViewportSize = new() { Width = Largeur, Height = Hauteur },
            HasTouch = true,
            StorageState = etat,
        });

    public async Task DisposeAsync()
    {
        if (chromium is not null) await chromium.DisposeAsync();
        playwright?.Dispose();
    }
}

// Tablette ouverte sur la version STOCKSARTICLES (même compte d'essai, autre Chromium)
public sealed class TabletteStocksArticles : TabletteAtelier
{
    protected override string Version => "STOCKSARTICLES";
    protected override bool Actif => EnvironnementAtelier.AbsentStocks is null;
}

[CollectionDefinition(Nom)]
public sealed class CollectionTabletteStocks : ICollectionFixture<TabletteStocksArticles>
{
    public const string Nom = "Tablette d'atelier StocksArticles";
}

// Un onglet de la tablette (client WebAssembly) et ce qu'il a rencontré : erreurs JavaScript, boîtes du navigateur
public sealed class EcranTablette : IAsyncDisposable
{
    private readonly IBrowserContext contexte;
    private readonly List<string> incidents = [];

    public IPage Page { get; }

    public EcranTablette(IBrowserContext contexte, IPage page)
    {
        this.contexte = contexte;
        Page = page;
        // Premier affichage : téléchargement du client WebAssembly
        page.SetDefaultTimeout(60_000);
        page.PageError += (_, erreur) => Noter("erreur JavaScript : " + erreur.Split('\n')[0]);
        page.Dialog += async (_, boite) =>
        {
            Noter($"boîte « {boite.Type} » du navigateur : {boite.Message}");
            await boite.DismissAsync();
        };
    }

    private void Noter(string incident)
    {
        lock (incidents) incidents.Add(incident);
    }

    public void ViderIncidents()
    {
        lock (incidents) incidents.Clear();
    }

    // Écran de la tablette chargé : le menu ou le titre d'une fonction, sous le bandeau de l'opérateur
    public async Task AllerAsync(string chemin)
    {
        await Page.GotoAsync(chemin.TrimStart('/'));
        await Page.Locator("main.corps-atelier nav.menu-atelier, main.corps-atelier h1.titre-fonction, main.corps-atelier .erreur").First
            .WaitForAsync();
    }

    // Saisie dans la zone de l'écran (son libellé), puis le bouton d'envoi de son formulaire, comme Entrée sur la douchette
    public async Task ScannerAsync(string libelle, string valeur)
    {
        var champ = Page.Locator("label.champ-scan", new() { Has = Page.GetByText(libelle, new() { Exact = true }) }).First;
        await champ.Locator("input").FillAsync(valeur);
        await champ.Locator("xpath=ancestor::form").Locator("button[type=submit]").ClickAsync();
    }

    // Message d'erreur affiché par l'écran (refus du serveur), attendu au plus 30 s
    public async Task<string> ErreurAsync()
    {
        var erreur = Page.Locator("main.corps-atelier p.erreur").First;
        await erreur.WaitForAsync(new() { Timeout = 30_000 });
        return (await erreur.InnerTextAsync()).Trim();
    }

    // Écarts de l'écran affiché : incidents, bandeau d'erreur Blazor, page plus large que la tablette en portrait
    public async Task<List<string>> DefautsAsync()
    {
        List<string> defauts;
        lock (incidents) defauts = [.. incidents];
        if (await Page.Locator("#blazor-error-ui").IsVisibleAsync()) defauts.Add("bandeau d'erreur Blazor affiché");
        var largeurs = await Page.EvaluateAsync<int[]>(
            "() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]");
        var (contenu, ecran) = (largeurs[0], largeurs[1]);
        if (contenu > ecran + 1) defauts.Add($"page plus large que la tablette en portrait ({contenu} px pour {ecran})");
        return defauts;
    }

    public async ValueTask DisposeAsync() => await contexte.DisposeAsync();
}
