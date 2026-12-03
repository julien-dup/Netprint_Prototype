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
    // un écran est « stable » quand plus rien ne bouge (voir Ecran.AttendreAsync). La couche des chevrons (#np-chevrons,
    // repositionnée chaque seconde par saisie.js) ne compte pas. __netprintDocument change à chaque chargement complet.
    private const string Observateur = """
        window.__netprintModif = performance.now();
        window.__netprintDocument = Math.random();
        const horsChevrons = m => {
            const e = m.target.nodeType === 1 ? m.target : m.target.parentElement;
            return !(e && e.closest('#np-chevrons'));
        };
        new MutationObserver(ms => { if (ms.some(horsChevrons)) window.__netprintModif = performance.now(); })
            .observe(document, { subtree: true, childList: true, characterData: true, attributes: true });
        """;

    private IPlaywright? playwright;
    private IBrowser? chromium;
    private string? session;
    // Sessions ouvertes dans une autre société que NETPRINT_PARCOURS_SOCIETE (parcours qui en visitent plusieurs)
    private readonly Dictionary<string, string> sessionsParSociete = [];
    private readonly SemaphoreSlim verrouSessions = new(1, 1);

    public async Task InitializeAsync()
    {
        if (Environnement.Absent is not null) return;
        playwright = await Playwright.CreateAsync();
        // Sans affichage, Playwright masque les barres de défilement (--hide-scrollbars) : on les garde, la charte les contrôle
        chromium = await playwright.Chromium.LaunchAsync(new() { Headless = !Environnement.Visible, IgnoreDefaultArgs = ["--hide-scrollbars"] });

        await using var contexte = await NouveauContexteAsync(null);
        var page = await contexte.NewPageAsync();
        if (await ConnecterAsync(page, Environnement.Profil, Environnement.MotDePasse, Environnement.Societe) is { } refus)
            throw new InvalidOperationException("Connexion refusée : " + refus);
        session = await contexte.StorageStateAsync();
    }

    // Remplit et envoie la page de connexion : null si la session est ouverte, sinon le message de refus affiché
    public static async Task<string?> ConnecterAsync(IPage page, string profil, string motDePasse, string societe)
    {
        await page.GotoAsync("connexion");
        await page.FillAsync("input[name=profil]", profil);
        await page.FillAsync("input[name=motDePasse]", motDePasse);
        await page.FillAsync("input[name=societe]", societe);
        if (Environnement.CompteGeneral != "") await page.FillAsync("input[name=compteGeneral]", Environnement.CompteGeneral);
        await page.ClickAsync("button[type=submit]");
        try
        {
            // Acceptée : on quitte la page de connexion ; refusée : on y revient avec « ?erreur=… »
            await page.WaitForURLAsync(u => !SurConnexion(u) || u.Contains("erreur="), new() { Timeout = 30_000 });
        }
        catch (TimeoutException)
        {
            // Refusée : message de la page ci-dessous
        }
        if (!SurConnexion(page.Url)) return null;
        return await page.Locator(".erreur").CountAsync() > 0 ? (await page.InnerTextAsync(".erreur")).Trim() : "retour à la page de connexion";
    }

    // Page /connexion de l'application (pas le point d'envoi /compte/connexion : une erreur 400 ou 500 y reste affichée)
    private static bool SurConnexion(string url)
    {
        var chemin = new Uri(url).AbsolutePath.TrimEnd('/');
        return chemin.EndsWith("/connexion", StringComparison.OrdinalIgnoreCase)
               && !chemin.EndsWith("/compte/connexion", StringComparison.OrdinalIgnoreCase);
    }

    // Onglet neuf, sans session (parcours de la connexion elle-même)
    public Task<IBrowserContext> OuvrirSansSessionAsync() => NouveauContexteAsync(null);

    // Onglet neuf, session ouverte, 1366 × 768 (le plus petit écran de bureau visé par la charte)
    public Task<Ecran> OuvrirAsync() => OuvrirAvecAsync(session);

    // Onglet neuf, session ouverte dans la société donnée (même profil et même mot de passe), connectée une seule fois
    public async Task<Ecran> OuvrirAsync(string societe)
    {
        if (societe == Environnement.Societe) return await OuvrirAsync();
        await verrouSessions.WaitAsync();
        try
        {
            if (!sessionsParSociete.TryGetValue(societe, out var etat))
            {
                await using var contexte = await NouveauContexteAsync(null);
                var page = await contexte.NewPageAsync();
                if (await ConnecterAsync(page, Environnement.Profil, Environnement.MotDePasse, societe) is { } refus)
                    throw new InvalidOperationException($"Connexion refusée en société {societe} : {refus}");
                sessionsParSociete[societe] = etat = await contexte.StorageStateAsync();
            }
            return await OuvrirAvecAsync(etat);
        }
        finally
        {
            verrouSessions.Release();
        }
    }

    private async Task<Ecran> OuvrirAvecAsync(string? etat)
    {
        var contexte = await NouveauContexteAsync(etat);
        try
        {
            await contexte.AddInitScriptAsync(Observateur);
            return new Ecran(contexte, await contexte.NewPageAsync());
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
