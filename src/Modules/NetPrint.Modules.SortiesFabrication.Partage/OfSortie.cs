namespace NetPrint.Modules.SortiesFabrication.Partage;

// =====================================================================
// OF chargé pour la saisie des sorties (DOS600 : types 1 et 2 ; SortiesFabrication : type 2).
//   - type 1 (fabrication client) : une sortie = date, quantité, partiel / définitif, observation ; pas de stock ;
//   - type 2 (mise en stock) : une ligne par article à fabriquer (AB0020), chacune avec ses répartitions.
// Les empreintes (déjà fabriqué lu au chargement) permettent de refuser l'enregistrement si une autre sortie a été
// saisie entre-temps (5250, WinDev, autre tablette).
// =====================================================================
public sealed record OfSortie(
    int Numero,
    string Cle,
    int Type,                       // AB001.CCTYPC : 1 fabrication client, 2 mise en stock
    string Designation,             // AB001.CCDES1
    string Client,                  // AA0003.CMODIR
    int QuantiteCommandee,          // AB001.CCQTEC
    int Tolerance,                  // AB001.CCQTOL (type 1 : cumul fabriqué ≤ commandé + tolérance)
    int QuantiteFabriquee,          // AB001.CCQTEF (empreinte du type 1)
    int QuantiteLivree,             // AB001.CCQTEL
    bool SolderParDefaut,           // DOS005.PDDEVT, 7e car. « D »
    IReadOnlyList<LigneOfSortie> Lignes,
    IReadOnlyList<DepotSortie> Depots,
    string Avertissement = "",      // ex. OF en cours de modification sur un autre poste (l'enregistrement le refusera)
    IReadOnlyList<SortieFaite>? SortiesFaites = null);   // modification (SF4) : les sorties déjà faites des articles

// Article à fabriquer (AB0020) et ce qui est proposé pour sa sortie
public sealed record LigneOfSortie(
    int Ligne,                      // AB0020.LALIG
    string Article,
    string Indice,
    string Designation,             // SPF010.ADES
    string ReferenceImpression,     // SPF010.ARFIMP
    int QuantiteAFabriquer,         // LAQTEC
    int DejaFabrique,               // LAQTEF (empreinte)
    int Commande,                   // LADOSC (0 : sans commande)
    string CleCommande,             // LACLDC
    int QuantiteAffectee,           // LAQTEA
    bool Soldee,                    // LASOLD = O
    bool GereEnStock,               // SPF010.ASTK = O : dépôt (et emplacement) à saisir, entrée en stock MS
    bool GereEmplacement,           // AG00F.TSEMP du type de stock
    string TypeStock,
    int DepotPropose,               // LADEPD, sinon dépôt principal (STO005.PSDEPP)
    string EmplacementPropose,      // AH00F.CEMPD du code mouvement MS
    int EmballagePar,               // lot (AL00F.PLEMB1), sinon article (SPF010.AEMBP)
    decimal PoidsUnitaire,          // lot (AL00F.PLPSD1), sinon article (SPF010.APDSU)
    int MoisDlu)                    // SPF010.ANBDLU : DLU = date de sortie + n mois (si LADLU vide)
{
    public int Reste => Math.Max(0, QuantiteAFabriquer - DejaFabrique);

    // Déjà fabriqué au-delà de l'affecté à la commande : surplus (DOS600, WinDev)
    public bool Surplus => Commande != 0 && DejaFabrique > QuantiteAffectee;
}

public sealed record DepotSortie(int Code, string Libelle, string Type);   // B100F : RDEP, DDIR, DSTYPE (Q quarantaine, S surplus)
