using Microsoft.Playwright;

namespace NetPrint.Parcours;

[CollectionDefinition(Nom)]
public sealed class CollectionNavigateur : ICollectionFixture<Navigateur>
{
    public const string Nom = "Navigateur";
}

// Un Chromium pour tous les parcours, une connexion pour tous : chaque test repart d'un onglet neuf avec le cookie de session
public sealed class Navigateur : IAsyncLifetime
{
    // Heure de la dernière modification de la page, posée par un observateur avant tout script de l'application :
    // un écran est « stable » quand plus rien ne bouge (voir Ecran.AttendreAsync)
    private const string Observateur = """
        window.__netprintModif = performance.now();
        new MutationObserver(() => window.__netprintModif = performance.now())
            .observe(document, { subtree: true, childList: true, characterData: true, attributes: true });
        """;

    private IPlaywright? playwright;
    private IBrowser? chromium;
    private string? session;

    public async Task InitializeAsync()
    {
        if (Environnement.Absent is not null) return;
        playwright = await Playwright.CreateAsync();
        // Sans affichage, Playwright masque les barres de défilement (--hide-scrollbars) : on les garde, la charte les contrôle
        chromium = await playwright.Chromium.LaunchAsync(new() { Headless = !Environnement.Visible, IgnoreDefaultArgs = ["--hide-scrollbars"] });

        await using var contexte = await NouveauContexteAsync(null);
        var page = await contexte.NewPageAsync();
        await page.GotoAsync("connexion");
        await page.FillAsync("input[name=profil]", Environnement.Profil);
        await page.FillAsync("input[name=motDePasse]", Environnement.MotDePasse);
        await page.FillAsync("input[name=societe]", Environnement.Societe);
        if (Environnement.CompteGeneral != "") await page.FillAsync("input[name=compteGeneral]", Environnement.CompteGeneral);
        await page.ClickAsync("button[type=submit]");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        if (new Uri(page.Url).AbsolutePath.TrimEnd('/').EndsWith("/connexion", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Connexion refusée : " +
                (await page.Locator(".erreur").CountAsync() > 0 ? (await page.InnerTextAsync(".erreur")).Trim() : "retour à la page de connexion"));
        session = await contexte.StorageStateAsync();
    }

    // Onglet neuf, session ouverte, 1366 × 768 (le plus petit écran de bureau visé par la charte)
    public async Task<Ecran> OuvrirAsync()
    {
        var contexte = await NouveauContexteAsync(session);
        await contexte.AddInitScriptAsync(Observateur);
        return new Ecran(contexte, await contexte.NewPageAsync());
    }

    private Task<IBrowserContext> NouveauContexteAsync(string? etat) =>
        chromium!.NewContextAsync(new()
        {
            BaseURL = Environnement.Url,
            IgnoreHTTPSErrors = true,
            Locale = "fr-FR",
            ViewportSize = new() { Width = 1366, Height = 768 },
            StorageState = etat,
            AcceptDownloads = true,
        });

    public async Task DisposeAsync()
    {
        if (chromium is not null) await chromium.DisposeAsync();
        playwright?.Dispose();
    }
}
