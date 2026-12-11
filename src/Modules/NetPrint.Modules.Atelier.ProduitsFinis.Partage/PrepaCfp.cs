namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Prépa de la version CFP (fonction 9, lot CF2 ; analyse docs/atelier/analyse-CF2.md), telle que la tablette la fait :
// FEN_PreBL1 (n° du pré-BL) → FEN_PreBL2 (ses lignes, en lecture), service CFPpreBL de rest_netprintGRA. API propre à la
// version (/api/atelier/produits-finis/cfp/…) : une session d'une autre version reçoit 403. Implémentations : serveur
// (Versions/Cfp/PrepaCfpService) et tablette (appel HTTP).
public interface IPrepaCfp
{
    // Pré-BL non livré et ses lignes (EXP510 / EXP516). Droit : prépa ou expédition. N° absent, pré-BL inconnu ou livré :
    // RefusAtelierException.
    Task<PreBlCfp> PreBlAsync(int numero, CancellationToken ct = default);
}

// Pré-BL : n°, date de départ, client (mot directeur), nombre de palettes prévues (EXP509.HNPALT), lignes
public sealed record PreBlCfp(int Numero, string DateDepart, string Client, int NombrePalettes, IReadOnlyList<LignePreBlCfp> Lignes);

// Ligne du pré-BL (EXP516) : élément (HNUM) et n° de ligne, article, lot (OF) et dépôt prévus, quantités attendue et préparée
// (unités de la ligne dans EXP517), palettes complètes et incomplète, quantité du colis incomplet, clôture (DCLOTU = O)
public sealed record LignePreBlCfp(
    int Element, int Ligne, string Article, string Indice, string Designation, string RefClient, string Lot, int Depot,
    decimal QuantiteAttendue, decimal QuantitePreparee, int PalettesCompletes, int PalettesIncompletes,
    decimal QuantiteColisIncomplet, bool Cloturee);
