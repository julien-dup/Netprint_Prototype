namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Conditionnement de StocksArticles (fonctions 7 et 8, lot SA5 ; PROD_COLISAGE, colis de getOpr)

// Unité d'un carton (PROD_ENTITE au statut 4, n° de carton) ; commande servie (ligne d'OPR de l'unité)
public sealed record UniteCarton(
    string Sscc, string Article, string Indice, string Designation, string RefImprime, int Depot, string Emplacement,
    decimal Quantite, int NumeroOf, string CleOf, int Commande, string CleCommande, string RefCommande, string Client);

// Carton d'un OPR (PROD_COLISAGE) : poids, clôturé, n° de BL (0 : pas encore livré), unités
public sealed record CartonStocks(int Numero, decimal Poids, bool Cloture, int NumeroBl, IReadOnlyList<UniteCarton> Unites)
{
    public bool SurBl => NumeroBl != 0;
}

// Cartons d'un OPR, avec son en-tête (client, livraison ; lignes non livrées) ; Livre : OPR010.OESTAT = 4
public sealed record ConditionnementOpr(OprStocks Opr, bool Livre, IReadOnlyList<CartonStocks> Cartons);

// Contenu d'un carton (fonction 8)
public sealed record ContenuCarton(OprStocks Opr, CartonStocks Carton);

// Demandes de la fonction 7 : un carton ; des unités à mettre dans un carton ou à en retirer ; la clôture avec le poids (kg)
public sealed record CartonOpr(int Opr, int Carton);

public sealed record UnitesCarton(int Opr, int Carton, IReadOnlyList<string> Sscc);

public sealed record ClotureCarton(int Opr, int Carton, decimal Poids);

// Code d'un carton (étiquette carton, Code 39) : n° d'OPR sur 6 chiffres puis n° de carton sur 4 (editeEtiquetteCarton)
public static class CodesCarton
{
    public static string Code(int opr, int carton) => $"{opr:000000}{carton:0000}";

    // Code scanné ou saisi : les 4 derniers chiffres sont le carton, le reste l'OPR (FEN_ContenuConditionnement1) ; null si
    // invalide
    public static (int Opr, int Carton)? Lire(string? code)
    {
        var c = (code ?? "").Trim();
        if (c.Length < 5 || !c.All(char.IsAsciiDigit)) return null;
        return int.TryParse(c[..^4], out var opr) && int.TryParse(c[^4..], out var carton) && opr > 0 && carton > 0
            ? (opr, carton)
            : null;
    }
}
