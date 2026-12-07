using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Services;

// =====================================================================
// Règles de PPGcontroleSSCC (ArticlesControllerGRAPPG) : après le contrôle d'existence, pour chaque unité dans l'ordre de
// la base, le premier refus arrête tout (message et SSCC en cause). Chaque lot ajoute ses types de contrôle et leur droit.
// =====================================================================
internal static class ControlesUnites
{
    // Droit exigé par un type de contrôle (celui de la fonction qui l'emploie) ; null si le type est inconnu
    public static string? Droit(string type) => type switch
    {
        TypesControle.DeclarationFab => DroitsAtelier.DeclarationFab,
        _ => null,
    };

    // Refus d'une unité pour un type de contrôle ; null si elle passe
    public static string? Refus(string type, UniteLue u)
    {
        // Commun à tous les types : une unité (pas une palette groupée « G ») à quantité 0 est épuisée
        if (!u.Sscc.StartsWith('G') && u.Quantite == 0) return $"L'unité {u.Sscc} est épuisée.";
        return type switch
        {
            // Déclaration de fabrication : l'unité doit être déclarée (SSCC pré-imprimé, statut 0)
            TypesControle.DeclarationFab when u.Statut != "0" => $"L'unité {u.Sscc} a déjà été fabriquée.",
            _ => null,
        };
    }
}
