using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace NetPrint.Socle.Incidents;

// =====================================================================
// Journal des incidents (un seul pour toute l'application, tous modules confondus : le module est une colonne).
// Fichiers du jour dans Journal:Dossier (C:\SAAS\Journal sur la VM, App_Data\journal sur le poste) :
//   incidents-AAAA-MM-JJ.txt   fiches lisibles (Bloc-notes) ; une répétition rapprochée = une ligne courte
//   incidents-AAAA-MM-JJ.jsonl une ligne JSON par incident, relue par l'écran Journal des incidents
// Prévu pour plusieurs dizaines d'utilisateurs simultanés :
//   - Enregistrer ne fait que déposer l'incident dans une file en mémoire : l'écran n'attend jamais le disque ;
//   - un seul fil écrit, par lots (une rafale d'erreurs = un passage sur le disque) ;
//   - file bornée (5 000) : au-delà, les plus anciens en attente sont abandonnés plutôt que de saturer le serveur ;
//   - rafale (plus de 20 fois la même erreur au même endroit dans la minute) : la suite est abrégée (sans pile) ;
//   - aucune base de données : le journal reste disponible quand DB2 ne l'est pas, et ne prend aucune connexion.
// Fichiers gardés Journal:ConservationJours jours (90 par défaut), purgés une fois par jour.
// =====================================================================
public sealed record ReglagesJournal(string Dossier, int ConservationJours, IReadOnlyList<string> Profils)
{
    public static ReglagesJournal Lire(IConfiguration config, IHostEnvironment env)
    {
        var dossier = config["Journal:Dossier"];
        if (string.IsNullOrWhiteSpace(dossier)) dossier = Path.Combine(env.ContentRootPath, "App_Data", "journal");
        var jours = int.TryParse(config["Journal:ConservationJours"], out var j) && j > 0 ? j : 90;
        var profils = config.GetSection("Journal:Profils").GetChildren()
            .Select(c => (c.Value ?? "").Trim())
            .Where(v => v.Length > 0)
            .ToList();
        return new ReglagesJournal(dossier, jours, profils);
    }

    // Journal:Profils vide : tout utilisateur connecté voit l'écran du journal (prototype) ; sinon, les profils listés
    public bool Autorise(string profil) =>
        Profils.Count == 0 || Profils.Contains(profil, StringComparer.OrdinalIgnoreCase);
}

public sealed class JournalIncidents(ReglagesJournal reglages) : BackgroundService
{
    private const int MaxEnAttente = 5000;
    private const int RafaleParMinute = 20;
    private const int MaxLus = 10_000;
    private const int JoursLisibles = 92;
    private static readonly TimeSpan FenetreRepetition = TimeSpan.FromMinutes(1);
    private static readonly string Separateur = new('=', 100);
    private static readonly Encoding Utf8SansBom = new UTF8Encoding(false);
    private static readonly Encoding Utf8AvecBom = new UTF8Encoding(true);   // le Bloc-notes reconnaît l'UTF-8 à coup sûr

    private readonly Channel<Incident> _file = Channel.CreateBounded<Incident>(
        new BoundedChannelOptions(MaxEnAttente) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    // Compteur de rafale par empreinte (minute en cours, nombre)
    private readonly ConcurrentDictionary<string, (long Minute, int Nombre)> _rafales = new();

    // Fichier lisible : dernière fiche complète écrite par empreinte (utilisé par le seul fil d'écriture)
    private readonly Dictionary<string, (string Numero, DateTimeOffset Le)> _dernieresFiches = new();
    private DateOnly _dernierePurge;

    public ReglagesJournal Reglages => reglages;

    // Dernier échec d'écriture (dossier absent, droits du pool IIS…) : affiché par l'écran du journal
    public string? DerniereErreurEcriture { get; private set; }

    // INC-AAAAMMJJ-HHMMSS-XX : à donner au développeur (affiché sur l'écran rouge)
    public string NouveauNumero(DateTimeOffset le) => $"INC-{le:yyyyMMdd}-{le:HHmmss}-{Random.Shared.Next(256):X2}";

    // Dépose l'incident (ne bloque jamais, ne lève jamais)
    public void Enregistrer(Incident i)
    {
        try
        {
            if (i.Numero.Length == 0) i.Numero = NouveauNumero(i.Le);
            if (i.Empreinte.Length == 0) i.Empreinte = AnalyseErreur.Empreinte(i);
            var minute = i.Le.ToUnixTimeSeconds() / 60;
            var rafale = _rafales.AddOrUpdate(i.Empreinte,
                _ => (minute, 1),
                (_, a) => a.Minute == minute ? (minute, a.Nombre + 1) : (minute, 1));
            if (rafale.Nombre > RafaleParMinute)
            {
                i.Abrege = true;
                i.Pile = "";
                i.Actions = [];
            }
            if (_rafales.Count > 1000) _rafales.Clear();   // garde-fou mémoire (empreintes très variées)
            _file.Writer.TryWrite(i);
        }
        catch (Exception)
        {
            // Le journal ne doit jamais provoquer d'erreur à son tour
        }
    }

    protected override async Task ExecuteAsync(CancellationToken arret)
    {
        Purger();
        var lot = new List<Incident>();
        try
        {
            while (await _file.Reader.WaitToReadAsync(arret))
            {
                await Task.Delay(200, arret);   // une rafale s'écrit en un seul passage
                while (lot.Count < 500 && _file.Reader.TryRead(out var i)) lot.Add(i);
                Ecrire(lot);
                lot.Clear();
                Purger();
            }
        }
        catch (OperationCanceledException) when (arret.IsCancellationRequested)
        {
            // Arrêt de l'application (recyclage du pool IIS) : on écrit ce qui reste ci-dessous
        }
        Vider();
    }

    // Arrêt : depuis .NET 10, ExecuteAsync tourne entièrement en tâche de fond et peut ne jamais démarrer si l'arrêt arrive
    // tout de suite (cas des tests). On écrit donc ici ce qui reste dans la file, après l'arrêt du fil d'écriture.
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        Vider();
    }

