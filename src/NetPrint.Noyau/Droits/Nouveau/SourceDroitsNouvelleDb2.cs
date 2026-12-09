using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Nouveau;

// =====================================================================
// Modèle de droits lu dans les tables DRT* et gardé en mémoire pour toute l'application (conception § 5.6).
//   - Relu au plus tard toutes les DureeValidite, et dès qu'une écriture d'administration ou la reprise le change
//     (ModeleNouveauDb2 appelle Vider après chaque validation). Plusieurs serveurs sur la même base : chacun relit au plus
//     tard à l'échéance.
//   - Une seule relecture à la fois. À l'échéance, les autres contrôles continuent avec le modèle en mémoire pendant
//     qu'elle se fait ; après un Vider, ils l'attendent (le modèle en mémoire date d'avant le changement).
//   - Lecture impossible ou modèle incohérent : le dernier modèle lu continue de servir, même après un Vider, et l'erreur
//     est écrite au journal ; nouvel essai après DelaiApresEchec. S'il n'y a jamais eu de modèle, rien n'est permis
//     (SourceDroitsNouvelleDb2 refuse avec « droits indisponibles ») et l'échec est rendu tel quel jusqu'au nouvel essai,
//     sans retenter la base à chaque contrôle.
//   - La lecture se fait en plusieurs requêtes : un modèle pris au milieu d'une écriture peut être incohérent ; il est
//     relu une fois avant d'être compté comme une panne.
// =====================================================================
internal sealed class CacheModeleNouveau(IConfiguration config, ILogger<CacheModeleNouveau> journal)
{
    public static readonly TimeSpan DureeValidite = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DelaiApresEchec = TimeSpan.FromSeconds(30);

    private readonly object _etat = new();
    private readonly SemaphoreSlim _relecture = new(1, 1);
    private SourceDroitsNouvelle? _bon;        // dernier modèle lu sans erreur
    private DateTime _echeance;                // jusqu'à quand il sert sans relecture
    private bool _vide;                        // changé depuis sa lecture : à relire avant de répondre
    private long _version;
    private Exception? _echec;                 // dernier échec, tant qu'aucun modèle n'a pu être lu
    private DateTime _reessai;

    // Pour les tests : remplace la lecture de la base et l'horloge
    internal Func<CancellationToken, Task<ModeleNouveau>>? Lecture { get; init; }
    internal Func<DateTime> Horloge { get; init; } = () => DateTime.UtcNow;

    // Le modèle vient de changer : la prochaine question le relit (le modèle en mémoire reste en secours)
    public void Vider()
    {
        lock (_etat)
        {
            _version++;
            _vide = true;
            _echeance = DateTime.MinValue;
            _reessai = DateTime.MinValue;
        }
    }

    public async Task<SourceDroitsNouvelle> LireAsync(CancellationToken ct)
    {
        lock (_etat)
        {
            if (_bon is not null && Horloge() < _echeance) return _bon;
            if (_bon is null && _echec is not null && Horloge() < _reessai) throw new InvalidOperationException(_echec.Message, _echec);
        }
        // Simple échéance et relecture déjà en cours : le modèle en mémoire sert encore, sans attendre
        if (!await _relecture.WaitAsync(0, ct))
        {
            lock (_etat) { if (_bon is not null && !_vide) return _bon; }
            await _relecture.WaitAsync(ct);
        }
        try
        {
            long version;
            SourceDroitsNouvelle? secours;
            lock (_etat)
            {
                if (_bon is not null && Horloge() < _echeance) return _bon;
                version = _version;
                secours = _bon;
            }
            try
            {
                var lu = await ChargerAsync(ct);
                lock (_etat)
                {
                    _bon = lu;
                    _echec = null;
                    // Vidé pendant la lecture : ce modèle peut dater d'avant le changement, il sert cette fois et sera relu
                    var changeEntreTemps = _version != version;
                    _vide = changeEntreTemps;
                    _echeance = changeEntreTemps ? DateTime.MinValue : Horloge() + DureeValidite;
                }
                return lu;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                journal.LogError(ex, "Droits : lecture du nouveau modèle impossible{Suite}", secours is null ? "" : " (le dernier modèle lu continue de servir)");
                lock (_etat)
                {
                    // Nouvel essai après un délai, pas à chaque contrôle : la base est peut-être en panne
                    _echeance = Horloge() + DelaiApresEchec;
                    _reessai = Horloge() + DelaiApresEchec;
                    if (secours is null) _echec = ex;
                }
                if (secours is null) throw;
                return secours;
            }
        }
        finally
        {
            _relecture.Release();
        }
    }

    private async Task<SourceDroitsNouvelle> ChargerAsync(CancellationToken ct)
    {
        Task<ModeleNouveau> LireModeleAsync() => Lecture is not null ? Lecture(ct) : new ModeleNouveauDb2(config).LireAsync(ct);
        var modele = await LireModeleAsync();
        // Incohérent : peut-être lu au milieu d'une écriture (plusieurs requêtes) ; une seconde lecture tranche
        if (modele.Erreurs().Count > 0) modele = await LireModeleAsync();
        return new SourceDroitsNouvelle(modele);
    }
}

// =====================================================================
// Source des droits en position « Nouveau » de Droits:Modele : les tables DRT*, par le cache commun.
//   - lecture impossible (et aucun modèle déjà lu) : l'action est refusée avec « droits indisponibles », ce n'est pas un
//     « accès refusé » ordinaire (conception § 5.6) ; à la connexion, ControleAcces le traite comme une panne de lecture ;
//   - mode démo sans base : tout est permis (utilisateur fictif au niveau direction, conception § 5.6).
// =====================================================================
internal sealed class SourceDroitsNouvelleDb2(CacheModeleNouveau cache, IConfiguration config, IHostEnvironment env) : ISourceDroits, ISourceDroitsGroupee
{
    public const string MessageIndisponible = "Droits indisponibles : la lecture des droits a échoué. Réessayez dans quelques instants.";

    private bool DemoSansBase => ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine));

    private async Task<SourceDroitsNouvelle> SourceAsync(CancellationToken ct)
    {
        try
        {
            return await cache.LireAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DroitsIndisponiblesException(MessageIndisponible, ex);
        }
    }

    public async Task<bool> PeutAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        DemoSansBase || await (await SourceAsync(ct)).PeutAsync(utilisateur, droit, ct);

    public async Task<Portee> PorteeAsync(UtilisateurConnecte utilisateur, Droit droit, CancellationToken ct) =>
        DemoSansBase ? Portee.Tout : await (await SourceAsync(ct)).PorteeAsync(utilisateur, droit, ct);

    public async Task<bool> SocieteAutoriseeAsync(string profil, int societe, CancellationToken ct) =>
        DemoSansBase || await (await SourceAsync(ct)).SocieteAutoriseeAsync(profil, societe, ct);

    public async Task<IReadOnlySet<string>> PermisAsync(UtilisateurConnecte utilisateur, IReadOnlyList<Droit> droits, CancellationToken ct) =>
        DemoSansBase ? droits.Select(d => d.Code).ToHashSet() : await (await SourceAsync(ct)).PermisAsync(utilisateur, droits, ct);
}
