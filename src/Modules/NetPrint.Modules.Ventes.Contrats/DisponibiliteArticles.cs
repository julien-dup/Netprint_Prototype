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
    // Archive : tous les OF de l'article, soldés compris (sinon : OF non soldés, avec du stock ou servant une commande ouverte)
    public bool Archive { get; set; }
    // Mouvements de stock des lots des OF (sorties, retours, ajustements) : lus seulement sur demande (A700F, par lot)
    public bool AvecMouvements { get; set; }

    public CriteresDisponibilite Copier() => (CriteresDisponibilite)MemberwiseClone();
}

// PeutModifier : droit de modification des commandes (PRT000P1 DOS500C) ; chaque ligne dit en plus si sa commande l'est
public sealed record ResultatDisponibilite(
    int CompteGeneral, int CompteClient, string NomClient, IReadOnlyList<DisponibiliteArticle> Articles, bool Tronque,
    bool PeutModifier);

public sealed record DisponibiliteArticle(
    string Article, string Indice, string Designation, string ReferenceImprimee, int Produit,
    string Classement, string LibelleClassement, string Approvisionneur, long StockAlerte, long SeuilReappro,
    TotauxDisponibilite Totaux,
    IReadOnlyList<OfDisponibilite> Ofs,
    // Lignes de commande ouvertes servies par aucun OF de l'article (« NA » du navigateur)
    IReadOnlyList<LigneDisponibilite> NonAffectees,
    // Stock magasin des lots qui ne sont pas des OF de l'article (achats, lots repris…)
    long StockHorsOf);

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
