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
if (o.Fusion.Count > 0)
{
    // Essai réparti sur plusieurs postes : bilan des fichiers de mesures réunis
    List<Mesure> reunies;
    try { reunies = [.. o.Fusion.SelectMany(Bilan.Lire)]; }
    catch (InvalidDataException ex) { Console.Error.WriteLine($"Erreur : {ex.Message}"); return 2; }
    Bilan.Ecrire(reunies, null);
    return reunies.Any(m => m.Erreur is not null) ? 1 : 0;
}

using var playwright = await Playwright.CreateAsync();
// Chromium plus sobre : pas de carte graphique ni d'images (l'essai ne regarde pas l'écran). Pas de plafond de processus
// d'affichage : Chromium ne partage pas un processus entre deux contextes (un par utilisateur), il serait sans effet.
// --enable-precise-memory-info : sans lui, performance.memory n'est mis à jour qu'environ toutes les 20 min.
string[] argumentsChromium = ["--disable-gpu", "--blink-settings=imagesEnabled=false", "--disable-extensions", "--mute-audio", "--enable-precise-memory-info"];
await using var navigateur = await playwright.Chromium.LaunchAsync(new() { Headless = !o.Visible, Args = argumentsChromium });
var mesures = new ConcurrentBag<Mesure>();
// Les mesures sont écrites au fil de l'eau : un essai interrompu garde ce qu'il a mesuré
using var fichier = new StreamWriter(o.Sortie, append: false, new System.Text.UTF8Encoding(true)) { AutoFlush = true };
fichier.WriteLine(Bilan.EnTete);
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
if (o.Postes > 1)
    Console.WriteLine($"Poste {o.Poste} sur {o.Postes} : ce poste simule les utilisateurs {o.Poste}, {o.Poste + o.Postes}, {o.Poste + 2 * o.Postes}… " +
        "(paliers comptés sur l'ensemble des postes)");
if (o.Depart is { } depart)
{
    // Les postes d'un essai réparti démarrent ensemble : leurs paliers restent alignés
    var attente = depart - DateTime.Now;
    if (attente > TimeSpan.Zero)
    {
        Console.WriteLine($"Départ à {depart:HH:mm:ss} (dans {attente:hh\\:mm\\:ss}).");
        try { await Task.Delay(attente, arret.Token); } catch (OperationCanceledException) { return 0; }
    }
    else if (attente < TimeSpan.FromSeconds(-1))
        Console.WriteLine($"⚠ Départ avec {-attente.TotalSeconds:N0} s de retard sur {depart:HH:mm:ss} : ce poste est décalé par rapport aux autres.");
    debut.Restart();
}

// Mémoire du poste et taille des pages : relevé toutes les 30 s (fichier <sortie>-memoire.csv)
var taillePages = new ConcurrentDictionary<int, (double TasMo, double Noeuds)>();
Memoire.Releve? dernierReleve = null;
var enCours = 0;   // utilisateurs de ce poste en train de jouer le parcours
var suiviMemoire = Task.Run(SuivreMemoireAsync);

var utilisateurs = new List<Task>();
var actifs = 0;   // utilisateurs lancés, tous postes confondus
foreach (var palier in o.Paliers)
{
    // Montée progressive : un nouvel utilisateur par seconde (sur l'ensemble des postes)
    while (actifs < palier && !arret.IsCancellationRequested)
    {
        var numero = ++actifs;
        if ((numero - 1) % o.Postes == o.Poste - 1) utilisateurs.Add(Task.Run(async () =>
        {
            Interlocked.Increment(ref enCours);
            try { await UtilisateurAsync(numero); }
            catch (Exception ex) when (!arret.IsCancellationRequested)
            {
                // Hors d'un geste (ouverture du contexte, navigateur tombé faute de mémoire…) : noté, l'essai continue
                Noter(new(debut.Elapsed, o.Paliers.LastOrDefault(p => p <= Volatile.Read(ref actifs), o.Paliers[0]), numero,
                    "Utilisateur arrêté", 0, ex.Message.ReplaceLineEndings(" ")));
            }
            catch (Exception)
            {
                // Arrêt de l'essai
            }
            finally
            {
                Interlocked.Decrement(ref enCours);
                taillePages.TryRemove(numero, out _);
            }
        }));
        await Attendre(TimeSpan.FromSeconds(1));
    }
    Console.WriteLine($"[{debut.Elapsed:hh\\:mm\\:ss}] Palier {palier} utilisateurs");
    var finPalier = debut.Elapsed + TimeSpan.FromMinutes(o.Minutes);
    while (debut.Elapsed < finPalier && !arret.IsCancellationRequested)
    {
        var reste = finPalier - debut.Elapsed;
        await Attendre(reste < TimeSpan.FromSeconds(30) ? reste : TimeSpan.FromSeconds(30));
        if (utilisateurs.Count > 0 && utilisateurs.All(u => u.IsCompleted)) { Console.WriteLine("Plus aucun utilisateur actif : arrêt de l'essai."); arret.Cancel(); break; }
        var recentes = mesures.Where(m => m.Instant > debut.Elapsed - TimeSpan.FromSeconds(30)).ToList();
        Console.WriteLine($"[{debut.Elapsed:hh\\:mm\\:ss}] 30 s : {recentes.Count} actions, {recentes.Count(m => m.Erreur is not null)} erreurs, " +
            $"médiane {Centile(recentes, 50):N0} ms, 95e centile {Centile(recentes, 95):N0} ms" + TexteMemoire());
    }
}
arret.Cancel();
await Task.WhenAll([.. utilisateurs, suiviMemoire]);

