namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Disponibilité article (ex-navigateur logistique, présentation « commande ouverte » : P_NAV1C + FEN_NavigateurLogistique).
// Pour un client (et un article, une référence imprimée, un produit, un OF, une commande…), article par article :
// OF en cours, stock du lot de chaque OF, lignes de commande et appels qu'il sert, lignes non affectées à un OF,
// totaux (en cours, reste à livrer, stock, disponible / besoin, surplus, qualité, avance).
// =====================================================================
public interface IDisponibiliteArticles
{
    // RegleMetierException : critères incohérents (mêmes messages que le navigateur), client inconnu ou hors périmètre
    Task<ResultatDisponibilite> RechercherAsync(CriteresDisponibilite criteres, CancellationToken ct = default);

    // Listes des critères secondaires : codes statistiques 1 à 3 de la société (AA00081 A1, A2, A3) et approvisionneurs des
    // articles du client (FEN_RecApprovisionneur ; vide sans client)
    Task<ListesDisponibilite> LireListesAsync(int? compteGeneral, int? compteClient, CancellationToken ct = default);

    // Analyses du navigateur sur les articles chargés (AppelNonCouvert, StockAlerte, AnalyseReappro) : seuls les articles
    // concernés restent. RegleMetierException si la date d'arrêté manque pour les appels non couverts.
    // avecSurplus (option StockSurplus du navigateur) : le stock des dépôts surplus compte comme disponible.
    IReadOnlyList<DisponibiliteArticle> Analyser(IReadOnlyList<DisponibiliteArticle> articles, AnalyseDisponibilite analyse,
        DateOnly? dateArrete, bool avecSurplus);
}

public enum AnalyseDisponibilite { Aucune, AppelsNonCouverts, StockAlerte, Reappro }