    private void Vider()
    {
        var reste = new List<Incident>();
        while (_file.Reader.TryRead(out var i)) reste.Add(i);
        if (reste.Count > 0) Ecrire(reste);
    }

    // Incidents du plus récent au plus ancien, sur 92 jours au plus et 10 000 incidents au plus (garde-fou de la charte)
    public Task<IReadOnlyList<Incident>> LireAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<Incident>>(() =>
        {
            if (au < du) (du, au) = (au, du);
            if (au.DayNumber - du.DayNumber > JoursLisibles) du = au.AddDays(-JoursLisibles);
            var lus = new List<Incident>();
            for (var jour = au; jour >= du && lus.Count < MaxLus; jour = jour.AddDays(-1))
            {
                ct.ThrowIfCancellationRequested();
                var chemin = Chemin(jour, "jsonl");
                if (!File.Exists(chemin)) continue;
                // Partage en écriture : le fil d'écriture peut ajouter au même moment
                using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var lecteur = new StreamReader(flux, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var duJour = new List<Incident>();
                while (lecteur.ReadLine() is { } ligne)
                    if (FormatIncident.LireJson(ligne) is { } i) duJour.Add(i);
                lus.AddRange(duJour.OrderByDescending(i => i.Le));
            }
            return lus.Count > MaxLus ? lus.GetRange(0, MaxLus) : lus;
        }, ct);

    // Un incident par son numéro (la date est dans le numéro) ; null s'il n'est pas (encore) écrit
    public async Task<Incident?> TrouverAsync(string numero, CancellationToken ct = default)
    {
        numero = numero.Trim().ToUpperInvariant();
        if (numero.Length < 12 || !numero.StartsWith("INC-", StringComparison.Ordinal)
            || !DateOnly.TryParseExact(numero[4..12], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jour))
            return null;
        var lus = await LireAsync(jour, jour, ct);
        return lus.FirstOrDefault(i => i.Numero == numero);
    }

    // Un seul écrivain à la fois : le fil d'écriture, ou StopAsync après lui
    private readonly Lock _verrouEcriture = new();

    private void Ecrire(List<Incident> lot)
    {
        lock (_verrouEcriture) EcrireSousVerrou(lot);
    }

    private void EcrireSousVerrou(List<Incident> lot)
    {
        try
        {
            Directory.CreateDirectory(reglages.Dossier);
            foreach (var jour in lot.GroupBy(i => DateOnly.FromDateTime(i.Le.LocalDateTime)))
            {
                var json = new StringBuilder();
                var texte = new StringBuilder();
                foreach (var i in jour)
                {
                    json.AppendLine(FormatIncident.Json(i));
                    if (_dernieresFiches.TryGetValue(i.Empreinte, out var precedente) && i.Le - precedente.Le < FenetreRepetition)
                    {
                        texte.AppendLine(FormatIncident.LigneRepetition(i, precedente.Numero));
                    }
                    else
                    {
                        _dernieresFiches[i.Empreinte] = (i.Numero, i.Le);
                        texte.AppendLine(Separateur).Append(FormatIncident.Fiche(i));
                    }
                }
                Ajouter(Chemin(jour.Key, "jsonl"), json.ToString(), Utf8SansBom);
                Ajouter(Chemin(jour.Key, "txt"), texte.ToString(), Utf8AvecBom);
            }
            if (_dernieresFiches.Count > 1000) _dernieresFiches.Clear();
            DerniereErreurEcriture = null;
        }
        catch (Exception e)
        {
            DerniereErreurEcriture = $"{DateTime.Now:dd/MM/yyyy HH:mm:ss} · écriture dans {reglages.Dossier} impossible : {e.Message}";
        }
    }

    // Deux processus (recyclage IIS qui se chevauche) peuvent viser le même fichier : quelques essais espacés
    private static void Ajouter(string chemin, string contenu, Encoding encodage)
    {
        for (var essai = 1; ; essai++)
        {
            try
            {
                File.AppendAllText(chemin, contenu, encodage);
                return;
            }
            catch (IOException) when (essai < 5)
            {
                Thread.Sleep(100 * essai);
            }
        }
    }

    private void Purger()
    {
        var aujourdhui = DateOnly.FromDateTime(DateTime.Now);
        if (_dernierePurge == aujourdhui) return;
        _dernierePurge = aujourdhui;
        try
        {
            if (!Directory.Exists(reglages.Dossier)) return;
            var limite = aujourdhui.AddDays(-reglages.ConservationJours);
            foreach (var fichier in Directory.EnumerateFiles(reglages.Dossier, "incidents-*.*"))
                if (DateDuFichier(fichier) is { } d && d < limite) File.Delete(fichier);
        }
        catch (Exception e)
        {
            DerniereErreurEcriture = $"{DateTime.Now:dd/MM/yyyy HH:mm:ss} · purge de {reglages.Dossier} impossible : {e.Message}";
        }
    }

    private string Chemin(DateOnly jour, string extension) =>
        Path.Combine(reglages.Dossier, $"incidents-{jour:yyyy-MM-dd}.{extension}");

    // « incidents-2026-11-17.jsonl » → 17/11/2026
    private static DateOnly? DateDuFichier(string chemin)
    {
        var nom = Path.GetFileNameWithoutExtension(chemin);
        return nom.Length >= 20
               && DateOnly.TryParseExact(nom[10..20], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;
    }
}
