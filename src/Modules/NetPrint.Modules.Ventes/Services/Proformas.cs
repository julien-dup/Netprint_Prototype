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

    // Saisie d'une nouvelle proforma pour un client ou un prospect, avec ses valeurs par défaut (R5) ; null si le tiers n'existe
    // pas, est supprimé ou n'est pas accessible
    Task<SaisieProforma?> PreparerCreationAsync(CleTiers tiers, CancellationToken ct = default);

    // null si la proforma n'existe pas ou n'est pas accessible ; RegleMetierException si elle est passée en commande (R3)
    Task<SaisieProforma?> PreparerModificationAsync(int numero, CancellationToken ct = default);

    // Copie : nouvelle proforma pour le tiers choisi (par défaut celui de la proforma), conditions et adresse du tiers, lignes,
    // textes et pied de la proforma copiée
    Task<SaisieProforma?> PreparerCopieAsync(int numero, CleTiers? tiers, CancellationToken ct = default);

    // Ligne complétée après la saisie de l'article ou de la quantité : désignation, texte et unité de l'article (R6), prix de la
    // cascade de tarifs tant que le prix n'est pas saisi (R7)
    Task<LigneSaisieProforma> CompleterLigneAsync(SaisieProforma saisie, LigneSaisieProforma ligne, CancellationToken ct = default);

    // Taux de TVA du code ligne de vente à la date de la proforma (R9)
    Task<decimal> TauxTvaAsync(string codeLigneVente, DateOnly date, CancellationToken ct = default);

    // En une transaction ; renvoie le n° de la proforma. RegleMetierException : saisie incorrecte, proforma modifiée entre-temps
    // par un autre poste ou passée en commande
    Task<int> EnregistrerAsync(SaisieProforma saisie, CancellationToken ct = default);

    // RegleMetierException si la proforma est passée en commande ou n'existe plus
    Task SupprimerAsync(int numero, CancellationToken ct = default);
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

