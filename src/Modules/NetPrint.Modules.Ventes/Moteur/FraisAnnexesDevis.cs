namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Frais annexes du devis (F18 de DEV100, Spfrais / Spctl19, écran DEV100D9 ; D50005, lot S3c-3).
// 10 lignes : article (SPF010) ou désignation libre, quantité, prix unitaire, % de marge ; prix de vente calculé
// (1 + marge / 100) × PU × quantité, tronqué au centime (Z-ADD de Z156 dans F15PVT). Les frais annexes ne
// sont pas dans le prix du devis : ils sont affichés et imprimés à part. D50005 est par devis et version
// (pas d'hypothèse) : comme DEV100, les écrire depuis une hypothèse les change pour toutes celles de la version.
// =====================================================================
public sealed class LigneFrais
{
    public string Article { get; set; } = "";
    public string Designation { get; set; } = "";
    public int Quantite { get; set; }
    public decimal PrixUnitaire { get; set; }
    public decimal Marge { get; set; }
    public decimal PrixVente { get; set; }

    public bool Vide => Article.Trim() == "" && Designation.Trim() == "" && Quantite == 0 && PrixUnitaire == 0;
    public LigneFrais Copie() => (LigneFrais)MemberwiseClone();
}

// Article trouvé par la recherche F4 (SPF010R), lot S3c-5
public sealed record ArticleFrais(string Code, string Designation, decimal PrixRevient);

internal static class FraisAnnexesDevis
{
    public const int Lignes = 10;
    public const int LongueurArticle = 15;       // F15ART
    public const int LongueurDesignation = 40;   // F15DES

    public static decimal PrixVente(int quantite, decimal prixUnitaire, decimal marge) =>
        quantite <= 0 ? 0 : Math.Truncate((1 + marge / 100m) * (prixUnitaire * quantite) * 100m) / 100m;

    public static decimal Total(IEnumerable<LigneFrais> lignes) => lignes.Sum(x => x.PrixVente);

    // Spctl19 : null si les lignes sont correctes (désignations des articles complétées, prix de vente calculés),
    // sinon le message de la première ligne en erreur. designations : désignation SPF010 par code article connu.
    public static string? Controler(IList<LigneFrais> lignes, IReadOnlyDictionary<string, string> designations)
    {
        if (lignes.Count > Lignes) return $"{Lignes} lignes de frais annexes au plus";
        for (var i = 0; i < lignes.Count; i++)
        {
            var l = lignes[i];
            l.Article = ElementsDevis.Tronquer(l.Article.Trim().ToUpperInvariant(), LongueurArticle);
            l.Designation = ElementsDevis.Tronquer(l.Designation.Trim(), LongueurDesignation);
            l.PrixVente = 0;
            if (l.Vide) continue;
            var n = $"Ligne {i + 1} : ";
            if (l.Article == "" && l.Designation == "") return n + "article ou désignation obligatoire";
            if (l.Quantite <= 0) return n + "quantité obligatoire";
            if (l.Quantite > 99_999_999) return n + "quantité trop grande (8 chiffres)";
            if (l.Article != "")
            {
                if (!designations.TryGetValue(l.Article, out var des)) return n + $"article {l.Article} inconnu (SPF010)";
                if (l.Designation == "") l.Designation = ElementsDevis.Tronquer(des.Trim(), LongueurDesignation);
            }
            if (l.PrixUnitaire <= 0) return n + "prix unitaire obligatoire";
            if (l.PrixUnitaire >= 10_000_000m) return n + "prix unitaire trop grand";
            if (Math.Abs(l.Marge) >= 100m) return n + "marge entre -99,99 et 99,99 %";
            l.PrixVente = PrixVente(l.Quantite, l.PrixUnitaire, l.Marge);
            if (l.PrixVente >= 10_000_000m) return n + "prix de vente trop grand";
        }
        return null;
    }

    public static bool Identiques(IEnumerable<LigneFrais> a, IEnumerable<LigneFrais> b)
    {
        var x = a.Where(l => !l.Vide).ToList();
        var y = b.Where(l => !l.Vide).ToList();
        return x.Count == y.Count && x.Zip(y).All(t => t.First.Article.Trim() == t.Second.Article.Trim()
            && t.First.Designation.Trim() == t.Second.Designation.Trim() && t.First.Quantite == t.Second.Quantite
            && t.First.PrixUnitaire == t.Second.PrixUnitaire && t.First.Marge == t.Second.Marge);
    }
}
