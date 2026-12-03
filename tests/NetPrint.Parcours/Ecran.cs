using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Un onglet de l'application, et ce qu'il a rencontré : erreurs JavaScript, boîtes alert/confirm (interdites par la charte)
public sealed class Ecran : IAsyncDisposable
{
    private readonly IBrowserContext contexte;
    private readonly List<string> incidents = [];   // alimentée par les événements de Playwright, sur un autre fil

    public IPage Page { get; }

    public IReadOnlyList<string> Incidents
    {
        get { lock (incidents) return [.. incidents]; }
    }

    public void ViderIncidents()
    {
        lock (incidents) incidents.Clear();
    }

    private void Noter(string incident)
    {
        lock (incidents) incidents.Add(incident);
    }

    public Ecran(IBrowserContext contexte, IPage page)
    {
        this.contexte = contexte;
        Page = page;
        page.SetDefaultTimeout(30_000);
        page.PageError += (_, erreur) => Noter("erreur JavaScript : " + Premiere(erreur));
        page.Dialog += async (_, boite) =>
        {
            Noter($"boîte « {boite.Type} » du navigateur (interdite par la charte) : {boite.Message}");
            await boite.DismissAsync();
        };
    }

    // Va à un écran : chargement complet la première fois, puis navigation dans le circuit, comme un clic du menu
    public async Task AllerAsync(string chemin)
    {
        if (Page.Url == "about:blank")
        {
            await Page.GotoAsync(chemin.TrimStart('/'));
            // Pas de prérendu : avant la connexion du circuit, la page est vide et déjà « calme ». Attendre la mise en page
            // rendue par le circuit (ou le renvoi vers la connexion, session perdue)
            await Page.WaitForFunctionAsync(
                "() => document.querySelector('.ecran-corps') || location.pathname.replace(/\\/$/, '').endsWith('/connexion')");
            if (new Uri(Page.Url).AbsolutePath.TrimEnd('/').EndsWith("/connexion", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Session perdue : l'application renvoie vers la page de connexion.");
            await AttendreAsync();
            return;
        }
        await AgirAsync(() => Page.EvaluateAsync("c => Blazor.navigateTo(c)", chemin));
    }

    // Attente d'une modification de la page après un geste (10 s par défaut) ; un parcours qui enchaîne beaucoup de saisies
    // peut la réduire (guide utilisateur : une saisie égale à la valeur proposée ne change rien à l'écran)
    public int AttenteChangement { get; set; } = 10_000;

    // Mesure des gestes : nombre, durée totale, gestes restés sans modification de la page (attente complète)
    public int Gestes { get; private set; }
    public int GestesSansChangement { get; private set; }
    public TimeSpan DureeGestes { get; private set; }

    // Geste puis attente de la fin du changement : une modification de la page (ou une page rechargée), plus d'indicateur
    // « Chargement… », 400 ms de calme. Un geste qui ne change rien n'attend la modification que AttenteChangement.
    public async Task AgirAsync(Func<Task> geste)
    {
        var debut = System.Diagnostics.Stopwatch.StartNew();
        var avant = await Page.EvaluateAsync<double[]>("() => [window.__netprintModif, window.__netprintDocument]");
        await geste();
        try
        {
            await Page.WaitForFunctionAsync("([m, d]) => window.__netprintDocument !== d || window.__netprintModif > m", avant,
                new() { Timeout = AttenteChangement });
        }
        catch (TimeoutException)
        {
            // Rien n'a changé : l'écran est déjà dans son état final
            GestesSansChangement++;
        }
        await AttendreAsync();
        Gestes++;
        DureeGestes += debut.Elapsed;
    }

    public Task AttendreAsync() =>
        Page.WaitForFunctionAsync("() => !document.querySelector('.chargement') && performance.now() - window.__netprintModif > 400",
            null, new() { PollingInterval = 100 });

    // Modules proposés par l'accueil, domaine par domaine (applications externes exclues)
    public async Task<List<(string Nom, string Chemin)>> ModulesDuMenuAsync()
    {
        await AllerAsync("");
        var modules = new List<(string, string)>();
        var domaines = Page.Locator(".carte-domaine:not(.vide) .carte-domaine-bouton");
        for (var i = 0; i < await domaines.CountAsync(); i++)
        {
            if (await domaines.Nth(i).GetAttributeAsync("aria-selected") != "true")
                await AgirAsync(() => domaines.Nth(i).ClickAsync());
            foreach (var lien in await Page.Locator("nav.modules-domaine a:not([target='_top'])").AllAsync())
            {
                var chemin = await lien.GetAttributeAsync("href") ?? "";
                if (chemin != "" && !modules.Any(m => m.Item2 == chemin)) modules.Add(((await lien.InnerTextAsync()).Trim(), chemin));
            }
        }
        return modules;
    }

    // Écarts à la charte et erreurs visibles sur l'écran affiché
    public async Task<List<string>> DefautsAsync()
    {
        var defauts = new List<string>(Incidents);
        var erreur = Page.Locator(".erreur-ecran");
        if (await erreur.CountAsync() > 0) defauts.Add("écran d'erreur : " + Premiere(await erreur.First.InnerTextAsync()));
        if (await Page.Locator("#blazor-error-ui").IsVisibleAsync()) defauts.Add("bandeau d'erreur Blazor affiché");
        defauts.AddRange((await Page.EvaluateAsync<string[]>(BarresHorizontales)).Select(b => "barre de défilement horizontale : " + b));
        var lignes = await Page.EvaluateAsync<int>(LignesAffichees);
        if (lignes > 0) defauts.Add($"{lignes} ligne(s) de grille chargée(s) à l'ouverture (charte : rien chargé à l'ouverture)");
        return defauts;
    }

    // Charte : pas de barre de défilement horizontale (chevrons à la place : DefilementHorizontal, ou saisie.js qui masque la
    // barre des blocs qui débordent). Mesurée telle qu'affichée : hauteur de la boîte moins zone utile et bordures.
    private const string BarresHorizontales = """
        () => {
            const decrire = e => e.tagName.toLowerCase() + (e.id ? '#' + e.id : '') +
                (e.className && typeof e.className === 'string' ? '.' + e.className.trim().split(/\s+/).join('.') : '');
            const barres = [];
            const d = document.documentElement;
            const masquee = e => getComputedStyle(e).overflowX === 'hidden' || getComputedStyle(e).overflowX === 'clip';
            if (d.scrollWidth > d.clientWidth + 1 && !masquee(d) && !masquee(document.body))
                barres.push(`page (${d.scrollWidth} px pour ${d.clientWidth})`);
            for (const e of document.querySelectorAll('body, body *')) {
                const s = getComputedStyle(e);
                if (s.overflowX !== 'auto' && s.overflowX !== 'scroll') continue;
                const barre = e.offsetHeight - e.clientHeight - parseFloat(s.borderTopWidth) - parseFloat(s.borderBottomWidth);
                if (e.offsetHeight > 0 && barre > 0 && e.scrollWidth > e.clientWidth + 1)
                    barres.push(`${decrire(e)} (${e.scrollWidth} px pour ${e.clientWidth}, barre de ${barre} px` +
                        (e.dataset.npChevrons ? `, data-np-chevrons="${e.dataset.npChevrons}"` : '') + ')');
            }
            return barres;
        }
        """;

    // Lignes de données visibles dans les grilles (hors « Aucune … ne correspond », ligne-vide)
    private const string LignesAffichees = """
        () => [...document.querySelectorAll('table.grille tbody tr:not(.ligne-vide)')]
            .filter(l => l.offsetHeight > 0 && l.querySelector('td')).length
        """;

    private static string Premiere(string texte) => texte.Split('\n', 2)[0].Trim();

    public async ValueTask DisposeAsync() => await contexte.DisposeAsync();
}
