namespace NetPrint.Modules.Logistique.Contrats;

// =====================================================================
// Saisie d'un BL produit fini / négoce (cahier des charges lot 1 du 15/10, D:\docs\Netprint\BL-bons-de-livraison) :
// choix du dossier et des lignes de commande, saisie (en-tête, lignes, répartition par lot / emplacement), validation en
// une transaction. Création d'un BL, ajout d'un dossier à un BL existant, modification et suppression d'un élément.
// =====================================================================
public interface ISaisieBl
{
    // Contrôles du dossier (C1 à C6) et lignes restant à livrer : lignes de commande, ou lignes d'ordres de préparation traités
    // et non livrés (source « OPR », regroupées par ligne de commande) ; ajout à un BL existant (numeroBl) : contrôles C7 et
    // seulement les lignes qui vont au destinataire et au client facturé du BL
    Task<PreparationBl> PreparerAsync(int dossier, string cle, int numeroBl = 0, bool opr = false, CancellationToken ct = default);

    // Saisie initialisée à partir des lignes choisies (n° de lignes de commande ; même adresse, même client facturé) ; en ajout,
    // en-tête du BL. Source OPR : quantité (plafonnée au reste) et transporteur de l'OPR.
    Task<SaisieBl> OuvrirAsync(int dossier, string cle, IReadOnlyList<int> lignes, int numeroBl = 0, bool opr = false, CancellationToken ct = default);

    // Saisie d'un élément enregistré, pour le modifier (cahier des charges § 9)
    Task<SaisieBl> OuvrirElementAsync(int numeroBl, int element, CancellationToken ct = default);

    // Lots / emplacements disponibles pour un article, dans son type de stock (dépôt principal)
    Task<IReadOnlyList<PositionStock>> PositionsAsync(SaisieBl saisie, LigneSaisieBl ligne, CancellationToken ct = default);

    // Contrôles et calculs sans écriture : erreurs bloquantes, avertissements (colisage, poids et totaux recalculés)
    Task<ControleBl> ControlerAsync(SaisieBl saisie, CancellationToken ct = default);

    // Validation (création, ajout de dossier ou modification selon NumeroBl / Element) : n° de BL. Si le reste à livrer d'une
    // ligne a diminué depuis l'ouverture (autre BL validé) et que la quantité le dépasse : DepassementResteException, à confirmer
    // puis à relancer avec depassementAccepte.
    Task<int> ValiderAsync(SaisieBl saisie, bool depassementAccepte = false, CancellationToken ct = default);

    // Suppression d'un élément (le BL disparaît avec son dernier élément) : true si le BL entier a été supprimé
    Task<bool> SupprimerAsync(int numeroBl, int element, CancellationToken ct = default);

    // Codes lignes (FAC020) et unités (table UV) des éléments à facturer en plus, lus à la demande
    Task<ReferentielsEnPlus> ReferentielsEnPlusAsync(CancellationToken ct = default);

    // En-tête commun à tous les éléments du BL (EXP009, EXP012) : transport, destinataire, observations, mention, incoterm,
    // texte de pied, modifiés une fois pour tout le BL (ni lignes ni stock ; la date d'expédition, affichée, n'est pas écrite).
    // Contrôle seul ou enregistrement : erreurs bloquantes (rien n'est écrit s'il y en a)
    Task<SaisieEnteteBl> OuvrirEnteteAsync(int numeroBl, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ControlerEnteteAsync(SaisieEnteteBl entete, CancellationToken ct = default);
    Task<IReadOnlyList<string>> EnregistrerEnteteAsync(SaisieEnteteBl entete, CancellationToken ct = default);
}

// Zones de l'en-tête du BL (EXP009, EXP012) : saisies avec le premier dossier, puis communes à tous les éléments
public interface IEnteteBl
{
    DateOnly DateExpedition { get; set; }
    AdresseBl Adresse { get; set; }
    string TypeLivraison { get; set; }
    int Transporteur { get; set; }
    string TypePort { get; set; }
    int Bareme { get; set; }
    string Observation1 { get; set; }
    string Observation2 { get; set; }
    string Observation3 { get; set; }
    string Mention { get; set; }
    string Incoterm { get; set; }
    List<string> TextePied { get; set; }
}

// En-tête d'un BL existant, modifié seul
public sealed class SaisieEnteteBl : IEnteteBl
{
    public int NumeroBl { get; set; }
    public int NombreElements { get; set; }
    public DateOnly DateExpedition { get; set; }
    public AdresseBl Adresse { get; set; } = new(0, "", "", "", "", "", "", "", "");
    public string TypeLivraison { get; set; } = "";
    public int Transporteur { get; set; }
    public string TypePort { get; set; } = "F";
    public int Bareme { get; set; }
    public string Observation1 { get; set; } = "";
    public string Observation2 { get; set; } = "";
    public string Observation3 { get; set; } = "";
    public string Mention { get; set; } = "";
    public string Incoterm { get; set; } = "";
    public List<string> TextePied { get; set; } = [];
}

// Élément à facturer en plus de l'élément du BL (EXP011, fenêtre F10 d'EXP010) : prestation, frais, port ou texte, sans stock,
// facturé avec l'élément
public sealed class ElementEnPlus
{
    public string CodeLigne { get; set; } = "";
    public string Article { get; set; } = "";
    public string Indice { get; set; } = "";
    public int Quantite { get; set; }
    public string Designation { get; set; } = "";
    public string Unite { get; set; } = "";
    public decimal PrixUnitaire { get; set; }
    public decimal TauxCommission { get; set; }

