namespace NetPrint.Modules.SortiesFabrication.Partage;

// Saisie envoyée à l'enregistrement. Classes modifiables : l'écran y lie ses zones (@bind), puis l'envoie telle quelle.
public sealed class SaisieSorties
{
    public int Numero { get; set; }
    public string Cle { get; set; } = "";

    // Type 1 : une sortie
    public DateOnly? Date { get; set; }
    public int? Quantite { get; set; }
    public bool Definitif { get; set; }
    public string Observation { get; set; } = "";
    public int EmpreinteQuantiteFabriquee { get; set; }

    // Confirmations acceptées (« Enregistrer quand même ») : ex. prix d'entrée trop grand, enregistré à 0 (A10)
    public bool Confirme { get; set; }

    // Type 2 : une saisie par article (une ligne sans quantité n'est pas enregistrée)
    public List<SaisieLigneSortie> Lignes { get; set; } = [];
}

public sealed class SaisieLigneSortie
{
    public int Ligne { get; set; }                     // AB0020.LALIG
    public int EmpreinteDejaFabrique { get; set; }     // LAQTEF lu au chargement
    public DateOnly? Date { get; set; }
    public bool Solder { get; set; }
    public int? EmballagePar { get; set; }
    public decimal? PoidsUnitaire { get; set; }
    public List<RepartitionSortie> Repartitions { get; set; } = [];

    public int Total => Repartitions.Sum(r => r.Quantite ?? 0);
}

// Une part de la sortie : quantité, dépôt, emplacement, observation (5 au plus par article, comme le WinDev)
public sealed class RepartitionSortie
{
    public int? Quantite { get; set; }
    public int? Depot { get; set; }
    public string Emplacement { get; set; } = "";
    public string Observation { get; set; } = "";
}

public static class LimitesSaisieSorties
{
    public const int Repartitions = 5;
    public const int QuantiteMaximum = 9_999_999;   // DOS600 : message DOS0049
    public const int Observation = 30;              // DOS010.SFOBS
    public const int Emplacement = 8;               // DOS010.SFEMP
}

// Résultat : erreurs de saisie (rien n'est écrit) ; ou points à confirmer avant d'écrire (rien n'est écrit, renvoyer la saisie
// avec Confirme) ; sinon nombre de sorties écrites et avertissements des suites (recalcul du stock…)
// Ventilations : articles en surplus (DOS005.POPT07) avec la répartition proposée (FEN_SaisieSurplus) ; rien n'est écrit tant
// qu'il y en a : l'écran applique la proposition (modifiable) et renvoie la saisie.
public sealed record ResultatSaisieSorties(
    IReadOnlyList<ErreurSaisieSortie> Erreurs,
    int SortiesEcrites,
    IReadOnlyList<string> Avertissements,
    IReadOnlyList<string> AConfirmer,
    IReadOnlyList<VentilationSurplus>? Ventilations = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<VentilationSurplus> AVentiler => Ventilations ?? [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Reussi => Erreurs.Count == 0 && AConfirmer.Count == 0 && AVentiler.Count == 0;
}

// Article en surplus : ce qui entre au dépôt principal dépasse l'affecté à la commande servie ; Repartitions = proposition
// (dépôt principal jusqu'à l'affecté, le reste au dépôt de surplus, emplacement par emplacement)
public sealed record VentilationSurplus(int Ligne, string Message, IReadOnlyList<RepartitionSortie> Repartitions);

// Ligne = AB0020.LALIG de l'article en faute (0 : en-tête ou type 1) ; Repartition = rang 1 à 5 (0 : la ligne entière)
public sealed record ErreurSaisieSortie(int Ligne, int Repartition, string Message);
