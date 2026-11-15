using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NetPrint.Socle.Travaux;

// File des travaux de fond de l'application : ce qu'un écran déclenche mais n'a pas à attendre (e-mails internes, recalculs
// d'après validation…). Le travail est soumis après la validation de l'écriture ; il s'exécute hors de l'écran, l'un après
// l'autre, dans l'ordre des soumissions.
//
// Pourquoi pas un Task.Run dans le service : le service d'un écran vit avec son circuit (Scoped). Un travail détaché continue
// avec des objets que la fermeture de l'onglet libère, et rien ne l'attend à l'arrêt de l'application.
//
// Règles pour un travail :
//   - il reçoit ses propres services (une portée neuve par travail), jamais ceux de l'écran ;
//   - il n'a pas de session : la société et le profil lui sont passés en valeurs, IUtilisateurCourant n'y répond pas ;
//   - un échec est écrit dans les journaux avec le libellé du travail et n'arrête pas les suivants.
public interface IFileTravaux
{
    // libelle : ce que fait le travail, pour les journaux (« E-mails des événements du dossier 24728/V »)
    void Soumettre(string libelle, Func<IServiceProvider, CancellationToken, Task> travail);

    // Travaux soumis et pas encore terminés
    int EnAttente { get; }
}

public sealed class FileTravaux(IServiceScopeFactory portees, ILogger<FileTravaux> journal) : BackgroundService, IFileTravaux
{
    private sealed record Travail(string Libelle, Func<IServiceProvider, CancellationToken, Task> Action);

    private readonly Channel<Travail> file = Channel.CreateUnbounded<Travail>(new UnboundedChannelOptions { SingleReader = true });
    private int enAttente;

    public int EnAttente => Volatile.Read(ref enAttente);

    public void Soumettre(string libelle, Func<IServiceProvider, CancellationToken, Task> travail)
    {
        Interlocked.Increment(ref enAttente);
        if (file.Writer.TryWrite(new Travail(libelle, travail))) return;
        // L'application s'arrête : la file n'accepte plus rien
        Interlocked.Decrement(ref enAttente);
        journal.LogWarning("Travail de fond « {Libelle} » non exécuté : l'application s'arrête", libelle);
    }

    // La boucle ne s'arrête que lorsque la file est fermée et vide : elle ne dépend pas du signal d'arrêt, qui couperait
    // les travaux déjà soumis
    protected override async Task ExecuteAsync(CancellationToken arret)
    {
        await foreach (var travail in file.Reader.ReadAllAsync(CancellationToken.None)) await ExecuterAsync(travail);
    }

    // Arrêt de l'application : plus de nouveau travail, ceux déjà soumis sont terminés, dans le délai d'arrêt de l'hôte
    public override async Task StopAsync(CancellationToken delai)
    {
        file.Writer.TryComplete();
        if (ExecuteTask is { } boucle)
            try
            {
                await boucle.WaitAsync(delai);
            }
            catch (OperationCanceledException)
            {
                journal.LogWarning("Arrêt de l'application : {Nombre} travaux de fond n'ont pas pu se terminer à temps", EnAttente);
            }
        await base.StopAsync(delai);
    }

    private async Task ExecuterAsync(Travail travail)
    {
        try
        {
            await using var portee = portees.CreateAsyncScope();
            await travail.Action(portee.ServiceProvider, CancellationToken.None);
        }
        catch (Exception ex)
        {
            journal.LogError(ex, "Travail de fond « {Libelle} » en échec", travail.Libelle);
        }
        finally
        {
            Interlocked.Decrement(ref enAttente);
        }
    }
}
