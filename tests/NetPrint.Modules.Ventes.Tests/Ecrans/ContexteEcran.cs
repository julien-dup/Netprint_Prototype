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
        Services.AddScoped<Dialogues>();
        Services.AddScoped<Notifications>();
        Services.AddScoped<FenetresChoix>();
    }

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
