namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Conditionnement de StocksArticles (fonctions 7 et 8, lot SA5 ; PROD_COLISAGE, colis de getOpr)

// Unité d'un carton (PROD_ENTITE au statut 4, n° de carton) ; commande servie (ligne d'OPR de l'unité). StocksArticles PETREL
// (lot PET2) : référence propre au client de l'OF (SPF022.ARREF) et unité de vente de l'article (SPF010.AUNITE), pour
// l'étiquette de contenu.
public sealed record UniteCarton(
    string Sscc, string Article, string Indice, string Designation, string RefImprime, int Depot, string Emplacement,
    decimal Quantite, int NumeroOf, string CleOf, int Commande, string CleCommande, string RefCommande, string Client)
{
    public string RefClient { get; init; } = "";
    public string UniteVente { get; init; } = "";
}

// Carton d'un OPR (PROD_COLISAGE) : poids, clôturé, n° de BL (0 : pas encore livré), unités. StocksArticles PETREL (lot PET2) :
// type de carton (matière MATIERE_CARTON, 0 = aucun ; désignation C000F.GNOM), palette (C000F.GTYPEMB = 2), hauteur de la
// palette (HAUTEUR_PALETTE).
public sealed record CartonStocks(int Numero, decimal Poids, bool Cloture, int NumeroBl, IReadOnlyList<UniteCarton> Unites)
{
    public bool SurBl => NumeroBl != 0;
    public int Matiere { get; init; }
    public string TypeCarton { get; init; } = "";
    public bool Palette { get; init; }
    public decimal HauteurPalette { get; init; }
}

// Cartons d'un OPR, avec son en-tête (client, livraison ; lignes non livrées) ; Livre : OPR010.OESTAT = 4. TypesCarton : la
// version choisit le type de chaque nouveau carton et propose le poids à la clôture (StocksArticles PETREL, lot PET2).
public sealed record ConditionnementOpr(OprStocks Opr, bool Livre, IReadOnlyList<CartonStocks> Cartons)
{
    public bool TypesCarton { get; init; }

    // La version clôture l'OPR depuis le conditionnement (StocksArticles PETREL, lot PET3)
    public bool ClotureOpr { get; init; }
}

// Clôture d'un OPR (StocksArticles PETREL, PETclotureOPR)
public sealed record ClotureOpr(int Opr);

// Type de carton (StocksArticles PETREL, PETgetMatieresCarton) : matière C000F de statut 3 « CAR » ; code 0 = « AUCUN »
public sealed record TypeCarton(int Code, string Designation, bool Palette);

// Nouveau carton : OPR et type de carton (0 = aucun ; seulement pour une version qui choisit le type)
public sealed record NouveauCarton(int Opr, int Matiere);

// Contenu d'un carton (fonction 8)
public sealed record ContenuCarton(OprStocks Opr, CartonStocks Carton);

// Demandes de la fonction 7 : un carton ; des unités à mettre dans un carton ou à en retirer ; la clôture avec le poids (kg)
public sealed record CartonOpr(int Opr, int Carton);

public sealed record UnitesCarton(int Opr, int Carton, IReadOnlyList<string> Sscc);

// Hauteur de la palette (StocksArticles PETREL) : exigée si le carton est une palette, 0 sinon
public sealed record ClotureCarton(int Opr, int Carton, decimal Poids, decimal HauteurPalette = 0);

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