Bilan.Ecrire([.. mesures], o.Sortie);
Console.WriteLine($"Mémoire du poste : {Path.GetFullPath(FichierMemoire())}");
return mesures.Any(m => m.Erreur is not null) ? 1 : 0;

string FichierMemoire() => Path.ChangeExtension(o.Sortie, null) + "-memoire.csv";

string TexteMemoire()
{
    if (dernierReleve is not { } r) return "";
    var alerte = r.LibreMo is > 0 and < 1024 ? " ⚠ poste à court de mémoire : durées faussées" : "";
    return $" | Chromium {r.ChromiumMo / 1024:N1} Go ({r.Processus} proc.), libre {r.LibreMo / 1024:N1} Go{alerte}";
}

async Task SuivreMemoireAsync()
{
    StreamWriter f;
    try { f = new StreamWriter(FichierMemoire(), append: false, new System.Text.UTF8Encoding(true)) { AutoFlush = true }; }
    catch (IOException ex)
    {
        // Fichier ouvert dans Excel, par exemple : l'essai continue sans relevé de mémoire
        Console.WriteLine($"⚠ Relevé de la mémoire impossible : {ex.Message}");
        return;
    }
    using var fermeture = f;
    f.WriteLine("seconde;utilisateurs;chromium_mo;processus;outil_mo;libre_mo;tas_js_moyen_mo;tas_js_maxi_mo;elements_moyen;elements_maxi");
    static string N0(double v) => v.ToString("F0", CultureInfo.InvariantCulture);
    static string N1(double v) => v.ToString("F1", CultureInfo.InvariantCulture);
    while (!arret.IsCancellationRequested)
    {
        Memoire.Releve r;
        try { r = dernierReleve = Memoire.Relever(); }
        catch (Exception) { await Attendre(TimeSpan.FromSeconds(30)); continue; }
        var pages = taillePages.Values.ToList();
        double Moy(Func<(double TasMo, double Noeuds), double> v) => pages.Count == 0 ? 0 : pages.Average(v);
        double Max(Func<(double TasMo, double Noeuds), double> v) => pages.Count == 0 ? 0 : pages.Max(v);
        f.WriteLine(string.Join(';', N0(debut.Elapsed.TotalSeconds), Volatile.Read(ref enCours), N0(r.ChromiumMo), r.Processus,
            N0(r.OutilMo), N0(r.LibreMo), N1(Moy(p => p.TasMo)), N1(Max(p => p.TasMo)), N0(Moy(p => p.Noeuds)), N0(Max(p => p.Noeuds))));
        await Attendre(TimeSpan.FromSeconds(30));
    }
}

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
        // Après l'arrêt, les pauses ne durent plus : les utilisateurs finiraient leur écran sans pause, tous ensemble, et ces
        // rafales fausseraient le bilan (essai du 27/11 : 2 à 4 s mesurées dans la dernière seconde). Ni mesure ni erreur.
        if (arret.IsCancellationRequested) return;
        var palier = PalierCourant();
        try
        {
            var ms = await faire();
            if (!arret.IsCancellationRequested) Noter(new(debut.Elapsed, palier, numero, action, ms, null));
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

    var boucles = 0;
    while (!arret.IsCancellationRequested)
    {
        // Rechargement de l'application toutes les N boucles (comme un F5) : repart d'une page neuve si elle enfle avec le temps
        if (o.Renouveler > 0 && boucles > 0 && boucles % o.Renouveler == 0)
        {
            await Mesurer("Rechargement de l'application", parcours.RechargerAsync);
            await Pause();
        }
        boucles++;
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
            // Taille de la page : tas JavaScript (Chromium) et nombre d'éléments
            try
            {
                var t = await page.EvaluateAsync<double[]>(
                    "() => [performance.memory ? performance.memory.usedJSHeapSize / 1048576 : 0, document.getElementsByTagName('*').length]");
                taillePages[numero] = (t[0], t[1]);
            }
            catch (Exception)
            {
                // Page fermée par l'arrêt de l'essai : pas de relevé
            }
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
            let derniere = 0, minuterie = 0, cible = null;
            // Ce qui bloque, dit dans l'erreur : indicateur toujours affiché, ou élément modifié sans arrêt
            const decrire = e => {
                if (!e) return '?';
                if (e.nodeType !== 1) e = e.parentElement;
                return e ? e.tagName.toLowerCase() + (e.className ? '.' + String(e.className).trim().replace(/\s+/g, '.') : '') +
                    ' « ' + (e.textContent || '').trim().replace(/\s+/g, ' ').slice(0, 60) + ' »' : '?';
            };
            const obs = new MutationObserver(m => {
                derniere = performance.now();
                cible = m[m.length - 1].target;
                clearTimeout(minuterie);
                minuterie = setTimeout(verifier, 300);
            });
            const finir = (f, v) => { obs.disconnect(); clearTimeout(minuterie); clearTimeout(limite); f(v); };
            const verifier = () => {
                if (document.querySelector('.chargement')) { minuterie = setTimeout(verifier, 100); return; }
                finir(ok, derniere - debut);
            };
            const limite = setTimeout(() => {
                const ch = document.querySelector('.chargement');
                const cause = ch ? 'indicateur toujours affiché : ' + decrire(ch)
                    : derniere === 0 ? 'aucune modification de la page' : 'page modifiée sans arrêt : ' + decrire(cible);
                finir(echec, new Error('écran non stabilisé après ' + delai + ' s (' + cause + ')'));
            }, delai * 1000);
            obs.observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true });
            new Function(geste)();
        })
        """;

    // Lignes de résultat d'une liste ; « Aucune … ne correspond » (ligne-vide) n'en est pas une : sur un mois sans données,
    // l'outil double-cliquait dessus et attendait une fiche qui ne venait pas (« écran non stabilisé »)
    private const string LignesResultat = ".zone-liste tbody tr[class]:not(.ligne-vide), .zone-liste tbody tr[title]:not(.ligne-vide)";

    private Task<double> GesteAsync(string geste) => page.EvaluateAsync<double>(AttendreStabilite, new object[] { geste, o.DelaiSecondes });

    // Rechargement complet sur l'accueil, la session (cookie) restant ouverte : nouveau circuit, page neuve
    public async Task<double> RechargerAsync()
    {
        var chrono = Stopwatch.StartNew();
        await page.GotoAsync("");
        if (new Uri(page.Url).AbsolutePath.TrimEnd('/').EndsWith("/connexion", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("session perdue : retour à la page de connexion");
        await page.WaitForFunctionAsync("() => window.Blazor && typeof window.Blazor.navigateTo === 'function'");
        return chrono.Elapsed.TotalMilliseconds;
    }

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
        return (ms, await page.Locator(LignesResultat).CountAsync());
    }

    // Double-clic sur la première ligne, puis retour à la liste
    public async Task<double> OuvrirPremiereFicheAsync()
    {
        var avant = page.Url;
        var ms = await GesteAsync($$"""
            const l = document.querySelector('{{LignesResultat}}');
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
    public int DelaiSecondes = 60, Renouveler, Postes = 1, Poste = 1;
    public DateTime? Depart;
    public List<string> Fusion = [];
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
                    case "--renouveler": o.Renouveler = (int)Nombre(); break;
                    case "--postes": o.Postes = (int)Nombre(); break;
                    case "--poste": o.Poste = (int)Nombre(); break;
                    case "--depart":
                        var heure = TimeOnly.ParseExact(Valeur(), ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture);
                        o.Depart = DateTime.Today.Add(heure.ToTimeSpan());
                        // Passée de plus de 12 h : c'est demain (lancé à 23:50 pour 00:10) ; sinon, une heure déjà passée
                        if (DateTime.Now - o.Depart > TimeSpan.FromHours(12)) o.Depart = o.Depart.Value.AddDays(1);
                        else if (o.Depart < DateTime.Now) throw new ArgumentException($"--depart {heure:HH:mm} est déjà passé");
                        break;
                    case "--fusionner":
                        while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) o.Fusion.Add(args[++i]);
                        if (o.Fusion.Count == 0) throw new ArgumentException("--fusionner attend un ou plusieurs fichiers de mesures");
                        break;
                    default: throw new ArgumentException($"option inconnue : {args[i]}");
                }
            }
            if (o.Fusion.Count > 0)
            {
                foreach (var f in o.Fusion) if (!File.Exists(f)) throw new ArgumentException($"fichier introuvable : {f}");
                return o;
            }
            if (o.Postes < 1 || o.Poste < 1 || o.Poste > o.Postes) throw new ArgumentException("--poste doit aller de 1 à --postes");
            if (o.Postes > 1 && o.Depart is null) throw new ArgumentException("essai réparti (--postes) : donner la même heure --depart à tous les postes");
            if (o.Paliers.Length == 0 || o.Paliers[0] < 1 || o.PauseMax < o.PauseMin) throw new ArgumentException("paliers ou pause incorrects");
            if (o.Postes > o.Paliers[0]) throw new ArgumentException("le premier palier doit compter au moins un utilisateur par poste");
            if (o.Renouveler < 0) throw new ArgumentException("--renouveler : 0 ou plus");
            if (o.Url == "" || o.Profil == "" || o.Societe == "") throw new ArgumentException("--url, --profil et --societe sont obligatoires");
            if (o.MotDePasse == "") throw new ArgumentException("mot de passe absent : variable d'environnement NETPRINT_CHARGE_MDP");
            // Essai réparti : l'heure de départ dans le nom, la même sur tous les postes
            if (o.Sortie == "") o.Sortie = $"charge-{o.Depart ?? DateTime.Now:yyyyMMdd-HHmm}" + (o.Postes > 1 ? $"-poste{o.Poste}" : "") + ".csv";
            return o;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            Console.Error.WriteLine($"Erreur : {ex.Message}");
            Console.Error.WriteLine("""
                Usage : dotnet run --project tests/NetPrint.Charge -- --url http://serveur:5100 --profil PROFIL --societe 8
                        [--compte 411100] [--paliers 10,25,50] [--ecrans Commandes,Devis,Factures,Dossiers] [--minutes 15] [--pause 5-15] [--delai 60] [--sortie mesures.csv] [--visible]
                        [--renouveler 10] [--postes 2 --poste 1 --depart 14:30]
                Bilan d'un essai réparti : dotnet run --project tests/NetPrint.Charge -- --fusionner poste1.csv poste2.csv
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

    public const string EnTete = "seconde;palier;utilisateur;action;ms;erreur";

    // Relit un fichier de mesures (format de Ligne)
    public static IEnumerable<Mesure> Lire(string fichier)
    {
        var numero = 0;
        foreach (var ligne in File.ReadLines(fichier))
        {
            numero++;
            if (numero == 1)
            {
                // Un fichier de mémoire, ou réenregistré par Excel, n'est pas un fichier de mesures
                if (ligne.TrimStart('﻿') != EnTete) throw new InvalidDataException($"{fichier} : ce n'est pas un fichier de mesures de l'outil (en-tête attendu : {EnTete})");
                continue;
            }
            if (ligne.Length == 0) continue;
            var c = Champs(ligne);
            Mesure m;
            try
            {
                if (c.Count != 6) throw new FormatException();
                m = new(TimeSpan.FromSeconds(double.Parse(c[0], CultureInfo.InvariantCulture)), int.Parse(c[1], CultureInfo.InvariantCulture),
                    int.Parse(c[2], CultureInfo.InvariantCulture), c[3], double.Parse(c[4], CultureInfo.InvariantCulture), c[5] == "" ? null : c[5]);
            }
            catch (FormatException)
            {
                throw new InvalidDataException($"{fichier}, ligne {numero} : illisible ({ligne[..Math.Min(80, ligne.Length)]})");
            }
            yield return m;
        }
    }

    // Champs séparés par « ; », entre guillemets doublés au besoin
    private static List<string> Champs(string ligne)
    {
        var champs = new List<string>();
        var courant = new System.Text.StringBuilder();
        var guillemets = false;
        for (var i = 0; i < ligne.Length; i++)
        {
            var ch = ligne[i];
            if (guillemets)
            {
                if (ch != '"') courant.Append(ch);
                else if (i + 1 < ligne.Length && ligne[i + 1] == '"') { courant.Append('"'); i++; }
                else guillemets = false;
            }
            else if (ch == '"') guillemets = true;
            else if (ch == ';') { champs.Add(courant.ToString()); courant.Clear(); }
            else courant.Append(ch);
        }
        champs.Add(courant.ToString());
        return champs;
    }

    public static void Ecrire(List<Mesure> mesures, string? fichier)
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
        if (fichier is not null) Console.WriteLine($"Mesures détaillées : {Path.GetFullPath(fichier)}");
    }
}
