namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Service de la tablette « Produits finis », vu par les écrans. Implémentations :
//   - serveur (NetPrint.Modules.Atelier.ProduitsFinis) : règles et DB2 ;
//   - tablette (NetPrint.Modules.Atelier.ProduitsFinis.Client) : appels HTTP à l'API du module, qui délègue au serveur.
// Les règles ne sont jamais dans le client : le code WebAssembly est téléchargé dans le navigateur. Les droits AUTO_* sont
// contrôlés par le serveur à chaque appel (le PHP laissait ce contrôle au terminal).
public interface IAtelier
{
    // Opérateur, société, dépôt et droits de la session (bandeau et menu). Session absente ou expirée :
    // SessionAtelierExpireeException.
    Task<SessionAtelier> SessionAsync(CancellationToken ct = default);

    // Fiche d'une unité (GRAGetEntite) : l'unité, ou une palette groupée « G » et ses unités. Droit : consultation.
    // Unité absente : RefusAtelierException (« Unité inexistante »).
    Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default);

    // Contrôle d'unités scannées avant une opération (PPGcontroleSSCC) : existence, puis règles du type de contrôle.
    // Premier refus : RefusAtelierException avec le message et le SSCC en cause. Droit : celui de la fonction du type.
    Task<IReadOnlyList<UniteControlee>> ControlerAsync(ControleUnites controle, CancellationToken ct = default);

    // Déclaration de fabrication des unités scannées (GRAGenereSortieFab) : sortie de fabrication de l'OF, entrée en stock,
    // unités fabriquées (statut 1). Mêmes contrôles que le scan (type MES) ; un seul article d'un seul OF. Droit : déclaration
    // de fabrication. Refus (unité déjà fabriquée, OF verrouillé, paramètre manquant…) : RefusAtelierException.
    Task<DeclarationFaite> DeclarerFabricationAsync(DeclarationFabrication declaration, CancellationToken ct = default);

    // Consultation d'une référence (getEmplacementsArticle) : stock produits finis de l'article par lot (OF), dépôt et
    // emplacement, et ses unités. Droit : consultation. Rien en stock : RefusAtelierException.
    Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default);

    // Consultation d'un emplacement (getUnitesEmplacements) : unités en stock des emplacements commençant par la saisie.
    // Droit : consultation. Emplacement vide : RefusAtelierException.
    Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default);

    // Réédition de l'étiquette d'une unité (GRAediteEtiquetteSSCC, programme DOS158NAV de l'IBM i) ; rend le message à
    // afficher. Droit : consultation.
    Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default);

    // ---------- Lot T3 : rangement et transferts (analyse docs/atelier/analyse-T3.md) ----------

    // Emplacement de stock (STO050, PHP emplacement/{code}) : code, libellé, dépôt, code mis en forme (STO005). Inexistant :
    // RefusAtelierException.
    Task<EmplacementAtelier> EmplacementAsync(string code, CancellationToken ct = default);

    // Dépôts proposés à la tablette (B100F.DTABLET = O, PHP APDepots), gérés en détail (unités) ou en global
    Task<IReadOnlyList<DepotAtelier>> DepotsAsync(CancellationToken ct = default);

    // Articles à fabriquer d'un OF (PHP getofarticles), filtrés sur l'article / l'indice s'ils sont donnés
    Task<ArticlesOf> ArticlesOfAsync(string of, string article = "", string indice = "", CancellationToken ct = default);

    // Stockage (fonction 5, GRAStockageKimmel) : unités ou palettes groupées « G » (avec leurs unités) rangées dans
    // l'emplacement, mises en stock (statut 2). Droit : rangement.
    Task<OperationAtelier> StockerAsync(MouvementEmplacement mouvement, CancellationToken ct = default);

    // Rangement Kimmel (fonction 6, transfert complet d'un emplacement, genereTransfertEmplacement) : unités déplacées dans
    // l'emplacement de destination. Droit : rangement.
    Task<OperationAtelier> TransfererEmplacementAsync(MouvementEmplacement mouvement, CancellationToken ct = default);

    // Transfert de dépôt en détail (fonction 17, APGenereTransfertDepotDetail) : unités du dépôt d'origine (détail) vers le
    // dépôt de destination. Droit : transfert de dépôt.
    Task<OperationAtelier> TransfererDepotDetailAsync(TransfertDepotDetail transfert, CancellationToken ct = default);

    // Transfert de dépôt en global (fonction 17, APGenereTransfertDepotGlobal) : quantité d'un article d'OF du dépôt d'origine
    // (global) vers la destination ; palettes « P » créées si la destination est en détail. Droit : transfert de dépôt.
    Task<OperationAtelier> TransfererDepotGlobalAsync(TransfertDepotGlobal transfert, CancellationToken ct = default);

    // Entrée simple (fonction 18, APGenereEntreeSimple) : entrée en stock d'un article d'OF sans unité existante ; palettes
    // « P » créées si le dépôt est en détail. Droit : AUTO_DESTRUCTION (comme le terminal).
    Task<OperationAtelier> EntreeSimpleAsync(EntreeSimple entree, CancellationToken ct = default);

    // ---------- Lot T4 : Kimmel (analyse docs/atelier/analyse-T4.md) ----------

    // Emplacements de transit (STO050.ESOPT2 = O, PHP GRAEmplacementsTransit)
    Task<IReadOnlyList<EmplacementAtelier>> EmplacementsTransitAsync(CancellationToken ct = default);

    // Envoi (fonction 2, GRAGenereTransit) : unité ou palette « G » (avec ses unités) déplacée dans l'emplacement de transit,
    // statut inchangé. Droit : envoi.
    Task<OperationAtelier> EnvoyerKimmelAsync(MouvementEmplacement mouvement, CancellationToken ct = default);

    // Réception (fonction 4, GRAGenereReceptionKimmel) : unités en transit (et unités des palettes « G ») passées au dépôt de
    // réception payé ou non payé selon le dépôt Kimmel (B100F.DFACTUR), mises en stock. Droit : réception.
    Task<OperationAtelier> RecevoirKimmelAsync(ReceptionKimmel reception, CancellationToken ct = default);

    // ---------- Lot T5 : palettes (analyse docs/atelier/analyse-T5.md). Droit : AUTO_GROUPEREF ----------

    // Fusion (fonction 7, GRARegroupementPalette) : unités d'un même article et lot, au même dépôt, remplacées par une palette
    // « P » de leur quantité totale (les unités passent en statut 6, quantité 0)
    Task<OperationAtelier> FusionnerPalettesAsync(FusionPalettes fusion, CancellationToken ct = default);

    // Création d'une palette groupée « G » (GRACreerPaletteGroupee), vide, étiquette imprimée
    Task<OperationAtelier> CreerPaletteGroupeeAsync(CancellationToken ct = default);

    // Ajout d'une unité à une palette groupée (GRAAjoutePalette) / retrait (GRARetirePalette)
    Task<OperationAtelier> GrouperAsync(Groupage groupage, CancellationToken ct = default);
    Task<OperationAtelier> DegrouperAsync(Groupage groupage, CancellationToken ct = default);

    // Prélèvement d'une quantité d'une unité sur une nouvelle palette « P » : en picking sur une palette groupée
    // (GRAAjoutePalettePicking) si PaletteGroupee est donnée, sinon reconditionnement (GRAReconditionnePalette, conditionnement
    // final) ; la quantité est retirée de l'unité d'origine
    Task<OperationAtelier> PreleverAsync(Prelevement prelevement, CancellationToken ct = default);

    // ---------- Lot T6 : expédition (analyse docs/atelier/analyse-T6.md) ----------

    // Pré-BL et ses palettes prévues (PPGpreBL : tous dépôts). Droit : prépa ou expédition. Inconnu ou livré : RefusAtelierException.
    Task<PreBl> PreBlAsync(int numero, CancellationToken ct = default);

    // Prépa (fonction 9) : pointage d'une palette (ou d'une palette groupée « G ») prévue au pré-BL (preBLPointePalette), et
    // son annulation (preBLDepointePalette). Droit : prépa.
    Task<OperationAtelier> PointerPreBlAsync(PointagePreBl pointage, CancellationToken ct = default);
    Task<OperationAtelier> DepointerPreBlAsync(PointagePreBl pointage, CancellationToken ct = default);

    // Picking prépa (fonction 10, PPGpreBLPalettePicking) : palette « P » de la quantité prévue prélevée sur l'unité prévue en
    // picking, pointée sur le pré-BL à sa place. Droit : prépa.
    Task<OperationAtelier> PickingPreBlAsync(PickingPreBl picking, CancellationToken ct = default);

    // Chargement expédition (fonction 11, preBLExpediePalette) : palettes pointées chargées (statut 4). Droit : expédition.
    Task<OperationAtelier> ChargerPreBlAsync(ChargementPreBl chargement, CancellationToken ct = default);

    // Fiche d'expédition du pré-BL envoyée à l'impression (editeFicheExpedition, DOS156NAV). Droit : prépa ou expédition.
    Task<string> EditerFicheExpeditionAsync(FicheExpedition fiche, CancellationToken ct = default);
}

