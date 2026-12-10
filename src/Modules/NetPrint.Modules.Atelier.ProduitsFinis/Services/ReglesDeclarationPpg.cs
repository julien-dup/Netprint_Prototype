using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// Déclaration de fabrication de PPG (lot T1) : l'OF et l'article viennent des unités scannées (l'écriture est dans le socle)
internal static class ReglesDeclarationPpg
{
    // Une déclaration porte sur un seul article d'un seul OF (le terminal envoie l'OF et l'article de l'unité scannée) :
    // refus de la première unité qui diffère de la première, ou d'une unité sans OF ; null si tout va bien
    public static (string Message, string Sscc)? Refus(IReadOnlyList<UniteControlee> unites)
    {
        if (unites.Count == 0) return ("Au moins une unité doit être saisie.", "");
        var p = unites[0];
        foreach (var u in unites)
        {
            if (u.NumeroOf == 0) return ($"L'unité {u.Sscc} n'est rattachée à aucun OF.", u.Sscc);
            if (u.NumeroOf != p.NumeroOf || u.CleOf != p.CleOf || u.Article != p.Article || u.Indice != p.Indice)
                return ($"L'unité {u.Sscc} n'est pas du même OF ou du même article que l'unité {p.Sscc}.", u.Sscc);
        }
        return null;
    }
}
