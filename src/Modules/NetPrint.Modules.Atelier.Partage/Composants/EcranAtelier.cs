using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace NetPrint.Modules.Atelier.Partage.Composants;

// Base des écrans de la tablette, toutes versions (lot T3, socle depuis S0) ; chaque famille la dérive avec son service
// (EcranProduitsFinis…) : appel au serveur avec ses erreurs (message affiché, session expirée :
// retour à la connexion de l'atelier), curseur dans une zone de saisie (douchette en émulation clavier).
public abstract class EcranAtelier : ComponentBase
{
    public const string ServeurAbsent = "Le serveur NetPrint ne répond pas. Vérifiez le Wi-Fi de la tablette, puis réessayez.";

    [Inject] protected NavigationManager Navigation { get; set; } = default!;

    // Service commun de la tablette (session, fonctions communes aux versions)
    [Inject] protected IAtelier Atelier { get; set; } = default!;

    protected string? Erreur { get; set; }
    protected string? Information { get; set; }
    protected IReadOnlyList<string> Avertissements { get; set; } = [];
    protected bool Occupe { get; private set; }

    // Appel au serveur : true s'il a abouti ; sinon Erreur porte le message (refus, droit, réseau)
    protected async Task<bool> AppelerAsync(Func<Task> appel)
    {
        Erreur = null;
        Occupe = true;
        try
        {
            await appel();
            return true;
        }
        catch (SessionAtelierExpireeException)
        {
            Navigation.NavigateTo(AdressesAtelier.ConnexionAtelier, forceLoad: true);
            return false;
        }
        catch (Exception ex) when (ex is RefusAtelierException or AccesAtelierRefuseException)
        {
            Erreur = ex.Message;
            return false;
        }
        catch (HttpRequestException)
        {
            Erreur = ServeurAbsent;
            return false;
        }
        finally
        {
            Occupe = false;
        }
    }

    protected void EffacerMessages()
    {
        Erreur = null;
        Information = null;
        Avertissements = [];
    }

    protected static async Task FocaliserAsync(ElementReference zone)
    {
        try { await zone.FocusAsync(); } catch (Exception ex) when (ex is InvalidOperationException or JSException) { }
    }
}