// Utilisateur = login USERS_TAB ; Depot = dépôt de réception du paramétrage de la société (comme le terminal)
public sealed record SessionAtelier(
    string Utilisateur, string Nom, int Societe, string NomSociete, int Depot, string NomDepot, IReadOnlyList<string> Droits);

// Types de contrôle (typeControle de PPGcontroleSSCC, GRAPPG) ; chaque lot ajoute les siens
public static class TypesControle
{
    public const string DeclarationFab = "MES";
    public const string Stockage = "RAK";               // rangement (fonction 5) : emplacement de destination
    public const string TransfertDepot = "TRD";         // transfert de dépôt en détail : dépôts d'origine et de destination
    public const string EnvoiKimmel = "ENK";            // envoi vers Kimmel : emplacement de transit de destination
    public const string ReceptionKimmel = "REK";        // réception de Kimmel : unités en transit, palettes « G » avec leurs unités
    public const string Fusion = "REG";                 // fusion (regroupement) de palettes
    public const string AjoutGroupage = "APG";          // ajout d'une unité sur une palette groupée
    public const string PickingGroupage = "APGP";       // prélèvement en picking sur une palette groupée
    public const string Reconditionnement = "REP";      // reconditionnement d'une palette
}

// Unités scannées et contexte du contrôle : emplacement de destination (RAK), dépôts d'origine et de destination (TRD)
public sealed record ControleUnites(
    IReadOnlyList<string> Sscc, string Type, string Emplacement = "", int DepotOrigine = 0, int DepotDestination = 0);

