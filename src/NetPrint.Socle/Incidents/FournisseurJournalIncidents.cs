using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NetPrint.Socle.Session;

namespace NetPrint.Socle.Incidents;

// =====================================================================
// Toute erreur écrite dans le journal .NET (ILogger, niveau Erreur ou Critique) devient un incident :
// requêtes (API, téléchargements), travaux de fond (FileTravaux), circuit Blazor arrêté hors de la limite d'erreur.
// Les erreurs des écrans passent par LimiteErreurNetPrint (NetPrint.Web), qui en sait plus (actions, écran, anomalies) :
// sa catégorie est ignorée ici pour ne pas les compter deux fois. Les journaux habituels (Observateur d'événements)
// continuent de recevoir les mêmes messages.
// =====================================================================
public sealed class FournisseurJournalIncidents(JournalIncidents journal, IHttpContextAccessor http) : ILoggerProvider
{
    public const string CategorieIncidents = "NetPrint.Incidents";

    private static readonly string[] Ignorees = [CategorieIncidents, "Microsoft.AspNetCore.Components.Web.ErrorBoundary"];

    public ILogger CreateLogger(string categoryName) => new Enregistreur(categoryName, journal, http);

    public void Dispose()
    {
    }

    private sealed class Enregistreur(string categorie, JournalIncidents journal, IHttpContextAccessor http) : ILogger
    {
        private readonly bool _ignoree = Ignorees.Any(c => categorie.StartsWith(c, StringComparison.Ordinal));

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => !_ignoree && logLevel is LogLevel.Error or LogLevel.Critical;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            try
            {
                var le = DateTimeOffset.Now;
                var contexte = http.HttpContext;
                var chemin = contexte?.Request.Path.Value ?? "";
                var origine = contexte is null ? "Serveur"
                    : chemin.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase) ? "Écran (hors limite d'erreur)"
                    : "Requête";

                var i = AnalyseErreur.Creer(exception, le, journal.NouveauNumero(le), origine);
                i.Categorie = categorie;
                i.Niveau = logLevel.ToString();
                i.Message = formatter(state, exception);
                if (i.Module.Length == 0) i.Module = AnalyseErreur.Module(categorie);
                if (contexte is not null && origine == "Requête") i.Adresse = contexte.Request.Path + contexte.Request.QueryString;
                if (contexte?.User.Utilisateur() is { EstConnecte: true } u)
                {
                    i.Societe = u.Societe;
                    i.NomSociete = u.NomSociete;
                    i.Utilisateur = u.Profil;
                }
                i.Empreinte = AnalyseErreur.Empreinte(i);
                journal.Enregistrer(i);
            }
            catch (Exception)
            {
                // Le journal ne doit jamais provoquer d'erreur à son tour (requête terminée, contexte libéré…)
            }
        }
    }
}
