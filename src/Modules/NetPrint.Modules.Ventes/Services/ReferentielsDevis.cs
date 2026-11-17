using System.Collections.Concurrent;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Cache des référentiels de calcul des devis, un par société (lot S1b).
// Remplace le chargement au démarrage de Devis2017 (thread AppService.LoadContext, classes statiques) :
// chargé à la première demande, partagé par les utilisateurs de la société, rechargé après 30 minutes
// (ou à la demande, par Oublier) pour prendre en compte une modification du paramétrage.
// Un chargement en échec n'est pas gardé : la demande suivante relance le chargement.
// =====================================================================
internal sealed class ReferentielsDevis(ReferentielDevisDb2 donnees)
{
    private static readonly TimeSpan DureeDeVie = TimeSpan.FromMinutes(30);

    private sealed record Entree(Task<ReferentielDevis> Chargement, DateTime Le);

    private readonly ConcurrentDictionary<int, Entree> _cache = new();

    public Task<ReferentielDevis> ObtenirAsync(int societe, CancellationToken ct = default)
    {
        var entree = _cache.AddOrUpdate(societe, Nouvelle,
            (s, existante) => existante.Chargement.IsFaulted || existante.Chargement.IsCanceled
                              || DateTime.UtcNow - existante.Le > DureeDeVie
                ? Nouvelle(s)
                : existante);
        return entree.Chargement.WaitAsync(ct);
    }

    public void Oublier(int societe) => _cache.TryRemove(societe, out _);

    // Référentiel déjà chargé avec succès, sans déclencher de chargement (journal des incidents : anomalies de la société)
    public ReferentielDevis? SiCharge(int societe) =>
        _cache.TryGetValue(societe, out var e) && e.Chargement.IsCompletedSuccessfully ? e.Chargement.Result : null;

    private Entree Nouvelle(int societe) => new(Task.Run(() => donnees.Charger(societe)), DateTime.UtcNow);
}