// Transit : emplacement de transit vers / depuis l'entrepôt Kimmel (STO050.ESOPT2 = O)
public sealed record EmplacementAtelier(string Code, string Libelle, int Depot, string Formate, bool Transit = false);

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

public sealed record ReceptionKimmel(IReadOnlyList<string> Sscc);

public sealed record FusionPalettes(IReadOnlyList<string> Sscc);

// Pré-BL : n°, date de départ, client, nombre de palettes prévues, palettes (EXP517 et leur unité)
public sealed record PreBl(int Numero, string DateDepart, string Client, int NombrePalettes, IReadOnlyList<PalettePreBl> Palettes)
{
    public int Pointees => Palettes.Where(p => p.Pointee).Select(p => p.Sscc).Distinct().Count();
}

// Palette prévue : Statut = statut PROD_ENTITE (3 : pointée « OK », 4 : « Chargé ») ; Picking : à prélever (DPPICK = O) ;
// Element / Ligne517 : clé de la ligne EXP517
public sealed record PalettePreBl(
    string Sscc, string PaletteGroupee, string Article, string Indice, string RefImprime, int Depot, string Emplacement,
    decimal Quantite, bool Picking, string Statut, int Element, int Ligne517, int NumeroOf, string CleOf, string Commande,
    int LigneCommande)
{
    public bool Pointee => Statut == "3";
    public bool Chargee => Statut == "4";
    public string LibelleStatut => Statut switch { "3" => "OK", "4" => "Chargé", _ => "" };
}

public sealed record PointagePreBl(int PreBl, string Palette);

public sealed record PickingPreBl(int PreBl, string Sscc, decimal Quantite, int Element, int Ligne517);

public sealed record ChargementPreBl(int PreBl, IReadOnlyList<string> Sscc);

public sealed record FicheExpedition(int PreBl, int Depot);

public sealed record Groupage(string PaletteGroupee, string Sscc);

public sealed record Prelevement(string Sscc, decimal Quantite, string PaletteGroupee = "");

// Unités (SSCC ou palettes groupées « G ») à ranger dans un emplacement
public sealed record MouvementEmplacement(IReadOnlyList<string> Sscc, string Emplacement);

