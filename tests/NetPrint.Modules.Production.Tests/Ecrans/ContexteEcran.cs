using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// =====================================================================
// Base des tests d'écrans (bUnit), comme dans les tests du module Ventes : l'écran est affiché en mémoire, sans base ni
// navigateur ni session ; les services métier sont remplacés par des doublures du test, les services d'interface (dialogues,
// notifications, fenêtres de choix) sont les vrais. Un test « clique » (Click, Change, Submit), répond aux dialogues
// (Dialogues.Repondre) et vérifie le HTML, les appels faits aux services et l'adresse de navigation.
// =====================================================================
public abstract class ContexteEcran : BunitContext
{
    protected ContexteEcran()
    {
        // Culture fr-FR, comme l'application : posée pour tout le projet de tests (CultureDesTests, BaseDeTest.cs)
        // Appels JavaScript des écrans (focus, grilles, téléchargements) : acceptés et ignorés
        JSInterop.Mode = JSRuntimeMode.Loose;
        // Attente des états finaux (WaitForAssertion) : large, pour la vérification de GitHub (machine partagée, plus lente)
        DefaultWaitTimeout = TimeSpan.FromSeconds(10);
        Services.AddScoped<Dialogues>();
        Services.AddScoped<Notifications>();
        Services.AddScoped<FenetresChoix>();
        Services.AddScoped<ExportGrilles>();   // listes longues (LignesGrille) exportables vers Excel
        // Adresses protégées (27/11) : jetons avec une clé éphémère ; aucun écran à identifiant connu (adresses claires gardées)
        Services.AddSingleton(new NetPrint.Socle.Session.JetonsAdresses(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
        Services.AddSingleton(new TableRoutes([]));
        // Éditions PDF : droit accordé par défaut (liens « Éditer » affichés)
        var editions = NSubstitute.Substitute.For<NetPrint.Modules.Production.Services.IEditionsDossier>();
        editions.PeutEditerAsync(Arg.Any<CancellationToken>()).Returns(true);
        Services.AddSingleton(editions);
    }

    // Événements de l'utilisateur. Chaque helper attend que la file du moteur de rendu soit vide (un événement arrivé pendant
    // la fin d'un traitement asynchrone y est mis en file) ; il n'attend pas la fin d'un gestionnaire retenu par un dialogue.
    protected void Clic(IElement element) { element.Click(); Traiter(); }
    protected void DoubleClic(IElement element) { element.DoubleClick(); Traiter(); }
    protected void Soumettre(IElement element) { element.Submit(); Traiter(); }
    protected void Changer<TValeur>(IElement element, TValeur valeur) { element.Change(valeur); Traiter(); }

    // File du moteur de rendu traitée jusqu'ici (les suites déjà en file passent avant)
    protected void Traiter() => Renderer.Dispatcher.InvokeAsync(() => { }).GetAwaiter().GetResult();

    protected Dialogues Dialogues => Services.GetRequiredService<Dialogues>();
    protected Notifications Notifications => Services.GetRequiredService<Notifications>();

    // Texte affiché tel qu'on le lit : blancs du HTML et espaces insécables (séparateur des milliers en français) réduits à un
    // espace simple
    protected static string Texte(IElement element) =>
        string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Bouton dont le texte finit par « texte » (les boutons commencent souvent par un pictogramme)
    protected static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    // Adresse courante, relative à la racine de l'application (« production/dossiers/12/A »)
    protected string Adresse
    {
        get
        {
            var navigation = Services.GetRequiredService<NavigationManager>();
            return navigation.ToBaseRelativePath(navigation.Uri);
        }
    }

    // Adresse de départ (paramètres de requête lus par [SupplyParameterFromQuery]), posée avant l'affichage de l'écran
    protected void Aller(string adresse) => Services.GetRequiredService<NavigationManager>().NavigateTo(adresse);
}