internal sealed class ProformasService(ProformasDb2 donnees, LignesCommandeDb2 tarifs, ITiers tiers, IUtilisateurCourant utilisateur) : IProformas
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

    public async Task<SaisieProforma?> PreparerCreationAsync(CleTiers cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await TiersAccessibleAsync(cle, ct)) return null;
        return await donnees.PreparerAsync(u.Societe, cle, ct);
    }

    public async Task<SaisieProforma?> PreparerModificationAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await ProformaAccessibleAsync(u.Societe, numero, ct)) return null;
        if (await donnees.LireSaisieAsync(u.Societe, numero, ct) is not var (saisie, commandee)) return null;
        if (commandee) throw new RegleMetierException($"La proforma {numero} est passée en commande : elle n'est plus modifiable.");
        return saisie;
    }

    public async Task<SaisieProforma?> PreparerCopieAsync(int numero, CleTiers? cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await ProformaAccessibleAsync(u.Societe, numero, ct)) return null;
        if (await donnees.LireModeleAsync(u.Societe, numero, ct) is not var (modele, _)) return null;
        var pour = cle ?? modele.Tiers;
        if (!await TiersAccessibleAsync(pour, ct) || await donnees.PreparerAsync(u.Societe, pour, ct) is not { } saisie) return null;
        saisie.Lignes.AddRange(modele.Lignes);
        saisie.Pied = modele.Pied;
        // Code ligne de vente du tiers, à défaut celui de la proforma copiée
        if (saisie.CodeLigneVente == "") saisie.CodeLigneVente = modele.CodeLigneVente;
        return saisie;
    }

    public async Task<LigneSaisieProforma> CompleterLigneAsync(SaisieProforma s, LigneSaisieProforma ligne, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var l = ligne.Copier();
        (l.Article, l.Indice) = (l.Article.Trim().ToUpperInvariant(), l.Indice.Trim().ToUpperInvariant());
        if (l.Article == "") return l;
        if (await donnees.ArticleAsync(u.Societe, l.Article, l.Indice, s.Langue, ct) is not { } a) return l;
        // Nouvel article : sa désignation, son texte et son unité remplacent ceux de l'article précédent ; le prix de l'article
        // précédent est effacé, puis recalculé
        if (l.ArticleComplete != l.CleArticle)
        {
            (l.Designation, l.Texte, l.Unite, l.ArticleComplete) = (a.Designation, a.Texte, a.Unite, l.CleArticle);
            (l.PrixSaisi, l.PrixUnitaire) = (false, l.Gratuite ? 0 : null);
        }
        if (l.PrixSaisi || l.Gratuite) return l;
        // R7 : prospect, prix de base de l'article ; client, cascade de la saisie de commande à la date de la proforma
        var date = s.Date ?? DateOnly.FromDateTime(DateTime.Today);
        MoteurPrixCommande.Resultat r;
        if (s.Tiers.EstProspect)
            r = a.PrixVente > 0 ? new(a.PrixVente, 0, null, "Prix de la fiche article") : MoteurPrixCommande.Resultat.Aucun;
        else if (await tarifs.DonneesTarifAsync(u.Societe, l.Article, l.Indice, s.Tiers.CompteGeneral, s.Tiers.CompteClient, 0, date, ct) is { } d)
            r = MoteurPrixCommande.Tarif(d, l.Quantite ?? 0, date, 0);
        else r = MoteurPrixCommande.Resultat.Aucun;
        if (r.Trouve)
        {
            l.PrixUnitaire = r.Prix;
            if (r.Unite is { } uv) l.Unite = uv;
        }
        l.SourcePrix = r.Source;
        return l;
    }

    public async Task<decimal> TauxTvaAsync(string codeLigneVente, DateOnly date, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return codeLigneVente.Trim() == "" ? 0 : await donnees.TauxTvaAsync(u.Societe, codeLigneVente.Trim().ToUpperInvariant(), date, ct);
    }

    public async Task<int> EnregistrerAsync(SaisieProforma s, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (s.Modification ? !await ProformaAccessibleAsync(u.Societe, s.Numero, ct) : !await TiersAccessibleAsync(s.Tiers, ct))
            throw new RegleMetierException(s.Modification ? "Cette proforma ne vous est pas accessible." : "Ce tiers ne vous est pas accessible.");
        ReglesProforma.Controler(s);
        // Articles déjà sur la proforma : un article clôturé depuis reste accepté
        var connus = new HashSet<string>();
        if (s.Modification && await donnees.LireModeleAsync(u.Societe, s.Numero, ct) is var (lue, _))
            connus.UnionWith(lue.Lignes.Select(l => l.CleArticle));
        if (await donnees.ControlerReferencesAsync(u.Societe, s, connus, ct) is { } erreur) throw new RegleMetierException(erreur);
        if (!s.Modification) return await donnees.CreerAsync(u.Societe, u.Profil, s, ct);
        switch (await donnees.ModifierAsync(u.Societe, s, ct))
        {
            case ProformasDb2.ResultatEcriture.PasseeEnCommande:
                throw new RegleMetierException($"La proforma {s.Numero} est passée en commande : elle n'est plus modifiable.");
            case ProformasDb2.ResultatEcriture.Modifiee:
                throw new RegleMetierException("La proforma a été modifiée (ou supprimée) par un autre poste depuis son ouverture : rouvrez-la pour voir ses valeurs actuelles.");
        }
        return s.Numero;
    }

    public async Task SupprimerAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if ((await donnees.LireTiersAsync(u.Societe, numero, ct)).Count == 0) throw new RegleMetierException($"La proforma {numero} n'existe plus.");
        if (!await ProformaAccessibleAsync(u.Societe, numero, ct)) throw new RegleMetierException("Cette proforma ne vous est pas accessible.");
        switch (await donnees.SupprimerAsync(u.Societe, numero, ct))
        {
            case null: throw new RegleMetierException($"La proforma {numero} n'existe plus.");
            case ProformasDb2.ResultatEcriture.PasseeEnCommande:
                throw new RegleMetierException($"La proforma {numero} est passée en commande : elle ne peut pas être supprimée.");
        }
    }

    private async Task<bool> TiersAccessibleAsync(CleTiers cle, CancellationToken ct) =>
        await tiers.RepresentantImposeAsync(ct) is null || await tiers.EstAccessibleAsync(cle, ct);

    private Task<bool> ProformaAccessibleAsync(int societe, int numero, CancellationToken ct) => AccessibleAsync(donnees, tiers, societe, numero, ct);

    // Proforma existante et, pour un représentant imposé, de l'un de ses clients ou de l'un de ses prospects (comme la liste)
    internal static async Task<bool> AccessibleAsync(ProformasDb2 donnees, ITiers tiers, int societe, int numero, CancellationToken ct)
    {
        var cles = await donnees.LireTiersAsync(societe, numero, ct);
        if (cles.Count == 0) return false;
        if (await tiers.RepresentantImposeAsync(ct) is null) return true;
        foreach (var cle in cles)
            if (await tiers.EstAccessibleAsync(cle, ct)) return true;
        return false;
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
