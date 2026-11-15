using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Socle.Tests;

// Point unique d'ouverture des connexions DB2 : plafond de connexions simultanées et sortie du fil appelant
public class ConnexionsDb2Tests
{
    // Contexte de synchronisation d'essai, comme celui d'un circuit Blazor : compte les reprises qu'on lui confie
    private sealed class ContexteCircuit : SynchronizationContext
    {
        public int Reprises;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref Reprises);
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }

    private static async Task<bool> ApresAttente(Task tache)
    {
        await new HorsFilAppelant(tache);
        return SynchronizationContext.Current is null;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task La_suite_s_execute_hors_du_fil_appelant(bool dejaTerminee)
    {
        var contexte = new ContexteCircuit();
        var retenue = new TaskCompletionSource();
        if (dejaTerminee) retenue.SetResult();
        var ancien = SynchronizationContext.Current;
        Task<bool> suite;
        try
        {
            SynchronizationContext.SetSynchronizationContext(contexte);
            suite = ApresAttente(retenue.Task);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(ancien);
        }
        retenue.TrySetResult();

        Assert.True(await suite);
        Assert.Equal(0, contexte.Reprises);
    }

    [Fact]
    public async Task L_erreur_d_ouverture_remonte_a_l_appelant()
    {
        var echec = Task.FromException(new InvalidOperationException("IBM i injoignable"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await new HorsFilAppelant(echec));

        Assert.Equal("IBM i injoignable", ex.Message);
    }

    [Fact]
    public async Task Le_plafond_fait_patienter_puis_refuse_avec_un_message_clair()
    {
        var plafond = new PlafondConnexions(2, TimeSpan.FromMilliseconds(50));
        using var premiere = await plafond.PrendreAsync();
        using var deuxieme = await plafond.PrendreAsync();
        Assert.Equal(2, plafond.EnCours);

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => plafond.PrendreAsync());

        Assert.Contains("très sollicité", ex.Message);
        Assert.Throws<RegleMetierException>(() => plafond.Prendre());
    }

    [Fact]
    public async Task Une_place_rendue_sert_a_la_demande_en_attente()
    {
        var plafond = new PlafondConnexions(1, TimeSpan.FromSeconds(10));
        var premiere = await plafond.PrendreAsync();
        var enAttente = plafond.PrendreAsync();
        Assert.False(enAttente.IsCompleted);

        premiere.Dispose();

        using var suivante = await enAttente;
        Assert.Equal(1, plafond.EnCours);
    }

    [Fact]
    public async Task Rendre_deux_fois_la_meme_place_n_en_libere_qu_une()
    {
        var plafond = new PlafondConnexions(2, TimeSpan.FromMilliseconds(50));
        var premiere = await plafond.PrendreAsync();
        using var deuxieme = await plafond.PrendreAsync();

        premiere.Dispose();
        premiere.Dispose();   // fermeture puis libération de la connexion : deux signaux pour une seule place

        Assert.Equal(1, plafond.EnCours);
    }

    [Fact]
    public async Task Sans_plafond_rien_ne_patiente()
    {
        var plafond = new PlafondConnexions(0, TimeSpan.Zero);

        for (var i = 0; i < 500; i++) await plafond.PrendreAsync();

        Assert.Equal(0, plafond.EnCours);
    }

    [Fact]
    public async Task Une_attente_annulee_ne_prend_pas_de_place()
    {
        var plafond = new PlafondConnexions(1, TimeSpan.FromSeconds(10));
        using var premiere = await plafond.PrendreAsync();
        using var annulation = new CancellationTokenSource();
        var enAttente = plafond.PrendreAsync(annulation.Token);

        annulation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enAttente);
        Assert.Equal(1, plafond.EnCours);
    }
}
