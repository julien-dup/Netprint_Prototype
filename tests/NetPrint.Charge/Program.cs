using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Playwright;

// Essai de charge de NetPrint SaaS : N navigateurs sans affichage, chacun avec sa session, rejouent en boucle un parcours de
// consultation (listes filtrées sur un mois, ouverture d'une fiche). Blazor Server passe par un circuit SignalR par onglet :
// seul un vrai navigateur charge l'application comme un utilisateur. Lecture seule : aucun enregistrement n'est fait.
// Mode d'emploi : LISEZMOI.md.

var o = Options.Lire(args);
if (o is null) return 2;

using var playwright = await Playwright.CreateAsync();
await using var navigateur = await playwright.Chromium.LaunchAsync(new() { Headless = !o.Visible });
var mesures = new ConcurrentBag<Mesure>();
// Les mesures sont écrites au fil de l'eau : un essai interrompu garde ce qu'il a mesuré
using var fichier = new StreamWriter(o.Sortie, append: false, new System.Text.UTF8Encoding(true)) { AutoFlush = true };
fichier.WriteLine("seconde;palier;utilisateur;action;ms;erreur");
void Noter(Mesure m)
{
    mesures.Add(m);
    lock (fichier) fichier.WriteLine(Bilan.Ligne(m));
}
var debut = Stopwatch.StartNew();
using var arret = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; arret.Cancel(); };

Console.WriteLine($"Cible {o.Url}, société {o.Societe}, paliers {string.Join(", ", o.Paliers)} utilisateurs, {o.Minutes} min par palier, " +
    $"pause de {o.PauseMin} à {o.PauseMax} s. Ctrl+C arrête et affiche le bilan.");

var utilisateurs = new List<Task>();
var actifs = 0;
foreach (var palier in o.Paliers)
{
    // Montée progressive : un nouvel utilisateur par seconde
    while (actifs < palier && !arret.IsCancellationRequested)
    {
        var numero = ++actifs;
        utilisateurs.Add(Task.Run(() => UtilisateurAsync(numero)));
        await Attendre(TimeSpan.FromSeconds(1));
    }
    Console.WriteLine($"[{debut.Elapsed:hh\\:mm\\:ss}] Palier {palier} utilisateurs");
    var finPalier = debut.Elapsed + TimeSpan.FromMinutes(o.Minutes);
    while (debut.Elapsed < finPalier && !arret.IsCancellationRequested)
    {
        var reste = finPalier - debut.Elapsed;
        await Attendre(reste < TimeSpan.FromSeconds(30) ? reste : TimeSpan.FromSeconds(30));
        if (utilisateurs.All(u => u.IsCompleted)) { Console.WriteLine("Plus aucun utilisateur actif : arrêt de l'essai."); arret.Cancel(); break; }
        var recentes = mesures.Where(m => m.Instant > debut.Elapsed - TimeSpan.FromSeconds(30)).ToList();
        Console.WriteLine($"[{debut.Elapsed:hh\\:mm\\:ss}] 30 s : {recentes.Count} actions, {recentes.Count(m => m.Erreur is not null)} erreurs, " +
            $"médiane {Centile(recentes, 50):N0} ms, 95e centile {Centile(recentes, 95):N0} ms");
    }
}
arret.Cancel();
await Task.WhenAll(utilisateurs);

Bilan.Ecrire(o, [.. mesures]);
return mesures.Any(m => m.Erreur is not null) ? 1 : 0;

async Task Attendre(TimeSpan duree)
{
    try { await Task.Delay(duree, arret.Token); } catch (OperationCanceledException) { }
}

static double Centile(List<Mesure> liste, int centile)
{
    var durees = liste.Where(m => m.Erreur is null).Select(m => m.Millisecondes).Order().ToList();
    return durees.Count == 0 ? 0 : durees[Math.Min(durees.Count - 1, (int)Math.Ceiling(durees.Count * centile / 100.0) - 1)];
}

