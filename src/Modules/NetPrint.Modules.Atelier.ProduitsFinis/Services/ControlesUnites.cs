using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Règles de PPGcontroleSSCC (ArticlesControllerGRAPPG) : après le contrôle d'existence, pour chaque unité dans l'ordre de
// la base, le premier refus arrête tout (message et SSCC en cause). Chaque lot ajoute ses types de contrôle et leur droit.
// Le contrôle du transfert de dépôt qui demande la base (unité d'un pré-BL ou d'une demande de déstockage) est fait par le
// service (AtelierDb2.PremiereUniteReserveeAsync).
// =====================================================================

// Contexte du contrôle connu du serveur seulement : dépôts de réception de la société (réception Kimmel)
internal sealed record ContexteControle(int DepotReceptionPaye = 0, int DepotReceptionNonPaye = 0)
{
    public static readonly ContexteControle Vide = new();
}

internal static class ControlesUnites
{
    // Droit exigé par un type de contrôle (celui de la fonction qui l'emploie) ; null si le type est inconnu
    public static string? Droit(string type) => type switch
    {
        TypesControle.DeclarationFab => DroitsAtelier.DeclarationFab,
        TypesControle.Stockage => DroitsAtelier.RangementLog,
        TypesControle.TransfertDepot => DroitsAtelier.TransfertSurplus,
        TypesControle.EnvoiKimmel => DroitsAtelier.EnvoiLog,
        TypesControle.ReceptionKimmel => DroitsAtelier.ReceptionLog,
        TypesControle.Fusion or TypesControle.AjoutGroupage or TypesControle.PickingGroupage or TypesControle.Reconditionnement
            => DroitsAtelier.GroupeRef,
        _ => null,
    };

    public static string? Refus(string type, UniteLue u) => Refus(new ControleUnites([u.Sscc], type), u);

    public static string? Refus(ControleUnites c, UniteLue u) => Refus(c, u, ContexteControle.Vide);

