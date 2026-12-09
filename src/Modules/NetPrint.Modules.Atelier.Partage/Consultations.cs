namespace NetPrint.Modules.Atelier.Partage;

// Consultation d'une référence, commune aux versions (getEmplacementsArticle d'ArticlesController : même service PHP pour PPG
// et StocksArticles ; remontée au socle au lot SA1)

// Stock d'une référence : article, dépôts principal et surplus de la société, lignes de stock (AP00F) avec leurs unités
public sealed record StockReference(
    string Article, string Designation, string RefImprime, string Client, int DepotPrincipal, int DepotSurplus,
    IReadOnlyList<StockEmplacement> Emplacements);

// Ligne de stock : lot (n° d'OF sur 5 chiffres + clé), dépôt, emplacement, quantité en stock (AP00F.PEQTE), nombre d'unités
public sealed record StockEmplacement(
    int Depot, string NomDepot, string Lot, string Indice, string Emplacement, decimal Quantite, int NombreUnites,
    IReadOnlyList<UniteStock> Unites)
{
    public string Of => Lot.Length == 6 ? $"{Lot[..5]}/{Lot[5..]}" : Lot;
}

public sealed record UniteStock(
    string Sscc, decimal Quantite, string DateFabrication, int NumeroOpr, int NumeroColisage, string ConditionnementFinal,
    string PaletteGroupee);