    // Le code ligne seul (proposé à l'ajout) ne compte pas : une telle ligne est ignorée
    public bool Vide => string.IsNullOrWhiteSpace(Article) && string.IsNullOrWhiteSpace(Indice) && string.IsNullOrWhiteSpace(Designation)
        && string.IsNullOrWhiteSpace(Unite) && Quantite == 0 && PrixUnitaire == 0 && TauxCommission == 0;
}

// Code ligne de facturation (FAC020) : type V vente, P port taxable, E port exonéré, T texte, R remise
public sealed record CodeLigneFacture(string Code, string Type, string Libelle);
public sealed record UniteVente(string Code, string Libelle);
public sealed record ReferentielsEnPlus(IReadOnlyList<CodeLigneFacture> CodesLigne, IReadOnlyList<UniteVente> Unites);

public sealed record AdresseBl(
    int Numero, string FormeJuridique, string RaisonSociale, string Rue1, string Rue2, string CodePostal, string Ville,
    string Departement, string Pays)
{
    public string Libelle => string.Join(" · ", new[] { RaisonSociale, Rue1, $"{CodePostal} {Ville}".Trim() }.Where(x => x != ""));

    // Même destinataire (n° d'adresse, raison sociale, code postal, ville)
    public bool MemeDestinataire(AdresseBl a) =>
        Numero == a.Numero && RaisonSociale == a.RaisonSociale && CodePostal == a.CodePostal && Ville == a.Ville;
}

// AProposer : quantité proposée (reste à livrer, ou quantité de l'OPR) ; Transporteur : celui de l'OPR (0 sinon) ;
// DOffice : source OPR, article ni stocké ni imprimable coché d'office avec les autres lignes de ses OPR ; Oprs : tous les OPR
// traités non livrés de la ligne (Opr = le premier)
public sealed record LigneProposee(
    int NumeroLigne, string Article, string Indice, string Designation, int Commande, int Livre, int Reste, bool ADemande,
    AdresseBl Adresse, int CompteGeneralFacture, int CompteClientFacture, int? Opr, DateOnly? DateLivraison,
    int AProposer = 0, int Transporteur = 0, bool DOffice = false, IReadOnlyList<int>? Oprs = null);

public sealed record PreparationBl(
    int Dossier, string Cle, string TypeDossier, string Designation, int CompteGeneral, int CompteClient, string NomClient,
    string Enseigne, IReadOnlyList<LigneProposee> Lignes);

// Position de stock proposée : dépôt / lot / emplacement, disponible (stock − déjà pris par les autres lignes du BL)
public sealed record PositionStock(int Depot, string Lot, string Emplacement, DateOnly? DateLimite, DateOnly? DateEntree, int Stock);

public sealed class PriseLot
{
    public PriseLot Copie() => new() { Depot = Depot, Lot = Lot, Emplacement = Emplacement, Quantite = Quantite };

