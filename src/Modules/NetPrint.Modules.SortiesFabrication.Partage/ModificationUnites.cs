namespace NetPrint.Modules.SortiesFabrication.Partage;

// =====================================================================
// Modification SSCC (liste « Action » du WinDev : 3. Modification SSCC, FEN_ModificationSSCC ; lot SF5), au bureau seulement.
// Unités (PROD_ENTITE) déclarées sur les sorties de fabrication d'un OF de mise en stock : annuler une unité, ou changer la
// quantité d'une unité à quantité variable (SPF010.AGESTU = 2). Seules les unités fabriquées ou en stock se modifient.
// =====================================================================

public sealed record UniteSortie(
    string Sscc,                    // PROD_ENTITE.NUMERO_SSCC
    int Sortie,                     // DOS010.SFNFAB = PROD_ENTITE.NUMERO_LIGNE_FABRICATION
    DateOnly Date,                  // date de la sortie (DOS010)
    string Article, string Indice,
    int QuantiteSortie,             // DOS010.SFQTEF
    decimal Quantite,               // PROD_ENTITE.QUANTITE_EX
    string Statut,                  // PROD_ENTITE.STATUT
    int Depot, string LibelleDepot, string Emplacement,   // position actuelle de l'unité (PROD_ENTITE)
    bool QuantiteVariable,          // SPF010.AGESTU = 2
    int DepotSortie, string EmplacementSortie,            // position à la sortie de fabrication (DOS010.SFDEP / SFEMP)
    int Commande, string CleCommande,                     // DOS010.SFDOSC / SFCLEC
    string TypeStock)
{
    public bool Modifiable => Statut is "1" or "2";

    public string LibelleStatut => Statut switch
    {
        "0" => "Déclarée", "1" => "Fabriquée", "2" => "En stock", "3" => "En prépa", "4" => "Conditionnée", "5" => "Expédiée",
        "6" => "Sortie ou détruite", "7" => "Retournée par le client", _ => "",
    };
}

public sealed record UnitesOf(int Numero, string Cle, string Designation, string Client, IReadOnlyList<UniteSortie> Unites);

public sealed class ModificationUnites
{
    public int Numero { get; set; }
    public string Cle { get; set; } = "";
    public List<UniteModifiee> Unites { get; set; } = [];
}

public sealed class UniteModifiee
{
    public UniteSortie Origine { get; set; } = null!;
    public bool Annuler { get; set; }
    public decimal? Quantite { get; set; }

    public static UniteModifiee De(UniteSortie u) => new() { Origine = u, Quantite = u.Quantite };

    public bool Changee => Annuler || (Origine.QuantiteVariable && (Quantite ?? 0) != Origine.Quantite);
}
