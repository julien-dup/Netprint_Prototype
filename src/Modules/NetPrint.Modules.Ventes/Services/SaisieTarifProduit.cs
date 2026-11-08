using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Saisie d'un tarif quantités d'un produit (FEN_TarifQte : création, modification, copie). En-tête MOD090E (client, 0 / 0 =
// tarif général du produit, date d'application, commentaire, prorata de surface) et tranches MOD090D (R9, R10). En
// modification, la clé (client, date) ne change pas et le tarif lu à l'ouverture (Origine) sert de verrou optimiste.
// =====================================================================
public sealed record CleTarifProduit(int CompteGeneral, int CompteClient, int Date);

// Tranche telle qu'enregistrée (MOD090D)
public sealed record TrancheEnregistree(int Minimum, int Maximum, decimal PrixVente, decimal PrixRevient, string Unite, int Devis, int Version, int Hypothese);

public sealed record OrigineTarifProduit(CleTarifProduit Cle, string Commentaire, string Prorata, IReadOnlyList<TrancheEnregistree> Tranches);

public sealed class SaisieTranche
{
    public int? Minimum { get; set; }
    public int? Maximum { get; set; }
    public decimal? PrixVente { get; set; }
    public decimal? PrixRevient { get; set; }
    public string Unite { get; set; } = "";
    public int? Devis { get; set; }
    public int Version { get; set; }
    public int Hypothese { get; set; }

    // Ligne laissée vide : ignorée (FEN_TarifQte n'enregistrait que les lignes dont la quantité mini est saisie)
    public bool Vide => Minimum is null or 0 && Maximum is null or 0 && PrixVente is null or 0 && PrixRevient is null or 0
        && Unite.Trim() == "" && Devis is null or 0 && Version == 0 && Hypothese == 0;
}

public sealed class SaisieTarifProduit
{
    public const int MaximumTranches = 28;

    public int Produit { get; init; }
    public string DesignationProduit { get; init; } = "";
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public DateOnly? Application { get; set; }
    public string Commentaire { get; set; } = "";
    public bool ProrataSurface { get; set; }
    public List<SaisieTranche> Tranches { get; init; } = [];
    // Unités de vente AA00083 'UV' (code sur 2 caractères, comme CUNITE)
    public IReadOnlyList<(string Code, string Libelle)> Unites { get; init; } = [];
    // Tarif lu à l'ouverture en modification ; null en création et en copie
    public OrigineTarifProduit? Origine { get; init; }

    public bool Modification => Origine is not null;
}

public static class ReglesTarifProduit
{
    // FEN_TarifQte.Controle : date obligatoire, client complet ou tarif général (R9), tranches (R10) : quantité mini et maxi,
    // maxi > mini, pas de chevauchement (une tranche qui en englobe une autre aussi, A8), prix de vente et unité obligatoires,
    // au moins une ligne, 28 au plus ; tailles des colonnes MOD090D. En modification, une tranche lue et laissée telle quelle n'est
    // pas recontrôlée (un ancien tarif du WinDev ou de MOD025 reste enregistrable), sauf son chevauchement avec une tranche changée.
    // Renvoie les tranches à enregistrer, par quantité mini.
    public static IReadOnlyList<TrancheEnregistree> Controler(SaisieTarifProduit s)
    {
        s.Commentaire = s.Commentaire.Trim();
        foreach (var t in s.Tranches) t.Unite = t.Unite.Trim();
        if (!s.Modification)
        {
            if (s.Application is null) throw new RegleMetierException("La date doit être renseignée.");
            if (s.CompteGeneral is not (null or 0) && s.CompteClient is null or 0) throw new RegleMetierException("Le client doit être renseigné.");
            if (s.CompteGeneral is null or 0 && s.CompteClient is not (null or 0)) throw new RegleMetierException("Le compte général doit être renseigné.");
            if (s.CompteGeneral is < 0 or > 999_999 || s.CompteClient is < 0 or > 9_999_999) throw new RegleMetierException("Le client n'existe pas.");
        }
        if (s.Commentaire.Length > 40) throw new RegleMetierException("Le commentaire ne peut dépasser 40 caractères.");

        var lignes = new List<(int Ligne, TrancheEnregistree Tranche, bool Inchangee)>();
        var lues = s.Origine?.Tranches.ToList() ?? [];   // chaque tranche lue ne vaut que pour une ligne (une ligne recopiée est contrôlée)
        for (var i = 0; i < s.Tranches.Count; i++)
        {
            var t = s.Tranches[i];
            if (t.Vide) continue;
            void Erreur(string message) => throw new RegleMetierException($"Ligne {i + 1} : {message}");
            var saisie = new TrancheEnregistree(t.Minimum ?? 0, t.Maximum ?? 0, t.PrixVente ?? 0, t.PrixRevient ?? 0, t.Unite, t.Devis ?? 0, t.Version, t.Hypothese);
            if (lues.Remove(saisie))
            {
                foreach (var (ligne, autre, inchangee) in lignes)
                    if (!inchangee && Chevauche(saisie, autre)) Erreur($"la quantité saisie est déjà comprise dans une borne de quantités (ligne {ligne}).");
                lignes.Add((i + 1, saisie, true));
                continue;
            }
            if (t.Minimum is null or 0) Erreur("la quantité mini doit être renseignée.");
            if (t.Maximum is null or 0) Erreur("la quantité maxi doit être renseignée.");
            if (t.Minimum < 0 || t.Maximum > 9_999_999) Erreur("les quantités doivent être comprises entre 1 et 9 999 999.");
            if (t.Maximum <= t.Minimum) Erreur("la quantité de fin doit être supérieure à la quantité de début.");
            if (t.PrixVente is null or 0) Erreur("le prix de vente doit être renseigné.");
            foreach (var prix in new[] { t.PrixVente ?? 0, t.PrixRevient ?? 0 })
                if (prix < 0 || prix > 9_999_999.99m || decimal.Round(prix, 2) != prix)
                    Erreur("un prix doit être compris entre 0 et 9 999 999,99 avec deux décimales au plus.");
            if (t.Unite == "") Erreur("l'unité doit être renseignée.");
            if (t.Devis is null or 0 && (t.Version != 0 || t.Hypothese != 0)) Erreur("le n° de devis doit être renseigné.");
            if (t.Devis is < 0 or > 99_999 || t.Version is < 0 or > 9 || t.Hypothese is < 0 or > 9)
                Erreur("le devis est incorrect (n° sur 5 chiffres, version et hypothèse de 0 à 9).");
            foreach (var (ligne, autre, _) in lignes)
                if (Chevauche(saisie, autre)) Erreur($"la quantité saisie est déjà comprise dans une borne de quantités (ligne {ligne}).");
            lignes.Add((i + 1, saisie, false));
        }
        if (lignes.Count == 0) throw new RegleMetierException("Au moins une ligne doit être saisie.");
        // Un ancien tarif de plus de 28 tranches (MOD025) peut être modifié sans en ajouter
        if (lignes.Count > Math.Max(SaisieTarifProduit.MaximumTranches, s.Origine?.Tranches.Count ?? 0))
            throw new RegleMetierException($"Un tarif ne peut compter plus de {SaisieTarifProduit.MaximumTranches} tranches.");
        return [.. lignes.Select(l => l.Tranche).OrderBy(t => t.Minimum)];
    }

    // Deux tranches ont une quantité commune (le WinDev ne voyait pas une tranche qui en englobe une autre, A8)
    private static bool Chevauche(TrancheEnregistree a, TrancheEnregistree b) => a.Minimum <= b.Maximum && b.Minimum <= a.Maximum;
}
