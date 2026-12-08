using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Contrats;

// Droits des documents, des Produits, de la Disponibilité, des Proformas et des Clients (service unique de droits, IDroits du Noyau).
// Traduction vers l'ancien système (PRT000P1) :
//   - suppression d'un document (devis, client, prospect) = option Total (AOPT01) de PCDOCUMENT, sans autre condition : « ** »
//     interdit, pas de ligne = permis (le profil prime sur son groupe) ;
//   - Produits (programme MOD500) : modification (dont tarifs et réactivation) = AOPT03, clôture = AOPT04, chacune refusée aussi
//     quand le Total est à « ** » ; accès au module = aucun Total à « ** » sur MOD500. L'option Création (AOPT02) était lue et
//     jamais utilisée : elle n'est pas reprise ;
//   - accès à la Disponibilité (PCNAVIG), aux Proformas (PCPROFORMA) et aux Articles (PCCONSART) = aucun Total à « ** »
//     (modifier et clôturer un article : droits du Noyau, DroitsNoyau) ;
//   - accès aux Clients : aucun programme PRT000P1 (jamais refusé par ce système, comme avant).
public static class DroitsVentesCatalogue
{
    public const string SupprimerDocuments = "documents.supprimer";
    public const string AccederProduits = "produits.acceder";
    public const string ModifierProduits = "produits.modifier";
    public const string CloturerProduits = "produits.cloturer";
    public const string AccederDisponibilite = "disponibilite.acceder";
    public const string AccederProformas = "proformas.acceder";
    public const string AccederClients = "clients.acceder";
    public const string AccederArticles = "articles.acceder";

    private const string ProgrammeProduits = "MOD500";

    // Déclaré avec le module des Devis (VentesModule) : sert aux documents des devis et à ceux des clients et prospects
    public static readonly IReadOnlyList<Droit> Documents =
    [
        new(SupprimerDocuments, "Documents : supprimer", "Documents", new TraductionAncienne.Option("PCDOCUMENT", 1)),
    ];

    public static readonly IReadOnlyList<Droit> Produits =
    [
        new(AccederProduits, "Produits : accéder", "Produits", new TraductionAncienne.AucunTotal(ProgrammeProduits)),
        new(ModifierProduits, "Produits : modifier (dont tarifs, réactivation)", "Produits", new TraductionAncienne.OptionEtTotal(ProgrammeProduits, 3)),
        new(CloturerProduits, "Produits : clôturer", "Produits", new TraductionAncienne.OptionEtTotal(ProgrammeProduits, 4)),
    ];

    public static readonly IReadOnlyList<Droit> Disponibilite =
    [
        new(AccederDisponibilite, "Disponibilité : accéder", "Disponibilité", new TraductionAncienne.AucunTotal("PCNAVIG")),
    ];

    public static readonly IReadOnlyList<Droit> Proformas =
    [
        new(AccederProformas, "Proformas : accéder", "Proformas", new TraductionAncienne.AucunTotal("PCPROFORMA")),
    ];

    public static readonly IReadOnlyList<Droit> Clients =
    [
        new(AccederClients, "Clients : accéder", "Clients", new TraductionAncienne.ToujoursPermis()),
    ];

    public static readonly IReadOnlyList<Droit> Articles =
    [
        new(AccederArticles, "Articles : accéder", "Articles", new TraductionAncienne.AucunTotal("PCCONSART")),
    ];
}
