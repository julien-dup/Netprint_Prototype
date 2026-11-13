namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Recette du 13/11 : détail du prix de revient atelier dans l'onglet Récap, comme l'écran récapitulatif de DEV100 :
// papier (poids acheté), atelier par atelier (opérations cumulées par atelier, libellé AA00081 « AT »), matières,
// sous-traitance et port (lieux, fractions) ; pour la quantité du devis et en mille plus. Les montants sont ceux des
// postes du dernier calcul (mêmes cumuls que les marges par poste F17) : leur somme est le PRA.
// =====================================================================
public sealed record LigneDetailPrix(string Libelle, string Complement, decimal Total, decimal MillePlus);

public static class DetailPrixRevient
{
    public static List<LigneDetailPrix> Lignes(IReadOnlyList<PosteMarge>? postes, IReadOnlyDictionary<string, string> ateliers,
        int lieux, int fractions)
    {
        var lignes = new List<LigneDetailPrix>();
        if (postes is null) return lignes;
        PosteMarge? Fixe(string code) => postes.FirstOrDefault(p => p.Code == MargesPostes.Code(code));
        bool EstFixe(PosteMarge p) => p.Code == MargesPostes.Code(MargesPostes.Matieres) || p.Code == MargesPostes.Code(MargesPostes.Papiers)
            || p.Code == MargesPostes.Code(MargesPostes.SousTraitance) || p.Code == MargesPostes.Code(MargesPostes.Transport);

        if (Fixe(MargesPostes.Papiers) is { } papier && (papier.PrQuantite != 0 || papier.PrMillePlus != 0))
            lignes.Add(new("Papier", papier.Quantite == 0 ? "" : $"{papier.Quantite:N3} kg", papier.PrQuantite, papier.PrMillePlus));
        foreach (var atelier in postes.Where(p => !EstFixe(p)).GroupBy(p => p.Code[..1]).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var libelle = ateliers.GetValueOrDefault(atelier.Key.Trim()) is { Length: > 0 } l ? $"{atelier.Key} {l}" : $"Atelier {atelier.Key}";
            var sections = string.Join(", ", atelier.Select(p => p.Libelle).Where(x => x != "").Distinct());
            lignes.Add(new(libelle, sections, atelier.Sum(p => p.PrQuantite), atelier.Sum(p => p.PrMillePlus)));
        }
        if (Fixe(MargesPostes.Matieres) is { } matieres && (matieres.PrQuantite != 0 || matieres.PrMillePlus != 0))
            lignes.Add(new("Matières", "", matieres.PrQuantite, matieres.PrMillePlus));
        if (Fixe(MargesPostes.SousTraitance) is { } st && (st.PrQuantite != 0 || st.PrMillePlus != 0))
            lignes.Add(new("Sous-traitance", "", st.PrQuantite, st.PrMillePlus));
        if (Fixe(MargesPostes.Transport) is { } port && (port.PrQuantite != 0 || port.PrMillePlus != 0))
            lignes.Add(new("Port", $"{lieux:00} lieu(x) en {fractions:00} fois", port.PrQuantite, port.PrMillePlus));
        return lignes;
    }
}
