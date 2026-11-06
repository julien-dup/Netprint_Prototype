using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Devis chargé depuis DB2 pour le moteur (lot S1c) : le modèle Devis2017 hydraté, et les valeurs telles que
// DEV100 les a enregistrées (montants, poids, résultats et valeurs des lignes). Ces valeurs servent au
// « recalcul à blanc » du lot S2 : le moteur recalcule le devis et on compare au centime avec DEV100.
// =====================================================================
// PerteBobine : perte de fin de bobine du type de produit (AA0002.TPPERB), utilisée par le précalcul NCB.
// Livraisons : lignes D50001 (lots S3b-1), pour l'onglet Livraison et le recalcul du port.
// RouteurClient : AA0003.CNROUT du client (adresse « routeur » possible seulement s'il est renseigné).
public sealed record DevisCharge(Devis Devis, ValeursEnregistreesDevis Enregistre, IReadOnlyList<string> Anomalies, decimal PerteBobine = 0,
    IReadOnlyList<LivraisonDevis>? Livraisons = null, int RouteurClient = 0, AdressesClient? AdressesDuClient = null)
{
    // En-tête (lot S3b-2) : interlocuteurs du client ou du prospect, valeurs de sa fiche (copie)
    public IReadOnlyList<ContactClient> Contacts { get; init; } = [];
    public DefautsEnteteClient DefautsClient { get; init; } = DefautsEnteteClient.Vide;
    // Frais annexes D50005 (par devis et version), lot S3c-3
    public IReadOnlyList<LigneFrais> FraisAnnexes { get; init; } = [];
    // Lot S5d : coefficients prix de la version (D50009 ; null si absents) et coefficients de marge par poste (D50003)
    public CoefficientsPrix? CoefficientsPrix { get; init; }
    public IReadOnlyDictionary<string, decimal> MargesPostes { get; init; } = new Dictionary<string, decimal>();
    // Lot S5a : valeurs par défaut du type de produit (AA0002) et élément vierge (SPAVDF, n° 0, hors du devis) recopié par
    // « Ajouter un élément » ; null si le type de produit est introuvable
    public DefautsTypeProduit? DefautsTypeProduit { get; init; }
    public ElementDevis? ElementVierge { get; init; }

    public AdressesClient Adresses => AdressesDuClient ?? AdressesClient.Vide;
    public IReadOnlyList<LivraisonDevis> LignesLivraisonDevis => Livraisons ?? [];
    public IReadOnlyList<LivraisonPort> LignesLivraison => LignesLivraisonDevis.Select(l => l.Port()).ToList();
}

// Montants de D5000F calculés par DEV100
public sealed record ValeursEnregistreesDevis(
    decimal Pra,                    // DEPRA
    decimal FraisGeneraux,          // DEMFG
    decimal Commission,             // DEMCO
    decimal Escompte,               // DEMES
    decimal Ristourne,              // DEMRI
    decimal MajorationReglement,    // DEMCR
    decimal FraisFinanciers,        // DEMFF
    decimal FraisStockage,          // DEMFS
    decimal FraisAdministratifs,    // DEMFA
    decimal FraisManutention,       // DEMFMA
    decimal PrixRevient,            // DEPR
    decimal PvMini,                 // DEPVM
    decimal PvConseille,            // DEPVC
    decimal PvRemis,                // DEPVR
    decimal PoidsPapier,            // DEPOIP
    IReadOnlyList<ValeursEnregistreesElement> Elements,
    IReadOnlyList<ValeursEnregistreesLigne> Lignes,
    decimal Port = 0,               // Σ D50001.DEMTP1 : port des livraisons (V(29) de DEV100), lot S2c
    TauxPiedEnregistres? Taux = null);

// Taux du pied enregistrés par DEV100 dans D5000F (lot S2c), en %, sauf la manutention (€ / kg) et les frais
// administratifs et honoraires (€)
public sealed record TauxPiedEnregistres(
    decimal Commission,             // DETCO
    decimal FraisGeneraux,          // DETFG
    decimal Ristourne,              // DETRIS
    decimal MargeMini,              // DETMGM
    decimal MargeConseillee,        // DETMGC
    decimal MajorationReglement,    // DETMCR
    decimal Manutention,            // DETFMA
    decimal FraisAdministratifs,    // DETFAD
    decimal FraisStockage,          // DETFST
    decimal FraisFinanciers,        // DETFFI
    decimal Escompte,               // DETESC
    decimal TauxHonoraires,         // DETXHO
    decimal MontantHonoraires);     // DEMTHO

// Quantités papier d'un élément (D60001) calculées par DEV100
public sealed record ValeursEnregistreesElement(
    int Element,                    // RELMT
    decimal Tours,                  // DDNTR
    decimal ToursGacheFixe,         // DDNTRG
    decimal Metrage,                // DDNML
    decimal PoidsPapier,            // DDPDSP
    decimal PrixAchat,              // DDPA
    decimal ToursMillePlus = 0);    // DDNTRM (lot S2b)

// Une ligne de fabrication (D60002) telle que DEV100 l'a calculée
public sealed record ValeursEnregistreesLigne(
    int Element,                    // RELMT (31 prépresse, 32 façonnage)
    int Ligne,                      // DDLIG
    string Type,                    // DDTYPL : O, M, S
    string Reference,               // DDREF
    decimal Resultat,               // DDRSQT
    decimal ResultatMillePlus,      // DDRSMP
    decimal Valeur,                 // DDVALO
    decimal TauxMachine,            // DDPRMA
    decimal TauxMainOeuvre,         // DDPRMO
    decimal Base = 0,               // DDBASE (lot S2a : boîtes saisies ou calculées, pour localiser un écart)
    decimal Nombre = 0,             // DDNBR
    decimal Temps = 0,              // DDTPS
    decimal Cadence = 0,            // DDCADH
    decimal Quantite = 0,           // DDQTED
    decimal Diviseur = 0);          // DDDIV
