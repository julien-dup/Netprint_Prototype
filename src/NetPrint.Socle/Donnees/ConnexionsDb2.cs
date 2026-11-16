using System.Data;
using System.Data.Odbc;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;

namespace NetPrint.Socle.Donnees;

// Point unique d'ouverture des connexions DB2 : toute classe de Donnees/ ouvre par « await cnx.OuvrirAsync(ct); ».
//
// Pourquoi pas cnx.OpenAsync : System.Data.Odbc n'a pas de vraie version asynchrone. OpenAsync, ExecuteReaderAsync et ReadAsync
// exécutent l'appel sur le fil appelant et rendent une tâche déjà terminée. Appelée depuis un écran Blazor, une requête bloque
// donc le fil du circuit pendant toute sa durée : pas d'indicateur « Chargement… », bouton jamais grisé, second clic mis en
// file et rejoué ensuite.
//
// OuvrirAsync fait deux choses :
//   1. il attend une place sous le plafond de connexions simultanées (Db2:ConnexionsSimultanees) : au-delà, les demandes
//      patientent (Db2:AttenteConnexionSecondes) puis échouent avec un message clair, au lieu d'ouvrir sans limite des travaux
//      QZDASOINIT sur l'IBM i ;
//   2. il rend la main à l'appelant et fait reprendre la suite de la méthode de Donnees/ sur un fil du pool : l'écran peut
//      se redessiner et traiter les clics pendant la requête. Le service qui attend la méthode de Donnees/ reprend, lui, sur le
//      fil de son circuit comme d'habitude.
public static class ConnexionsDb2
{
    public const int MaximumParDefaut = 100;
    public static readonly TimeSpan AttenteParDefaut = TimeSpan.FromSeconds(30);

    private static PlafondConnexions plafond = new(MaximumParDefaut, AttenteParDefaut);

    // Plafond en vigueur (lecture seule : supervision, tests)
    public static PlafondConnexions Plafond => plafond;

    // À appeler une fois au démarrage (AjouterSocle). Db2:ConnexionsSimultanees = 0 : pas de plafond.
    public static void Configurer(IConfiguration config)
    {
        var maximum = config.GetValue("Db2:ConnexionsSimultanees", MaximumParDefaut);
        var attente = TimeSpan.FromSeconds(config.GetValue("Db2:AttenteConnexionSecondes", AttenteParDefaut.TotalSeconds));
        plafond = new PlafondConnexions(maximum, attente);

        // Chaque requête en cours occupe un fil du pool (ODBC synchrone). Sans ce réglage, le pool ne crée ses fils qu'un à un
        // au-delà du nombre de cœurs : une rafale de requêtes ralentirait tous les utilisateurs.
        var fils = config.GetValue("Db2:FilsMinimum", (maximum > 0 ? maximum : MaximumParDefaut) + Environment.ProcessorCount);
        ThreadPool.GetMinThreads(out var travail, out var entreesSorties);
        if (fils > travail) ThreadPool.SetMinThreads(fils, entreesSorties);
    }

    // Ouvre la connexion sous le plafond ; la suite de la méthode appelante s'exécute sur un fil du pool
    public static HorsFilAppelant OuvrirAsync(this OdbcConnection cnx, CancellationToken ct = default) =>
        new(Task.Run(async () =>
        {
            var place = await plafond.PrendreAsync(ct);
            Ouvrir(cnx, place);
        }, CancellationToken.None));

    // Version synchrone, pour le code déjà exécuté hors du fil d'un écran (chargement des devis dans Task.Run)
    public static void Ouvrir(this OdbcConnection cnx) => Ouvrir(cnx, plafond.Prendre());

    private static void Ouvrir(OdbcConnection cnx, IDisposable place)
    {
        try
        {
            cnx.Open();
        }
        catch
        {
            place.Dispose();
            throw;
        }
        // La place est rendue à la fermeture de la connexion (fin du « using ») ; la rendre deux fois est sans effet
        cnx.StateChange += (_, e) => { if (e.CurrentState == ConnectionState.Closed) place.Dispose(); };
        cnx.Disposed += (_, _) => place.Dispose();
    }
}

// Nombre maximal de connexions DB2 ouvertes en même temps par l'application. maximum <= 0 : pas de plafond.
public sealed class PlafondConnexions(int maximum, TimeSpan attente)
{
    private readonly SemaphoreSlim? places = maximum > 0 ? new SemaphoreSlim(maximum, maximum) : null;

    public int Maximum => maximum;

    // Connexions ouvertes en ce moment (0 sans plafond)
    public int EnCours => places is null ? 0 : maximum - places.CurrentCount;

    public async Task<IDisposable> PrendreAsync(CancellationToken ct = default)
    {
        if (places is null) return Place.Libre;
        if (!await places.WaitAsync(attente, ct)) throw Sature();
        return new Place(places);
    }

    public IDisposable Prendre()
    {
        if (places is null) return Place.Libre;
        if (!places.Wait(attente)) throw Sature();
        return new Place(places);
    }

    // Message affiché tel quel par les écrans (RegleMetierException)
    private RegleMetierException Sature() =>
        new($"Le serveur est très sollicité ({maximum} accès à la base en cours) : réessayez dans un instant.");

    private sealed class Place(SemaphoreSlim? places) : IDisposable
    {
        public static readonly Place Libre = new(null);
        private int rendue;

        public void Dispose()
        {
            if (places is not null && Interlocked.Exchange(ref rendue, 1) == 0) places.Release();
        }
    }
}

// Attente d'une tâche dont la suite s'exécute toujours sur un fil du pool, jamais sur le fil appelant (circuit Blazor), même si
// la tâche est déjà terminée au moment de l'attente. Task.ConfigureAwait(false) ne le garantit pas dans ce dernier cas.
public readonly struct HorsFilAppelant(Task tache)
{
    public Attente GetAwaiter() => new(tache);

    public readonly struct Attente(Task tache) : ICriticalNotifyCompletion
    {
        // Déjà sur un fil sans contexte (pool, tests) et tâche terminée : rien à attendre
        public bool IsCompleted => tache.IsCompleted && SynchronizationContext.Current is null;

        public void GetResult() => tache.GetAwaiter().GetResult();

        public void OnCompleted(Action suite) =>
            tache.ContinueWith(static (_, etat) => ((Action)etat!)(), suite, CancellationToken.None,
                TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);

        public void UnsafeOnCompleted(Action suite) => OnCompleted(suite);
    }
}
