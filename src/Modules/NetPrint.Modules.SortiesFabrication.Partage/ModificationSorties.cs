namespace NetPrint.Modules.SortiesFabrication.Partage;

// =====================================================================
// Modification des sorties de fabrication (liste « Action » du WinDev : 2. Modification ; lot SF4), au bureau seulement
// (décision du 03/12 : la tablette ne fait que la saisie). OF de mise en stock (type 2), comme le WinDev.
// Chaque sortie déjà faite (DOS010) d'un article : date, quantité, dépôt, emplacement, emballage par, poids, observation ;
// quantité 0 = suppression. Les sorties hors de la période de stock ouverte sont en lecture seule.
// =====================================================================

// Sortie déjà faite (DOS010), telle que lue au chargement
public sealed record SortieFaite(
    int Ligne,                      // AB0020.LALIG de l'article
    int Numero,                     // DOS010.SFNFAB
    DateOnly Date,                  // SFDSAA / SFDSMM / SFDSJJ
    int Quantite,                   // SFQTEF
    int Depot,                      // SFDEP
    string Emplacement,             // SFEMP
    int EmballagePar,               // SFEMB1
    decimal PoidsUnitaire,          // SFPOID
    string Observation,             // SFOBS
    bool Modifiable);               // date dans la période de stock ouverte du type de stock de l'article

public sealed class ModificationSorties
{
    public int Numero { get; set; }
    public string Cle { get; set; } = "";
    public List<LigneModifiee> Lignes { get; set; } = [];
}

public sealed class LigneModifiee
{
    public int Ligne { get; set; }
    public bool Solder { get; set; }
    public int EmpreinteDejaFabrique { get; set; }        // AB0020.LAQTEF lu au chargement
    public List<SortieModifiee> Sorties { get; set; } = [];
}

// Nouvelles valeurs d'une sortie ; Origine = la sortie telle que lue au chargement (refus si elle a changé entre-temps)
public sealed class SortieModifiee
{
    public SortieFaite Origine { get; set; } = null!;
    public DateOnly? Date { get; set; }
    public int? Quantite { get; set; }
    public int? Depot { get; set; }
    public string Emplacement { get; set; } = "";
    public int? EmballagePar { get; set; }
    public decimal? PoidsUnitaire { get; set; }
    public string Observation { get; set; } = "";

    public static SortieModifiee De(SortieFaite s) => new()
    {
        Origine = s, Date = s.Date, Quantite = s.Quantite, Depot = s.Depot == 0 ? null : s.Depot, Emplacement = s.Emplacement.Trim(),
        EmballagePar = s.EmballagePar == 0 ? null : s.EmballagePar, PoidsUnitaire = s.PoidsUnitaire == 0 ? null : s.PoidsUnitaire,
        Observation = s.Observation.Trim(),
    };

    public bool Changee =>
        Date != Origine.Date || (Quantite ?? 0) != Origine.Quantite || (Depot ?? 0) != Origine.Depot
        || !string.Equals((Emplacement ?? "").Trim(), Origine.Emplacement.Trim(), StringComparison.OrdinalIgnoreCase)
        || (EmballagePar ?? 0) != Origine.EmballagePar || (PoidsUnitaire ?? 0) != Origine.PoidsUnitaire
        || (Observation ?? "").Trim() != Origine.Observation.Trim();
}