public sealed class CriteresDisponibilite
{
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Article { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    public string Onglet { get; set; } = "";
    public int? Produit { get; set; }
    public int? Of { get; set; }
    public int? Commande { get; set; }
    public string NumeroAppel { get; set; } = "";
    public string ReferenceCommande { get; set; } = "";
    // Critères secondaires : codes statistiques de l'article (ASTA1 à 3), approvisionneur (AINIAP), fabricant de l'article
    // ou de son produit (AINIT, MOD010.MINIT)
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";
    public string Approvisionneur { get; set; } = "";
    public string Fabricant { get; set; } = "";
    // Archive : tous les OF de l'article, soldés compris (sinon : OF non soldés, avec du stock ou servant une commande ouverte)
    public bool Archive { get; set; }
    // Mouvements de stock des lots des OF (sorties, retours, ajustements) : lus seulement sur demande (A700F, par lot)
    public bool AvecMouvements { get; set; }
    // Présentation : celle du client par défaut (AA0003.CDTCDE = 1 : commande ferme), modifiable à l'écran
    public PresentationDisponibilite Presentation { get; set; }

    public CriteresDisponibilite Copier() => (CriteresDisponibilite)MemberwiseClone();
}

public sealed record ListesDisponibilite(
    IReadOnlyList<CodeLibelle> CodesStat1, IReadOnlyList<CodeLibelle> CodesStat2, IReadOnlyList<CodeLibelle> CodesStat3,
    IReadOnlyList<string> Approvisionneurs);

public enum PresentationDisponibilite { SelonClient, CommandeOuverte, CommandeFerme }

// PeutModifier : droit de modification des commandes (« commandes.modifier ») ; chaque ligne dit en plus si sa commande l'est.
// CommandeFerme : présentation retenue (par commande puis par OF) ; sinon commande ouverte (par OF)
public sealed record ResultatDisponibilite(
    int CompteGeneral, int CompteClient, string NomClient, IReadOnlyList<DisponibiliteArticle> Articles, bool Tronque,
    bool PeutModifier, bool CommandeFerme = false);

public sealed record DisponibiliteArticle(
    string Article, string Indice, string Designation, string ReferenceImprimee, int Produit,
    string Classement, string LibelleClassement, string Approvisionneur, long StockAlerte, long SeuilReappro,
    TotauxDisponibilite Totaux,
    IReadOnlyList<OfDisponibilite> Ofs,
    // Lignes de commande ouvertes servies par aucun OF de l'article (« NA » du navigateur)
    IReadOnlyList<LigneDisponibilite> NonAffectees,
    // Stock magasin des lots qui ne sont pas des OF de l'article (achats, lots repris…)
    long StockHorsOf)
{
    // Présentation commande ferme : commandes de l'article et récapitulatif de ses OF (vides en commande ouverte)
    public IReadOnlyList<CommandeFerme> Commandes { get; init; } = [];
    public IReadOnlyList<RecapitulatifOf> RecapitulatifOfs { get; init; } = [];
}

// Commande ferme (CommandeFermeNew) : ses OF, puis ses lignes ; le stock des lots du dépôt principal est consommé par les
// commandes dans l'ordre (une deuxième commande sur le même lot voit ce qu'il en reste)
// QuantiteCommandee : quantité des lignes ouvertes de la commande pour l'article
public sealed record CommandeFerme(
    CleCommande Commande, string ReferenceCommandeClient, long QuantiteCommandee,
    IReadOnlyList<OfCommandeFerme> Ofs, IReadOnlyList<LigneDisponibilite> Lignes);

// OF (lot) d'une commande ferme ; Numero = 0 : lignes servies par aucun OF (« NA »).
// Fabrique et Livre : entrées en stock (MS) et livraisons (EX − RE) du lot pour cette commande ; Stock : stock du lot au
// dépôt principal qui reste pour cette commande
public sealed record OfCommandeFerme(
    int Numero, string Cle, DateOnly? MiseADisposition, bool LotBloque,
    long QuantiteLancee, long EnCours, long Fabrique, long Livre, long Stock, IReadOnlyList<MarqueOf> Marques, EtatBag? Bag)
{
    public string Libelle => Numero == 0 ? "Sans OF" : $"{Numero:00000}/{Cle}";
}

// Récapitulatif d'un OF (TotauxOFNew) : toutes commandes confondues
public sealed record RecapitulatifOf(
    int Numero, string Cle, DateOnly? MiseADisposition, bool LotBloque, long QuantiteLancee, long Fabrique, long Ajustements,
    long Livre, long EnCours, long Stock, long Surplus, long Qualite, long Avance, int NombreCommandes, EtatBag? Bag,
    IReadOnlyList<MouvementLot> Mouvements)
{
    public string Libelle => $"{Numero:00000}/{Cle}";
}

// Disponible = stock et en-cours des OF dont le lot n'est pas bloqué (+ stock hors OF) − reste à livrer ; négatif = besoin
public sealed record TotauxDisponibilite(
    long EnCours, long ResteALivrer, long Stock, long Disponible, long Surplus, long Qualite, long Avance);

public sealed record OfDisponibilite(
    int Numero, string Cle, DateOnly? MiseADisposition, bool Solde, bool LotBloque,
    long QuantiteLancee, long QuantiteFabriquee, long EnCours, long Stock,
    // Stock (0 si lot bloqué) + en-cours (si lot non bloqué) − reste à livrer des appels de l'OF ; négatif = besoin
    long Disponible,
    IReadOnlyList<LigneDisponibilite> Lignes,
    // Dernières marques papier (SUP), impression (IMP), façonnage (FAC) du dossier (DIR100), dernier cycle du BAG (AB009)
    IReadOnlyList<MarqueOf> Marques,
    EtatBag? Bag,
    // Vide si les mouvements n'ont pas été demandés
    IReadOnlyList<MouvementLot> Mouvements)
{
    public string Libelle => $"{Numero:00000}/{Cle}";
}

// Marque d'avancement d'un OF, mise en forme comme la colonne du navigateur (Proc_Marqueurs) : Ton = vert, rouge ou violet
public sealed record MarqueOf(string Atelier, string Texte, string Bulle, string Ton);

// Mouvement de stock du lot d'un OF (dépôts magasin) : quantité signée (sortie négative)
public sealed record MouvementLot(
    DateOnly? Date, string Code, string Libelle, long Quantite, int Bl, string NumeroAppel, int Facture, CleCommande? Commande);

public sealed record LigneDisponibilite(
    // EstAppel : ligne rattachée à une ligne d'origine « à la demande » (modifiable et supprimable depuis l'écran)
    // CommandeModifiable : commande ni soldée ni sous-traitée (CCTAGS, CCOP11)
    CleCommande Commande, string ReferenceCommandeClient, int NumeroLigne, bool ALaDemande, bool EstAppel, bool Soldee,
    bool CommandeModifiable,
    string NumeroAppel, DateOnly? DateAppel, DateOnly? DateLivraison, DateOnly? DateConfirmee,
    long Quantite, long Livree, long Reste, long MaxiLivrable, int Opr,
    decimal Prix, string Unite, bool Gratuite, bool PrixADefinir,
    // DateLivraison = date saisie ; DateConfirmee seulement si elle en diffère.
    // Appels : stock restant après cette livraison, par date de livraison effective (sans OF : disponible restant) ;
    // null pour une ligne « à la demande »
    long? StockApres,
    // Commentaire « navigateur » (EVE100, EVNAVI = O) le plus récent de la ligne ou de sa commande
    string Commentaire = "");
