using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Vue commerciale d'un client (FEN_SaisieClient, FEN_Encours, FEN_CA, FEN_ActComm) : encours, chiffre d'affaires sur
// trois ans, dernières commandes, BL et factures, actions commerciales. L'identité vient du tiers du Noyau (ITiers).
// Le périmètre représentant (B000F.ILIMIT) est appliqué ici, comme pour la fiche.
// =====================================================================
public interface IVueCommercialeClient
{
    // null si aucun encours n'a été calculé pour ce client (pas de ligne PRT055F)
    Task<EncoursClient?> LireEncoursAsync(int compteGeneral, int compteClient, CancellationToken ct = default);

    // Année choisie et les deux précédentes
    Task<ChiffreAffairesClient> LireChiffreAffairesAsync(int compteGeneral, int compteClient, int annee, CancellationToken ct = default);

    Task<HistoriqueClient> LireHistoriqueAsync(int compteGeneral, int compteClient, CancellationToken ct = default);

    Task<ResultatRecherche<ActionCommerciale>> LireActionsAsync(int compteGeneral, int compteClient, CancellationToken ct = default);

    // Actions commerciales d'un prospect (PRT052F.RPROSP)
    Task<ResultatRecherche<ActionCommerciale>> LireActionsProspectAsync(int prospect, CancellationToken ct = default);
}

// Encours (R9) : montants PRT055F recalculés par un traitement daté dans DOS850F ; découverts AA0003 en milliers d'euros
public sealed record EncoursClient(
    decimal Comptable, decimal Commercial, decimal Echu, int DecouvertSfac, int DecouvertMaison, bool AssureSfac, DateTime? CalculeLe)
{
    public decimal Total => Comptable + Commercial;

    // Découvert SFAC si le client est assuré (CGSFAC = 'O'), sinon découvert maison (A5 : le WinDev testait mal la condition)
    public decimal DecouvertRetenu => (AssureSfac ? DecouvertSfac : DecouvertMaison) * 1000m;

    public decimal Depassement => Total - DecouvertRetenu;
}

public sealed record CaMensuel(int Annee, int Mois, decimal Facture, decimal Commande);

// CA (R11) : facturé = factures − avoirs FAC070 ; commandé = commandes AB001 hors OF, valorisées à la date de commande
public sealed record ChiffreAffairesClient(int Annee, IReadOnlyList<CaMensuel> Mois)
{
    public IEnumerable<int> Annees => [Annee, Annee - 1, Annee - 2];

    public decimal Valeur(int annee, int mois, bool commande) =>
        Mois.Where(m => m.Annee == annee && m.Mois == mois).Sum(m => commande ? m.Commande : m.Facture);

    public decimal Total(int annee, bool commande) => Mois.Where(m => m.Annee == annee).Sum(m => commande ? m.Commande : m.Facture);

    // Douze valeurs du mois ou cumulées depuis janvier ; en cumul, l'année en cours s'arrête au mois en cours (INT_Cumul)
    public decimal?[] Serie(int annee, bool commande, bool cumul, DateOnly aujourdhui)
    {
        var serie = new decimal?[12];
        var somme = 0m;
        for (var m = 1; m <= 12; m++)
        {
            var v = Valeur(annee, m, commande);
            somme += v;
            serie[m - 1] = !cumul ? v : annee == aujourdhui.Year && m > aujourdhui.Month ? null : somme;
        }
        return serie;
    }
}

public sealed record CommandeClient(int Numero, string Cle, DateOnly? Date, decimal Montant, string ReferenceClient, bool Soldee);
public sealed record BlClient(int Numero, DateOnly? Date, string Ville);
public sealed record FactureClient(int Numero, DateOnly Date, bool Avoir, decimal Montant);

public sealed record HistoriqueClient(IReadOnlyList<CommandeClient> Commandes, IReadOnlyList<BlClient> Bl, IReadOnlyList<FactureClient> Factures)
{
    // Comme FEN_SaisieClient (ChargeHistorique) : les dix plus récents de chaque
    public const int Nombre = 10;
}

public sealed record ActionCommerciale(
    int Ligne, CodeTiers Representant, int Devis, int Version, bool APrendre, string Contact, string Telephone, string Portable,
    string Telecopie, DateOnly? Prevue, DateOnly? FaiteLe, CodeTiers Motif, string Designation);

internal sealed class VueCommercialeClientService(VueCommercialeClientDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur)
    : IVueCommercialeClient
{
    public async Task<EncoursClient?> LireEncoursAsync(int compteGeneral, int compteClient, CancellationToken ct = default) =>
        await donnees.LireEncoursAsync((await ControlerAsync(compteGeneral, compteClient, ct)).Societe, compteGeneral, compteClient, ct);

    public async Task<ChiffreAffairesClient> LireChiffreAffairesAsync(int compteGeneral, int compteClient, int annee, CancellationToken ct = default)
    {
        if (annee is < 1990 or > 2100) throw new RegleMetierException("L'année doit être comprise entre 1990 et 2100.");
        var (societe, _) = await ControlerAsync(compteGeneral, compteClient, ct);
        return new(annee, await donnees.LireChiffreAffairesAsync(societe, compteGeneral, compteClient, annee - 2, annee, ct));
    }

    public async Task<HistoriqueClient> LireHistoriqueAsync(int compteGeneral, int compteClient, CancellationToken ct = default)
    {
        var (societe, impose) = await ControlerAsync(compteGeneral, compteClient, ct);
        return await donnees.LireHistoriqueAsync(societe, compteGeneral, compteClient, impose, ct);
    }

    public async Task<ResultatRecherche<ActionCommerciale>> LireActionsAsync(int compteGeneral, int compteClient, CancellationToken ct = default) =>
        await donnees.LireActionsAsync((await ControlerAsync(compteGeneral, compteClient, ct)).Societe, CleTiers.Client(compteGeneral, compteClient), ct);

    public async Task<ResultatRecherche<ActionCommerciale>> LireActionsProspectAsync(int prospect, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var cle = CleTiers.DuProspect(prospect);
        if (!await tiers.EstAccessibleAsync(cle, ct)) throw new RegleMetierException("Ce prospect ne vous est pas accessible.");
        return await donnees.LireActionsAsync(u.Societe, cle, ct);
    }

    // Société de la session et représentant imposé ; un représentant limité ne voit que ses clients (sans représentant : aucun)
    private async Task<(int Societe, int? Impose)> ControlerAsync(int compteGeneral, int compteClient, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        // Sans représentant imposé, rien à contrôler (une seule lecture de B000F)
        var impose = await tiers.RepresentantImposeAsync(ct);
        if (impose is not null && !await tiers.EstAccessibleAsync(CleTiers.Client(compteGeneral, compteClient), ct))
            throw new RegleMetierException("Ce client ne vous est pas accessible.");
        return (u.Societe, impose);
    }
}
