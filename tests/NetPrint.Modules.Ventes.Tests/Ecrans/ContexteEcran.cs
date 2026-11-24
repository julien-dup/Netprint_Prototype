using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// =====================================================================
// Base des tests d'écrans (bUnit) : l'écran est affiché en mémoire, sans base ni navigateur ni session ; les services métier
// sont remplacés par des doublures du test, les services d'interface (dialogues, notifications, fenêtres de choix) sont les vrais.
// Un test « clique » (Click, Change, Submit), répond aux dialogues (Dialogues.Repondre) et vérifie le HTML, les appels
// faits aux services et l'adresse de navigation. Ces tests tournent aussi dans la vérification automatique de GitHub.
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
    }

    // Événements de l'utilisateur. Un événement qui arrive pendant que l'écran finit un traitement asynchrone (suite d'une
    // lecture, rendu) est mis en file par le moteur de rendu : sans attente, le test vérifierait l'écran avant qu'il soit
    // traité (échecs aléatoires sur une machine chargée). Chaque helper attend donc que la file soit vide ; il n'attend pas
    // la fin d'un gestionnaire retenu par une doublure (état « en cours »).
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
    protected static string Texte(AngleSharp.Dom.IElement element) =>
        string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Adresse courante, relative à la racine de l'application (« ventes/proformas/12 »)
    protected string Adresse
    {
        get
        {
            var navigation = Services.GetRequiredService<NavigationManager>();
            return navigation.ToBaseRelativePath(navigation.Uri);
        }
    }
}
