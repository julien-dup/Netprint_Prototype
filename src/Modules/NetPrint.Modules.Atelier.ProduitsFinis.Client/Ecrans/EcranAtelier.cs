using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Client.Ecrans;

// Base des écrans de la tablette (lot T3) : service, appel au serveur avec ses erreurs (message affiché, session expirée :
// retour à la connexion de l'atelier), curseur dans une zone de saisie (douchette en émulation clavier).
public abstract class EcranAtelier : ComponentBase
{
    public const string ServeurAbsent = "Le serveur NetPrint ne répond pas. Vérifiez le Wi-Fi de la tablette, puis réessayez.";

    [Inject] protected IProduitsFinis Service { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;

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

    // Compte rendu d'une opération : message, palettes créées (« Lots attribués » du terminal), avertissements
    protected void Afficher(OperationAtelier operation)
    {
        Information = operation.PalettesCreees.Count == 0
            ? operation.Message
            : $"{operation.Message} Palettes créées : {string.Join(", ", operation.PalettesCreees)}.";
        Avertissements = operation.Avertissements;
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
