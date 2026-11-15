using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NetPrint.Socle.Travaux;

namespace NetPrint.Socle.Tests;

// File des travaux de fond : exécution dans l'ordre, une portée de services par travail, échecs tracés, arrêt qui termine
public class FileTravauxTests
{
    private sealed class Compteur : IDisposable
    {
        public static int Libres;
        public void Dispose() => Interlocked.Increment(ref Libres);
    }

    private sealed class JournalEssai : ILogger<FileTravaux>
    {
        public readonly List<string> Messages = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Messages) Messages.Add($"{logLevel} {formatter(state, exception)}");
        }
    }

    private static (FileTravaux File, JournalEssai Journal) Creer()
    {
        var services = new ServiceCollection().AddScoped<Compteur>().BuildServiceProvider();
        var journal = new JournalEssai();
        return (new FileTravaux(services.GetRequiredService<IServiceScopeFactory>(), journal), journal);
    }

    private static async Task Attendre(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "Les travaux de fond ne se sont pas terminés à temps.");
    }

    [Fact]
    public async Task Les_travaux_s_executent_dans_l_ordre_des_soumissions()
    {
        var (file, _) = Creer();
        var ordre = new List<int>();
        for (var i = 1; i <= 5; i++)
        {
            var n = i;
            file.Soumettre($"travail {n}", async (_, _) => { await Task.Delay(5 * (6 - n)); lock (ordre) ordre.Add(n); });
        }
        Assert.Equal(5, file.EnAttente);

        await file.StartAsync(default);
        await Attendre(() => file.EnAttente == 0);
        await file.StopAsync(default);

        Assert.Equal([1, 2, 3, 4, 5], ordre);
    }

    [Fact]
    public async Task Chaque_travail_a_ses_propres_services_liberes_a_la_fin()
    {
        var (file, _) = Creer();
        var vus = new List<Compteur>();
        var avant = Compteur.Libres;
        file.Soumettre("premier", (sp, _) => { vus.Add(sp.GetRequiredService<Compteur>()); return Task.CompletedTask; });
        file.Soumettre("second", (sp, _) => { vus.Add(sp.GetRequiredService<Compteur>()); return Task.CompletedTask; });

        await file.StartAsync(default);
        await Attendre(() => file.EnAttente == 0);
        await file.StopAsync(default);

        Assert.NotSame(vus[0], vus[1]);
        Assert.Equal(avant + 2, Compteur.Libres);
    }

    [Fact]
    public async Task Un_echec_est_trace_avec_son_libelle_et_n_arrete_pas_les_suivants()
    {
        var (file, journal) = Creer();
        var fait = false;
        file.Soumettre("E-mails du dossier 24728/V", (_, _) => throw new InvalidOperationException("serveur de messagerie injoignable"));
        file.Soumettre("suivant", (_, _) => { fait = true; return Task.CompletedTask; });

        await file.StartAsync(default);
        await Attendre(() => file.EnAttente == 0);
        await file.StopAsync(default);

        Assert.True(fait);
        Assert.Contains(journal.Messages, m => m.StartsWith("Error") && m.Contains("E-mails du dossier 24728/V"));
    }

    [Fact]
    public async Task L_arret_termine_les_travaux_deja_soumis()
    {
        var (file, _) = Creer();
        var faits = 0;
        await file.StartAsync(default);
        for (var i = 0; i < 20; i++) file.Soumettre("travail", async (_, _) => { await Task.Delay(5); Interlocked.Increment(ref faits); });

        await file.StopAsync(default);

        Assert.Equal(20, faits);
        Assert.Equal(0, file.EnAttente);
    }

    [Fact]
    public async Task Apres_l_arret_un_travail_soumis_est_refuse_et_trace()
    {
        var (file, journal) = Creer();
        await file.StartAsync(default);
        await file.StopAsync(default);

        file.Soumettre("trop tard", (_, _) => Task.CompletedTask);

        Assert.Equal(0, file.EnAttente);
        Assert.Contains(journal.Messages, m => m.StartsWith("Warning") && m.Contains("trop tard"));
    }
}