    // Refus d'une unité pour un contrôle ; null si elle passe
    public static string? Refus(ControleUnites c, UniteLue u, ContexteControle contexte)
    {
        var groupee = u.Sscc.StartsWith('G');
        // Commun à tous les types : une unité (pas une palette groupée « G ») à quantité 0 est épuisée
        if (!groupee && u.Quantite == 0) return $"L'unité {u.Sscc} est épuisée.";
        var palette = u.PaletteGroupee.Trim();
        var emplacement = u.Unite.Emplacement.Trim();
        switch (c.Type)
        {
            // Déclaration de fabrication : l'unité doit être déclarée (SSCC pré-imprimé, statut 0)
            case TypesControle.DeclarationFab:
                return u.Statut != "0" ? $"L'unité {u.Sscc} a déjà été fabriquée." : null;

            // Stockage (rangement) : fabriquée, pas déjà dans l'emplacement, pas groupée, en stock ou en prépa
            case TypesControle.Stockage:
                if (u.Statut == "0") return $"L'unité {u.Sscc} n'a pas été fabriquée.";
                if (emplacement == c.Emplacement.Trim()) return $"L'unité {u.Sscc} est déjà dans l'emplacement {c.Emplacement.Trim()}.";
                if (palette != "") return $"L'unité {u.Sscc} est groupée sur la palette {palette}.";
                if (!groupee && u.Statut is not ("1" or "2" or "3")) return $"L'unité {u.Sscc} est épuisée ou expédiée.";
                return null;

            // Transfert de dépôt en détail : en stock, dans le dépôt d'origine, pas déjà dans celui de destination
            case TypesControle.TransfertDepot:
                if (u.Quantite == 0) return $"L'unité {u.Sscc} n'est plus en stock.";
                if (u.Statut is not ("1" or "2" or "3")) return $"L'unité {u.Sscc} est expédiée ou détruite.";
                if (u.Unite.Depot == c.DepotDestination) return $"L'unité {u.Sscc} est déjà dans le dépôt de destination.";
                if (u.Unite.Depot != c.DepotOrigine) return $"L'unité {u.Sscc} n'est pas dans le dépôt d'origine.";
                return null;

            // Envoi vers Kimmel : fabriquée, pas déjà dans l'emplacement de transit, pas groupée, en stock ou en prépa
            case TypesControle.EnvoiKimmel:
                if (u.Statut == "0") return $"L'unité {u.Sscc} n'est pas fabriquée.";
                if (emplacement == c.Emplacement.Trim()) return $"L'unité {u.Sscc} est déjà dans l'emplacement {c.Emplacement.Trim()}.";
                if (palette != "") return $"L'unité {u.Sscc} est groupée sur la palette {palette}.";
                if (!groupee && u.Statut is not ("1" or "2" or "3")) return $"L'unité {u.Sscc} est épuisée ou expédiée.";
                return null;

            // Réception de Kimmel : fabriquée, dans un emplacement de transit, groupée seulement sur une palette scannée, pas
            // déjà dans un dépôt de réception, en stock ou en prépa
            case TypesControle.ReceptionKimmel:
                if (u.Statut == "0") return $"L'unité {u.Sscc} n'est pas fabriquée.";
                if (!u.Transit) return $"L'unité {u.Sscc} n'est pas dans un emplacement de transit.";
                if (palette != "" && !c.Sscc.Contains(palette)) return $"L'unité {u.Sscc} est groupée sur la palette {palette}.";
                if (u.Unite.Depot == contexte.DepotReceptionPaye || u.Unite.Depot == contexte.DepotReceptionNonPaye)
                    return $"L'unité {u.Sscc} n'est pas dans le bon dépôt.";
                if (!groupee && u.Statut is not ("1" or "2" or "3")) return $"L'unité {u.Sscc} est épuisée ou expédiée.";
                return null;

            // Fusion, ajout sur une palette groupée, picking, reconditionnement : une palette unitaire fabriquée, en stock ou en
            // prépa ; pas déjà groupée (fusion, ajout)
            case TypesControle.Fusion or TypesControle.AjoutGroupage or TypesControle.PickingGroupage or TypesControle.Reconditionnement:
                if (u.Statut == "0") return $"L'unité {u.Sscc} n'a pas été fabriquée.";
                if (c.Type is TypesControle.Fusion or TypesControle.AjoutGroupage && palette != "")
                    return c.Type == TypesControle.AjoutGroupage
                        ? $"L'unité {u.Sscc} est déjà groupée sur la palette {palette}."
                        : $"L'unité {u.Sscc} est groupée sur la palette {palette}.";
                if (groupee) return $"L'unité {u.Sscc} n'est pas une palette unitaire.";
                if (u.Statut is not ("1" or "2" or "3")) return $"L'unité {u.Sscc} est épuisée.";
                return null;

            default:
                return null;
        }
    }

    // Statuts permis par les écritures de rangement et de transfert (controleStatutsSSCC du PHP) : fabriquée, en stock, en
    // prépa, conditionnée
    public static readonly IReadOnlyList<string> StatutsDeplacables = ["1", "2", "3", "4"];

    // Refus d'écriture d'une unité dont le statut ne permet pas l'opération (message de controleStatutsSSCC) ; null sinon
    public static string? RefusStatut(string sscc, string statut) =>
        StatutsDeplacables.Contains(statut) ? null : $"Unité {sscc} {LibelleStatut(statut)} : opération impossible.";

    public static string LibelleStatut(string statut) => statut switch
    {
        "0" => "déclarée",
        "1" => "fabriquée",
        "2" => "en stock",
        "3" => "en prépa",
        "4" => "conditionnée",
        "5" => "expédiée",
        "6" => "sortie ou détruite",
        "7" => "retournée",
        _ => $"statut {statut}",
    };
}
