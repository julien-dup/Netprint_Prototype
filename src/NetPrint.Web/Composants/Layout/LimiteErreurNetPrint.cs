using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using NetPrint.Socle.Incidents;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Composants.Layout;

// =====================================================================
// Limite d'erreur des écrans (MainLayout) : une exception reste dans l'écran, et devient un incident du journal
// avec ce que seul le circuit de l'utilisateur connaît : sa session (société, profil), l'écran et l'adresse,
// ses dernières actions (écrans ouverts ici, clics gardés par le navigateur), les anomalies notées par les modules.
// Le numéro est attribué tout de suite (avant le premier await) : l'écran rouge l'affiche dès son premier rendu.
// L'incident est aussi écrit dans le journal .NET (Observateur d'événements), en secours.
// =====================================================================
public sealed class LimiteErreurNetPrint : ErrorBoundary
{
    [Inject] private JournalIncidents Journal { get; set; } = default!;
    [Inject] private FilActions Fil { get; set; } = default!;
    [Inject] private IUtilisateurCourant UtilisateurCourant { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private JetonsAdresses Jetons { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private IEnumerable<ISourceAnomalies> SourcesAnomalies { get; set; } = default!;
    [Inject] private ILoggerFactory Journaux { get; set; } = default!;

    // Numéro du dernier incident (écran rouge) et l'incident complet, une fois rassemblé (bouton « Copier le rapport »)
    public string? Numero { get; private set; }
    public Incident? Dernier { get; private set; }

    protected override async Task OnErrorAsync(Exception exception)
    {
        var le = DateTimeOffset.Now;
        var numero = Journal.NouveauNumero(le);
        Numero = numero;
        Dernier = null;

        var incident = AnalyseErreur.Creer(exception, le, numero, "Écran");
        incident.Categorie = typeof(ErrorBoundary).FullName ?? "";
        incident.Niveau = "Error";
        incident.Ecran = Fil.Ecran;
        incident.Adresse = "/" + Jetons.Lisible(Navigation.ToBaseRelativePath(Navigation.Uri));   // adresse claire si protégée
        try
        {
            var u = await UtilisateurCourant.LireAsync();
            incident.Societe = u.Societe;
            incident.NomSociete = u.NomSociete;
            incident.Utilisateur = u.Profil;
        }
        catch (Exception)
        {
            // session illisible : l'incident part sans utilisateur
        }

        incident.Actions = FilActions.Fusionner(Fil.Lire(), await ClicsDuNavigateurAsync());

        if (incident.Societe > 0)
            foreach (var source in SourcesAnomalies)
            {
                try
                {
                    incident.Anomalies.AddRange(source.Lire(incident.Societe));
                }
                catch (Exception)
                {
                    // une source en erreur n'empêche pas l'incident
                }
            }

        Journal.Enregistrer(incident);
        Dernier = incident;
        Journaux.CreateLogger(FournisseurJournalIncidents.CategorieIncidents)
            .LogError(exception, "Incident {Numero} sur {Adresse} (société {Societe}, utilisateur {Utilisateur})",
                numero, incident.Adresse, incident.Societe, incident.Utilisateur);
    }

    // Clics gardés par saisie.js (netprintActions) ; une seconde au plus : un navigateur muet ne retient pas l'incident
    private async Task<List<ActionUtilisateur>> ClicsDuNavigateurAsync()
    {
        try
        {
            using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            var clics = await JS.InvokeAsync<ClicNavigateur[]>("netprintActions", delai.Token);
            return [.. clics.Select(c => new ActionUtilisateur(DateTimeOffset.FromUnixTimeMilliseconds(c.T).ToLocalTime(), c.X))];
        }
        catch (Exception)
        {
            return [];
        }
    }

    private sealed record ClicNavigateur(long T, string X);
}
