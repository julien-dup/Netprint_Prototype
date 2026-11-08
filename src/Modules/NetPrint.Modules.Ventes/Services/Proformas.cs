using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Proformas (projet WinDev Proforma : FEN_Proforma, Fen_SaisieProforma) : recherche et consultation d'une proforma PRO200
// (client ou prospect, R1), de ses lignes PRO200D et textes PRO200T, de son pied PRO201, avec les totaux (R8 à R10).
// ⚠ Distincte de la proforma 5250 PRO001 / PRO100. Périmètre représentant : un profil limité ne voit que les proformas
// de ses clients et prospects.
// =====================================================================
public interface IProformas
{
    // RegleMetierException : client et prospect ensemble (R1)
    Task<ResultatRecherche<ProformaResume>> RechercherAsync(CriteresProformas criteres, CancellationToken ct = default);

    // null si la proforma n'existe pas ou n'est pas accessible
    Task<FicheProforma?> LireAsync(int numero, CancellationToken ct = default);
}

public sealed class CriteresProformas
{
    public int? Numero { get; set; }
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public int? Prospect { get; set; }
    public DateOnly? Du { get; set; }
    public DateOnly? Au { get; set; }
    public string Article { get; set; } = "";
    public string ReferenceCommande { get; set; } = "";
    public bool MesProformas { get; set; }
    // Par défaut, les proformas déjà passées en commande sont aussi listées
    public bool SansPasseesEnCommande { get; set; }

    public CriteresProformas Copier() => (CriteresProformas)MemberwiseClone();
}

public sealed record ProformaResume(int Numero, DateOnly? Date, string Tiers, string Nom, string Ville, string ReferenceCommande, decimal MontantHt,
    string Profil, bool PasseeEnCommande);

// Tiers : le prospect s'il est renseigné, sinon le client ; Client : client renseigné aussi (prospect devenu client), pour l'accès
public sealed record FicheProforma(
    int Numero, CleTiers Tiers, string NomTiers, DateOnly? Date, string ReferenceCommande, DateOnly? DateCommande, CodeTiers ModeReglement,
    int DelaiReglement, int JourReglement, int Arrete, decimal Escompte, CodeTiers Transporteur, string TypePort, string ObservationIncoterm,
    string MentionReglement, IReadOnlyList<string> AdresseFacturation, string Pays, string Devise, decimal CoursDevise, string Profil,
    bool PasseeEnCommande, IReadOnlyList<LigneProforma> Lignes, IReadOnlyList<string> Pied, TotauxProforma Totaux);

public sealed record LigneProforma(int Numero, string CodeLigne, string Article, string Indice, string Designation, long Quantite,
    decimal PrixUnitaire, string Unite, decimal Montant, bool Gratuite, IReadOnlyList<string> Texte);

// TVA (R9) : taux du code TVA du code ligne de vente de la 1ʳᵉ ligne qui en a un (un seul taux par proforma). ÉCART (A10) :
// TVA arrondie au centime (au plus proche, comme la facturation) et net = HT + TVA affichés ; le WinDev arrondissait le net au
// centime supérieur sans arrondir la TVA, si bien que le total imprimé ne tombait pas juste
public sealed record TotauxProforma(decimal MontantHt, decimal TauxTva, decimal Tva, decimal NetAPayer)
{
    public static TotauxProforma Calculer(decimal montantHt, decimal tauxTva)
    {
        var tva = decimal.Round(montantHt * tauxTva / 100m, 2, MidpointRounding.AwayFromZero);
        return new(montantHt, tauxTva, tva, montantHt + tva);
    }
}

internal sealed class ProformasService(ProformasDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur) : IProformas
{
    public async Task<ResultatRecherche<ProformaResume>> RechercherAsync(CriteresProformas criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = criteres.Copier();
        (c.Article, c.ReferenceCommande) = (c.Article.Trim().ToUpperInvariant(), c.ReferenceCommande.Trim());
        Controler(c);
        var impose = await tiers.RepresentantImposeAsync(ct);
        if (impose == 0) return new([], false);
        return await donnees.RechercherAsync(u.Societe, c, u.Profil, impose, ct);
    }

    public async Task<FicheProforma?> LireAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        // Accès vérifié avant la lecture complète : comme la liste, la proforma de l'un de ses clients ou de l'un de ses prospects
        if (await tiers.RepresentantImposeAsync(ct) is not null)
        {
            var cles = await donnees.LireTiersAsync(u.Societe, numero, ct);
            var accessible = false;
            foreach (var cle in cles) accessible = accessible || await tiers.EstAccessibleAsync(cle, ct);
            if (!accessible) return null;
        }
        return await donnees.LireAsync(u.Societe, numero, ct);
    }

    // R1 : client ou prospect, jamais les deux ; période cohérente. Sans critère, toutes les proformas sont listées (peu nombreuses,
    // comme le WinDev) dans la limite du garde-fou.
    internal static void Controler(CriteresProformas c)
    {
        if (c.CompteClient is > 0 && c.Prospect is > 0) throw new RegleMetierException("Veuillez choisir un client ou un prospect.");
        if (c.CompteClient is > 0 && c.CompteGeneral is null or 0) throw new RegleMetierException("Le compte général du client doit être renseigné.");
        if (c.Du is { } du && c.Au is { } au && du > au) throw new RegleMetierException("La date de début doit précéder la date de fin.");
    }
}
