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

// Dépôts et articles d'un OF, communs aux versions (APDepots, getofarticles : mêmes services PHP pour PPG et StocksArticles ;
// remontés au socle au lot SA2)

// Dépôt de la tablette : Detail = géré par unités (B100F.DTABTYP = 1), sinon en global (une pseudo-unité par article et lot)
public sealed record DepotAtelier(int Code, string Libelle, bool Detail, string EmplacementDefaut);

public sealed record ArticlesOf(
    int NumeroOf, string CleOf, string Client, string Designation1, string Designation2, IReadOnlyList<ArticleOf> Articles);

public sealed record ArticleOf(
    int Ligne, string Article, string Indice, string RefImprime, string Designation, decimal QuantiteLancee,
    decimal QuantiteFabriquee, decimal QuantiteAffectee, bool Soldee, int Commande, string CleCommande,
    decimal QuantiteParPalette, bool GereEnStock)
{
    public decimal EnCours => Math.Max(0, QuantiteLancee - QuantiteFabriquee);
}

// Emplacement de stock (STO050, PHP emplacement/{code}), commun aux versions (lot T3 de PPG, remonté au socle au lot SA3) :
// code, libellé, dépôt, code mis en forme avec des points (STO005) ; Transit : emplacement de transit vers / depuis l'entrepôt
// Kimmel (STO050.ESOPT2 = O, PPG)
public sealed record EmplacementAtelier(string Code, string Libelle, int Depot, string Formate, bool Transit = false);
