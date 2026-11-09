using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Doublures des services appelés par les écrans : chaque méthode utile au test est une fonction remplaçable ; les appels sont
// notés pour être vérifiés. Une méthode non prévue par le test échoue (NotSupportedException) plutôt que de répondre au hasard.
// Les réponses arrivent après un passage par le répartiteur (Task.Yield), comme un vrai appel à la base : l'écran affiche son état
// « en cours » entre-temps.
internal sealed class ProformasSimulees : IProformas
{
    public Func<CriteresProformas, ResultatRecherche<ProformaResume>> Rechercher { get; set; } = _ => new([], false);
    public Func<int, FicheProforma?> Lire { get; set; } = _ => null;
    public Action<int> Supprimer { get; set; } = _ => { };
    public List<string> Appels { get; } = [];
    // Recherche retenue jusqu'à ce que le test la libère (état « en cours » de l'écran)
    public TaskCompletionSource? Retenue { get; set; }

    public async Task<ResultatRecherche<ProformaResume>> RechercherAsync(CriteresProformas criteres, CancellationToken ct = default)
    {
        Appels.Add("Rechercher");
        await (Retenue?.Task ?? Task.CompletedTask);
        await Task.Yield();
        return Rechercher(criteres);
    }

    public async Task<FicheProforma?> LireAsync(int numero, CancellationToken ct = default)
    {
        Appels.Add($"Lire {numero}");
        await Task.Yield();
        return Lire(numero);
    }

    public async Task SupprimerAsync(int numero, CancellationToken ct = default)
    {
        Appels.Add($"Supprimer {numero}");
        await Task.Yield();
        Supprimer(numero);
    }

    public Task<SaisieProforma?> PreparerCreationAsync(CleTiers tiers, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<SaisieProforma?> PreparerModificationAsync(int numero, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<SaisieProforma?> PreparerCopieAsync(int numero, CleTiers? tiers, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<LigneSaisieProforma> CompleterLigneAsync(SaisieProforma saisie, LigneSaisieProforma ligne, CancellationToken ct = default) =>
        throw new NotSupportedException();
    public Task<decimal> TauxTvaAsync(string codeLigneVente, DateOnly date, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<int> EnregistrerAsync(SaisieProforma saisie, CancellationToken ct = default) => throw new NotSupportedException();

    // Proforma d'essai : une ligne à 1 000 ex. à 120 € le mille, TVA 20 %
    public static FicheProforma Fiche(int numero, bool passeeEnCommande = false) => new(
        numero, CleTiers.Client(411100, 376), "CLARINS", new DateOnly(2026, 11, 2), "REF-ESSAI", null, new CodeTiers("CH", "Chèque"),
        30, 0, 0, 0, new CodeTiers("", ""), "", "", "", ["CLARINS", "12 AVENUE DE L'ESSAI", "75001 PARIS"], "FR", "EUR", 0, "DLP",
        passeeEnCommande, [new LigneProforma(1, "V01", "402172", "", "Étiquette d'essai", 1000, 120m, "M", 120m, false, [])], [],
        new TotauxProforma(120m, 20m, 24m, 144m));
}

internal sealed class PassageEnCommandeSimule : IPassageEnCommandeProforma
{
    public Func<int, PreparationCommandeProforma> Preparer { get; set; } = n =>
        new(n, CleTiers.Client(411100, 376), CleTiers.Client(411100, 376), false, [], 1);
    public Func<DemandeCommandeProforma, CleCommande> Passer { get; set; } = _ => new(68916, "9");
    // Création retenue jusqu'à ce que le test la libère (état « en cours » de l'écran)
    public TaskCompletionSource? Retenue { get; set; }
    // Copie de chaque demande reçue (la page réutilise la même demande d'un essai à l'autre)
    public List<(HashSet<string> Avertissements, bool ForcerQualite)> Demandes { get; } = [];

    public async Task<PreparationCommandeProforma> PreparerAsync(int numero, CancellationToken ct = default)
    {
        await Task.Yield();
        return Preparer(numero);
    }

    public async Task<CleCommande> PasserEnCommandeAsync(DemandeCommandeProforma demande, CancellationToken ct = default)
    {
        Demandes.Add(([.. demande.AvertissementsAcceptes], demande.ForcerQualite));
        await (Retenue?.Task ?? Task.CompletedTask);
        await Task.Yield();
        return Passer(demande);
    }
}