public sealed record TransfertDepotDetail(IReadOnlyList<string> Sscc, int DepotOrigine, int DepotDestination);

// Nombre de palettes d'une même quantité (une ligne de la saisie, 10 au plus)
public sealed record PalettesSaisies(int Nombre, decimal Quantite);

// OF = n° + clé (« 12345A ») ; Ligne = ligne AB0020 de l'article
public sealed record TransfertDepotGlobal(
    string Of, int Ligne, int DepotOrigine, int DepotDestination, decimal Quantite, IReadOnlyList<PalettesSaisies> Palettes);

public sealed record EntreeSimple(
    string Of, string Article, string Indice, int Depot, string Emplacement, decimal Quantite, IReadOnlyList<PalettesSaisies> Palettes);

// Compte rendu d'une opération : message, palettes « P » créées (« Lots attribués »), avertissements (suites non faites)
public sealed record OperationAtelier(string Message, IReadOnlyList<string> PalettesCreees, IReadOnlyList<string> Avertissements);

// Unité renvoyée par le contrôle (entites[] de PPGcontroleSSCC)
public sealed record UniteControlee(
    string Sscc, string Article, string Indice, string Designation, string RefImprime, int Depot, string Emplacement,
    decimal Quantite, int NumeroOf, string CleOf, string Client);

// Déclaration demandée : unités scannées et « À solder » (l'article de l'OF est soldé)
public sealed record DeclarationFabrication(IReadOnlyList<string> Sscc, bool ASolder);

// Déclaration enregistrée : OF et article, nombre d'unités, quantité (somme des unités), n° de sortie DOS010, article soldé,
// avertissements (suites non faites après la validation : recalcul du stock)
public sealed record DeclarationFaite(
    int NumeroOf, string CleOf, string Article, string Indice, int NombreUnites, decimal Quantite, int NumeroSortie, bool Soldee,
    IReadOnlyList<string> Avertissements);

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

// Unités d'un ou plusieurs emplacements (saisie = début du code) ; Limite : liste coupée (saisie trop courte)
public sealed record ContenuEmplacement(string Emplacement, IReadOnlyList<UniteAtelier> Unites, bool Limite);

public sealed record ReeditionEtiquette(string Sscc);

public sealed record FicheUnite(bool PaletteGroupee, string DateGroupage, IReadOnlyList<UniteAtelier> Unites);

// Unité (PROD_ENTITE) et ce qui l'entoure : article (SPF010), OF et client (AB001, AA0003), dépôt (B100F), colis
// (PROD_COLISAGE), BL (EXP009), OPR (OPR015). Champs de GRAGetEntite, dates déjà mises en forme.
public sealed record UniteAtelier(
    string Sscc, string Statut, string RefImprime, string Designation, string Article, string Indice, string Client,
    int NumeroOf, string CleOf, string DesignationDossier1, string DesignationDossier2, decimal Quantite, string DateFabrication,
    int Depot, string NomDepot, string Emplacement, string OperateurFabrication, string OperateurMiseEnStock,
    string OperateurPrepa, int NumeroColisage, string OperateurColisage, int NumeroOpr, int NumeroCommande,
    string CleCommande, int NumeroBl, string DateBl, string BlRetour, string PaletteGroupee, string DateEntreeStockLog,
    string DateSortieStockLog, string SsccRetour, string ConditionnementFinal, string SsccOrigine)
{
    public bool EstPaletteGroupee => Sscc.StartsWith('G');

    // Libellés des statuts PROD_ENTITE (controleStatutsSSCC du PHP)
    public string LibelleStatut => Statut switch
    {
        "0" => "déclarée",
        "1" => "fabriquée",
        "2" => "en stock",
        "3" => "en prépa",
        "4" => "conditionnée",
        "5" => "expédiée",
        "6" => "sortie ou détruite",
        "7" => "retournée",
        _ => $"statut {Statut}",
    };
}

// Réponses de l'API traduites pour les écrans de la tablette
public sealed class SessionAtelierExpireeException() : Exception("Session expirée : reconnectez-vous.");

public sealed class AccesAtelierRefuseException(string message) : Exception(message);

// Refus métier (unité absente, statut interdit…) ; Sscc = unité en cause, pour remettre le curseur dessus
public sealed class RefusAtelierException(string message, string sscc = "") : Exception(message)
{
    public string Sscc { get; } = sscc;
}
