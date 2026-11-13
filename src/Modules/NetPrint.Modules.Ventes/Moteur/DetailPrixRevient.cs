namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Recette du 13/11 : détail du prix de revient atelier dans l'onglet Récap, comme l'écran récapitulatif de DEV100 :
// papier (poids acheté), atelier par atelier (opérations cumulées par atelier, libellé AA00081 « AT »), matières,
// sous-traitance et port ; pour la quantité du devis et en mille plus. Les montants sont ceux des postes du dernier
// calcul (mêmes cumuls que les marges par poste F17) : leur somme est le PRA.
// =====================================================================
public sealed record LigneDetailPrix(string Libelle, string Complement, decimal Total, decimal MillePlus);

public static class DetailPrixRevient
{
    // MargesPostes.Postes : les 4 postes fixes (matières, papiers, sous-traitance, transport) d'abord, puis les postes
    // atelier + section. On les distingue par leur rang (un poste d'opération peut avoir le même code qu'un poste fixe).
    private const int PostesFixes = 4;

    public static List<LigneDetailPrix> Lignes(IReadOnlyList<PosteMarge>? postes, IReadOnlyDictionary<string, string> ateliers,
        int lieux, int fractions)
    {
        var lignes = new List<LigneDetailPrix>();
        if (postes is null || postes.Count < PostesFixes) return lignes;
        var (matieres, papier, st, port) = (postes[0], postes[1], postes[2], postes[3]);
        static bool Valeur(PosteMarge p) => p.PrQuantite != 0 || p.PrMillePlus != 0;

        if (Valeur(papier)) lignes.Add(new("Papier", papier.Quantite == 0 ? "" : $"{papier.Quantite:N2} kg", papier.PrQuantite, papier.PrMillePlus));
        foreach (var atelier in postes.Skip(PostesFixes).GroupBy(p => p.Code[..1]).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (!atelier.Any(Valeur)) continue;
            var code = atelier.Key.Trim();
            var libelle = code == "" ? "Sans atelier"
                : ateliers.GetValueOrDefault(code) is { Length: > 0 } l ? $"{code} {l}" : $"Atelier {code}";
            var sections = string.Join(", ", atelier.Select(p => p.Libelle).Where(x => x != "").Distinct());
            lignes.Add(new(libelle, sections, atelier.Sum(p => p.PrQuantite), atelier.Sum(p => p.PrMillePlus)));
        }
        if (Valeur(matieres)) lignes.Add(new("Matières", "", matieres.PrQuantite, matieres.PrMillePlus));
        if (Valeur(st)) lignes.Add(new("Sous-traitance", "", st.PrQuantite, st.PrMillePlus));
        if (Valeur(port)) lignes.Add(new("Port", $"{lieux:00} lieu(x) en {fractions:00} fois", port.PrQuantite, port.PrMillePlus));
        return lignes;
    }
}
