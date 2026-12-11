namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Expédition de la version CFP, telle que la tablette la fait (ProduitsFinisCFP, services CFP* de rest_netprintGRA ; analyses
// docs/atelier/analyse-CF2.md, analyse-CF3.md). API propre à la version (/api/atelier/produits-finis/cfp/…) : une session
// d'une autre version reçoit 403. Implémentations : serveur (Versions/Cfp/ExpeditionCfpService) et tablette (appel HTTP).
public interface IExpeditionCfp
{
    // ---------- Lot CF2 : Prépa (fonction 9, FEN_PreBL1 → FEN_PreBL2, CFPpreBL) ----------

    // Pré-BL non livré et ses lignes (EXP510 / EXP516). Droit : prépa ou expédition. N° absent, pré-BL inconnu ou livré :
    // RefusAtelierException.
    Task<PreBlCfp> PreBlAsync(int numero, CancellationToken ct = default);

    // ---------- Lot CF3 : Picking prépa (fonction 10, FEN_PrepaPicking1 → 2 → 3) ----------

    // Palette d'expédition « n° pré-BL-n° palette » (CFPpreBLPalettesExpe) : lignes non clôturées du pré-BL de ce n° de palette
    // (EXP516.DNPALM), avec la quantité à préparer en picking et celle déjà pickée. Droit : prépa. Saisie mal formée, début
    // différent du pré-BL, palette absente ou lignes clôturées : RefusAtelierException.
    Task<PaletteExpeditionCfp> PaletteExpeditionAsync(int preBl, string palette, CancellationToken ct = default);

    // Contrôle de l'unité scannée pour une ligne (CFPcontroleSSCC, type PREPI) : unité « P » existante, non épuisée, en stock,
    // de l'article, indice, dépôt et lot de la ligne, ligne en palette incomplète. Rend la fiche de l'unité. Droit : prépa.
    Task<UniteAtelier> ControlerPickingAsync(ControlePickingCfp controle, CancellationToken ct = default);

    // Picking (CFPpreBLPalettePicking) : palette « P » de la quantité saisie prélevée sur l'unité, pointée sur la palette
    // d'expédition (statut 3, emplacement du pré-BL), ajoutée à la ligne du pré-BL. Droit : prépa.
    Task<OperationAtelier> PickerAsync(PickingCfp picking, CancellationToken ct = default);
}

// Pré-BL : n°, date de départ, client (mot directeur), nombre de palettes prévues (EXP509.HNPALT), lignes
public sealed record PreBlCfp(int Numero, string DateDepart, string Client, int NombrePalettes, IReadOnlyList<LignePreBlCfp> Lignes);

// Ligne du pré-BL (EXP516) : élément (HNUM) et n° de ligne, article, lot (OF) et dépôt prévus, quantités attendue et préparée
// (unités de la ligne dans EXP517), palettes complètes et incomplète, quantité du colis incomplet, clôture (DCLOTU = O)
public sealed record LignePreBlCfp(
    int Element, int Ligne, string Article, string Indice, string Designation, string RefClient, string Lot, int Depot,
    decimal QuantiteAttendue, decimal QuantitePreparee, int PalettesCompletes, int PalettesIncompletes,
    decimal QuantiteColisIncomplet, bool Cloturee);

// Palette d'expédition : pré-BL, n° de palette (EXP516.DNPALM), lignes à préparer
public sealed record PaletteExpeditionCfp(int PreBl, int Numero, IReadOnlyList<LignePickingCfp> Lignes)
{
    public string Code => $"{PreBl}-{Numero}";
}

// Ligne de la palette d'expédition : quantité à préparer en picking (quantité de la ligne hors palettes complètes) et quantité
// déjà pickée (unités de la ligne hors palettes complètes)
public sealed record LignePickingCfp(
    int Element, int Ligne, string Article, string Indice, string Designation, string RefClient, string Lot, int Depot,
    string Commande, decimal QuantitePicking, decimal QuantitePickee)
{
    public decimal Reste => QuantitePicking - QuantitePickee;
}

public sealed record ControlePickingCfp(int PreBl, int Palette, int Element, int Ligne, string Sscc);

public sealed record PickingCfp(int PreBl, int Palette, int Element, int Ligne, string Sscc, decimal Quantite);