    public int Depot { get; set; }
    public string Lot { get; set; } = "";
    public string Emplacement { get; set; } = "";
    public int Quantite { get; set; }
}

public sealed class LigneSaisieBl
{
    public int NumeroLigneBl { get; set; }              // n° de ligne EXP015 enregistré (modification), sinon 0
    public int NumeroLigneCommande { get; set; }
    public string CodeLigne { get; set; } = "";
    public string Article { get; set; } = "";
    public string Indice { get; set; } = "";
    public string Designation { get; set; } = "";
    public string Designation2 { get; set; } = "";
    public string Designation3 { get; set; } = "";
    public bool Texte { get; set; }                     // ligne de texte (désignations seules)
    public int Quantite { get; set; }
    public int Reste { get; set; }                      // reste à livrer à l'ouverture
    public string TypeEmballage { get; set; } = "";
    public int EmballagePar { get; set; }
    public decimal PoidsUc { get; set; }
    public int Colis { get; set; }
    public int ColisIncomplet { get; set; }
    public int Mecompte { get; set; }
    public bool Solder { get; set; }
    public string Etat { get; set; } = "T";
    // Article (SPF010) : géré en stock, type de stock, quantités en UC, fractionnable
    public bool GereEnStock { get; set; }
    public string TypeStock { get; set; } = "";
    public bool QuantiteEnUc { get; set; }
    public bool Fractionnable { get; set; } = true;
    public List<PriseLot> Prises { get; set; } = [];
    public List<PriseLot> PrisesEnregistrees { get; set; } = [];   // modification : lots de la ligne avant la saisie

    public int Reparti => Prises.Sum(p => p.Quantite);
    public decimal Poids => EmballagePar > 0 ? Colis * PoidsUc + PoidsUc * Mecompte / EmballagePar : 0;
}

public sealed class SaisieBl : IEnteteBl
{
    public int NumeroBl { get; set; }       // 0 : nouveau BL
    public int Element { get; set; }        // 0 : nouvel élément (création ou ajout d'un dossier)
    public bool Modification => NumeroBl > 0 && Element > 0;
    public bool Ajout => NumeroBl > 0 && Element == 0;
    public int NombreElements { get; set; }   // modification : éléments du BL
    // Modification d'un élément d'un BL à plusieurs dossiers : l'en-tête, commun, n'est ni saisi ni réécrit avec l'élément
    // (« Modifier l'en-tête » sur la fiche du BL)
    public bool EnteteCommune => Modification && NombreElements > 1;
    public int Dossier { get; set; }
    public string Cle { get; set; } = "";
    public string TypeDossier { get; set; } = "";
    public string Enseigne { get; set; } = "";
    public int CompteGeneral { get; set; }
    public int CompteClient { get; set; }
    public string NomClient { get; set; } = "";
    public DateOnly DateExpedition { get; set; }
    public AdresseBl Adresse { get; set; } = new(0, "", "", "", "", "", "", "", "");
    public string TypeLivraison { get; set; } = "";
    public int Transporteur { get; set; }
    public string TypePort { get; set; } = "F";
    public int Bareme { get; set; }
    public int Representant { get; set; }
    public string ReferenceCommande { get; set; } = "";
    public DateOnly? DateCommande { get; set; }
    public bool Facturable { get; set; } = true;
    public bool FacturationAutomatique { get; set; }
    public int CompteGeneralFacture { get; set; }
    public int CompteClientFacture { get; set; }
    public string Observation1 { get; set; } = "";
    public string Observation2 { get; set; } = "";
    public string Observation3 { get; set; } = "";
    public string Mention { get; set; } = "";
    public string Incoterm { get; set; } = "";
    public int Palettes { get; set; }
    public List<LigneSaisieBl> Lignes { get; set; } = [];
    public List<string> TextePied { get; set; } = [];
    public List<ElementEnPlus> EnPlus { get; set; } = [];
    public string CodeVente { get; set; } = "";   // code ligne de vente du dossier (AB001.CCTYPV), proposé pour les éléments en plus
}

// Reste à livrer diminué entre l'ouverture et la validation : avertissement à confirmer (cahier des charges § 9.2)
public sealed class DepassementResteException(string message) : Exception(message);

// Port : coût du transport de l'élément (port franco calculé, AA0007.SOP09 = 2), null si non calculé
public sealed record ControleBl(IReadOnlyList<string> Erreurs, IReadOnlyList<string> Avertissements, int Poids, int Colis, decimal? Port = null)
{
    public bool Valide => Erreurs.Count == 0;
}