// Un utilisateur : sa session, puis le parcours en boucle jusqu'à l'arrêt
async Task UtilisateurAsync(int numero)
{
    var hasard = new Random(numero);
    int PalierCourant() => o.Paliers.LastOrDefault(p => p <= Volatile.Read(ref actifs), o.Paliers[0]);
    async Task Mesurer(string action, Func<Task<double>> faire)
    {
        var palier = PalierCourant();
        try
        {
            Noter(new(debut.Elapsed, palier, numero, action, await faire(), null));
        }
        catch (Exception ex) when (!arret.IsCancellationRequested)
        {
            Noter(new(debut.Elapsed, palier, numero, action, 0, ex.Message.ReplaceLineEndings(" ")));
        }
        catch (Exception)
        {
            // Arrêt de l'essai pendant une action : ni mesure ni erreur
        }
    }
    Task Pause() => o.PauseMax == 0 ? Task.CompletedTask : Attendre(TimeSpan.FromSeconds(o.PauseMin + hasard.NextDouble() * (o.PauseMax - o.PauseMin)));

    await using var contexte = await navigateur.NewContextAsync(new() { BaseURL = o.Url, IgnoreHTTPSErrors = true, Locale = "fr-FR" });
    var page = await contexte.NewPageAsync();
    page.SetDefaultTimeout(o.DelaiSecondes * 1000);
    var parcours = new Parcours(page, o);

    var connecte = false;
    await Mesurer("Connexion", async () => { var ms = await parcours.ConnexionAsync(); connecte = true; return ms; });
    if (!connecte) return;

    while (!arret.IsCancellationRequested)
        foreach (var ecran in o.Ecrans)
        {
            if (arret.IsCancellationRequested) break;
            // Un mois au hasard dans les deux dernières années : les utilisateurs ne lancent pas tous la même requête
            var mois = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-hasard.Next(0, 24));
            var ouvert = false;
            await Mesurer($"{ecran.Nom} : ouverture de l'écran", async () => { var ms = await parcours.OuvrirEcranAsync(ecran); ouvert = true; return ms; });
            await Pause();
            if (!ouvert) continue;
            var lignes = 0;
            await Mesurer($"{ecran.Nom} : recherche sur un mois", async () => { var (ms, n) = await parcours.RechercherAsync(mois); lignes = n; return ms; });
            await Pause();
            if (lignes > 0 && ecran.OuvrirFiche)
            {
                await Mesurer($"{ecran.Nom} : ouverture d'une fiche", parcours.OuvrirPremiereFicheAsync);
                await Pause();
            }
        }
}

record Mesure(TimeSpan Instant, int Palier, int Utilisateur, string Action, double Millisecondes, string? Erreur);

record Ecran(string Nom, string Chemin, bool OuvrirFiche);

// Les gestes d'un utilisateur. Chaque méthode rend la durée ressentie, en millisecondes : du geste jusqu'à ce que l'écran ait
// fini de changer.
sealed class Parcours(IPage page, Options o)
{
    public static readonly Ecran[] Ecrans =
    [
        new("Commandes", "ventes/commandes", OuvrirFiche: true),
        new("Devis", "ventes/devis", OuvrirFiche: false),
        new("Factures", "facturation/factures", OuvrirFiche: true),
        new("Dossiers", "production/dossiers", OuvrirFiche: true),
    ];

    // Fin d'un changement d'écran : au moins une modification de la page, plus d'indicateur « Chargement… », puis 300 ms sans
    // modification. Les 300 ms d'observation sont retirées de la durée rendue. geste : code JavaScript qui déclenche l'action.
    private const string AttendreStabilite = """
        ([geste, delai]) => new Promise((ok, echec) => {
            const debut = performance.now();
            let derniere = 0, minuterie = 0;
            const obs = new MutationObserver(() => {
                derniere = performance.now();
                clearTimeout(minuterie);
                minuterie = setTimeout(verifier, 300);
            });
            const finir = (f, v) => { obs.disconnect(); clearTimeout(minuterie); clearTimeout(limite); f(v); };
            const verifier = () => {
                if (document.querySelector('.chargement')) { minuterie = setTimeout(verifier, 100); return; }
                finir(ok, derniere - debut);
            };
            const limite = setTimeout(() => finir(echec, new Error('écran non stabilisé après ' + delai + ' s')), delai * 1000);
            obs.observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true });
            new Function(geste)();
        })
        """;

    private Task<double> GesteAsync(string geste) => page.EvaluateAsync<double>(AttendreStabilite, new object[] { geste, o.DelaiSecondes });

    public async Task<double> ConnexionAsync()
    {
        await page.GotoAsync("connexion");
        await page.FillAsync("input[name=profil]", o.Profil);
        await page.FillAsync("input[name=motDePasse]", o.MotDePasse);
        await page.FillAsync("input[name=societe]", o.Societe);
        if (o.CompteGeneral != "") await page.FillAsync("input[name=compteGeneral]", o.CompteGeneral);
        var chrono = Stopwatch.StartNew();
        await page.ClickAsync("button[type=submit]");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        if (new Uri(page.Url).AbsolutePath.TrimEnd('/').EndsWith("/connexion", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("connexion refusée : " +
                (await page.Locator(".erreur").CountAsync() > 0 ? (await page.InnerTextAsync(".erreur")).Trim() : "retour à la page de connexion"));
        // Le circuit est ouvert quand Blazor est démarré
        await page.WaitForFunctionAsync("() => window.Blazor && typeof window.Blazor.navigateTo === 'function'");
        return chrono.Elapsed.TotalMilliseconds;
    }

    // Navigation dans le circuit, comme un clic dans le menu (pas de rechargement de page)
    public async Task<double> OuvrirEcranAsync(Ecran ecran)
    {
        var ms = await GesteAsync($"Blazor.navigateTo('{ecran.Chemin}')");
        await page.WaitForSelectorAsync("form.panneau-criteres button[type=submit]");
        return ms;
    }

    public async Task<(double Ms, int Lignes)> RechercherAsync(DateOnly mois)
    {
        var dates = page.Locator("form.panneau-criteres input[type=date]");
        await dates.Nth(0).FillAsync(mois.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await dates.Nth(1).FillAsync(mois.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var ms = await GesteAsync("document.querySelector('form.panneau-criteres button[type=submit]').click()");
        if (await page.Locator(".erreur, .blazor-error-boundary").CountAsync() > 0)
            throw new InvalidOperationException("erreur affichée : " + (await page.Locator(".erreur, .blazor-error-boundary").First.InnerTextAsync()).Trim());
        return (ms, await page.Locator(".zone-liste tbody tr[class], .zone-liste tbody tr[title]").CountAsync());
    }

    // Double-clic sur la première ligne, puis retour à la liste
    public async Task<double> OuvrirPremiereFicheAsync()
    {
        var avant = page.Url;
        var ms = await GesteAsync("""
            const l = document.querySelector('.zone-liste tbody tr[class], .zone-liste tbody tr[title]');
            l.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
            """);
        if (page.Url == avant) throw new InvalidOperationException("la fiche ne s'est pas ouverte");
        if (await page.Locator(".blazor-error-boundary").CountAsync() > 0) throw new InvalidOperationException("erreur affichée à l'ouverture de la fiche");
        return ms;
    }
}

sealed class Options
{
    public string Url = "", Profil = "", MotDePasse = "", Societe = "", CompteGeneral = "", Sortie = "";
    public int[] Paliers = [10, 25, 50];
    public Ecran[] Ecrans = Parcours.Ecrans;
    public double Minutes = 15, PauseMin = 5, PauseMax = 15;
    public int DelaiSecondes = 60;
    public bool Visible;

    public static Options? Lire(string[] args)
    {
        var o = new Options { MotDePasse = Environment.GetEnvironmentVariable("NETPRINT_CHARGE_MDP") ?? "" };
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                string Valeur() => ++i < args.Length ? args[i] : throw new ArgumentException($"valeur manquante après {args[i - 1]}");
                double Nombre() => double.Parse(Valeur(), CultureInfo.InvariantCulture);
                switch (args[i])
                {
                    case "--url": o.Url = Valeur().TrimEnd('/') + "/"; break;
                    case "--profil": o.Profil = Valeur(); break;
                    case "--societe": o.Societe = Valeur(); break;
                    case "--compte": o.CompteGeneral = Valeur(); break;
                    case "--paliers": o.Paliers = [.. Valeur().Split(',').Select(int.Parse).Order()]; break;
                    case "--ecrans":
                        o.Ecrans = [.. Valeur().Split(',').Select(n => Parcours.Ecrans.FirstOrDefault(e => e.Nom.Equals(n.Trim(), StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException($"écran inconnu : {n} (connus : {string.Join(", ", Parcours.Ecrans.Select(e => e.Nom))})"))];
                        break;
                    case "--minutes": o.Minutes = Nombre(); break;
                    case "--pause": var p = Valeur().Split('-'); (o.PauseMin, o.PauseMax) = (double.Parse(p[0], CultureInfo.InvariantCulture), double.Parse(p[^1], CultureInfo.InvariantCulture)); break;
                    case "--delai": o.DelaiSecondes = (int)Nombre(); break;
                    case "--sortie": o.Sortie = Valeur(); break;
                    case "--visible": o.Visible = true; break;
                    default: throw new ArgumentException($"option inconnue : {args[i]}");
                }
            }
            if (o.Url == "" || o.Profil == "" || o.Societe == "") throw new ArgumentException("--url, --profil et --societe sont obligatoires");
            if (o.MotDePasse == "") throw new ArgumentException("mot de passe absent : variable d'environnement NETPRINT_CHARGE_MDP");
            if (o.Paliers.Length == 0 || o.Paliers[0] < 1 || o.PauseMax < o.PauseMin) throw new ArgumentException("paliers ou pause incorrects");
            if (o.Sortie == "") o.Sortie = $"charge-{DateTime.Now:yyyyMMdd-HHmm}.csv";
            return o;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            Console.Error.WriteLine($"Erreur : {ex.Message}");
            Console.Error.WriteLine("""
                Usage : dotnet run --project tests/NetPrint.Charge -- --url http://serveur:5100 --profil PROFIL --societe 8
                        [--compte 411100] [--paliers 10,25,50] [--ecrans Commandes,Devis,Factures,Dossiers] [--minutes 15] [--pause 5-15] [--delai 60] [--sortie mesures.csv] [--visible]
                Le mot de passe se donne par la variable d'environnement NETPRINT_CHARGE_MDP, jamais sur la ligne de commande.
                """);
            return null;
        }
    }
}

static class Bilan
{
    public static string Ligne(Mesure m)
    {
        static string Csv(string s) => '"' + s.Replace("\"", "\"\"") + '"';
        return string.Join(';', m.Instant.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture), m.Palier, m.Utilisateur, Csv(m.Action),
            m.Millisecondes.ToString("F0", CultureInfo.InvariantCulture), Csv(m.Erreur ?? ""));
    }

    public static void Ecrire(Options o, List<Mesure> mesures)
    {
        Console.WriteLine();
        Console.WriteLine($"{"Palier",6}  {"Action",-36} {"Nb",5} {"Err.",5} {"Médiane",8} {"95e c.",8} {"Maxi",8}   (ms)");
        foreach (var g in mesures.GroupBy(m => (m.Palier, m.Action)).OrderBy(g => g.Key.Palier).ThenBy(g => g.Key.Action))
        {
            var ok = g.Where(m => m.Erreur is null).Select(m => m.Millisecondes).Order().ToList();
            double C(int c) => ok.Count == 0 ? 0 : ok[Math.Min(ok.Count - 1, (int)Math.Ceiling(ok.Count * c / 100.0) - 1)];
            Console.WriteLine($"{g.Key.Palier,6}  {g.Key.Action,-36} {g.Count(),5} {g.Count(m => m.Erreur is not null),5} {C(50),8:N0} {C(95),8:N0} {(ok.Count == 0 ? 0 : ok[^1]),8:N0}");
        }
        var erreurs = mesures.Where(m => m.Erreur is not null).GroupBy(m => m.Erreur!).OrderByDescending(g => g.Count()).Take(10).ToList();
        if (erreurs.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Erreurs les plus fréquentes :");
            foreach (var e in erreurs) Console.WriteLine($"  {e.Count(),5} × {e.Key[..Math.Min(160, e.Key.Length)]}");
        }
        Console.WriteLine();
        Console.WriteLine($"Mesures détaillées : {Path.GetFullPath(o.Sortie)}");
    }
}
