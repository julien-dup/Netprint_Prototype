using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Éditions du tableau de bord EDI (lot 8, FEN_AFabriquer et FEN_CommandesFermes, fiche §2.8) : listes regroupées par n° produit
// (SPF010.AMODEL) avec un total, pour l'assistante et une période de réception ; l'export Excel est celui de toute grille (clic
// droit), à la place du tableur WinDev enregistré en .xlsx.
// - À fabriquer : appels (contrat renseigné) dont aucune ligne rattachée (toutes versions de la commande / poste) n'est
//   soldée, à fabriquer (EDAFAB = 'O') et non couverts, validés ou confirmés, ou en « nouvelle référence » ; quantité à
//   fabriquer = demandée − répondue.
// - Commandes fermes : lignes sans contrat en attente ou en anomalie, hors messages de suppression (David, 25/11) ; quantité =
//   demandée.
// Écarts avec le WinDev :
//   - les deux modes du WinDev (« Utilisation Analyse » par poste : NC / CM / VM ou NR ; sinon VA / VM / CO / CM) sont réunis,
//     la réponse aux appels et le rattachement coexistant (lot 6) ;
//   - À fabriquer : messages reçus plusieurs fois à l'identique comptés une fois (SELECT DISTINCT du WinDev, sur les colonnes
//     affichées) ; Commandes fermes : chaque version comptée, comme le WinDev ;
//   - quantité à fabriquer jamais négative (réponse supérieure à la demande : 0) ;
//   - 1er événement de l'article : vraiment le premier (la sous-requête du WinDev prenait le plus petit n° d'événement de
//     l'article tous dossiers confondus, et ne trouvait rien s'il n'était pas un événement d'article) ;
//   - raison sociale de livraison reçue par EDI quand le n° d'adresse n'est pas connu (le WinDev la laissait vide) ;
//   - représentant imposé : seulement les lignes de ses clients, comme le tableau de bord.
// =====================================================================
public interface IEditionsEdi
{
    // RegleMetierException : critères incomplets (période, assistante) ou assistante inconnue
    Task<ResultatEditionEdi> LireAsync(CriteresEditionEdi criteres, CancellationToken ct = default);
}

public enum TypeEditionEdi { AFabriquer, CommandesFermes }

public sealed class CriteresEditionEdi
{
    public TypeEditionEdi Type { get; set; }
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Assistante { get; set; } = "";
    public DateOnly? ReceptionDu { get; set; }
    public DateOnly? ReceptionAu { get; set; }

    public CriteresEditionEdi Copier() => (CriteresEditionEdi)MemberwiseClone();
}

// Ligne EDI et ce que seules les éditions montrent : référence colorimétrie, statut de l'article (AREMPL), 1er événement de
// l'article, raison sociale de livraison
public sealed record LigneEditionEdi(LigneEdi Ligne, string ReferenceColorimetrie, string StatutArticle, string Evenement, string RaisonSocialeLivraison);

public sealed record GroupeEditionEdi(int Produit, IReadOnlyList<LigneEditionEdi> Lignes, long Total);

public sealed record ResultatEditionEdi(TypeEditionEdi Type, IReadOnlyList<GroupeEditionEdi> Groupes, bool Tronque);

public static class RegleEditionsEdi
{
    // Quantité de la colonne totalisée : à fabriquer (demandée − répondue, jamais négative) ou demandée (commande ferme)
    public static long Quantite(TypeEditionEdi type, LigneEdi l) =>
        type == TypeEditionEdi.AFabriquer ? Math.Max(0, l.Quantite - l.QuantiteRepondue) : l.Quantite;

    // AREMPL de l'article : O = remplacé, C = clôturé
    public static string StatutArticle(string arempl) => arempl switch { "O" => "Remplacé", "C" => "Clôturé", _ => "" };

    // À fabriquer : une ligne par contenu affiché (le WinDev lisait en SELECT DISTINCT : un message reçu plusieurs fois à
    // l'identique ne compte qu'une fois dans le total)
    public static IReadOnlyList<LigneEditionEdi> SansDoublons(TypeEditionEdi type, IReadOnlyList<LigneEditionEdi> lignes) =>
        type != TypeEditionEdi.AFabriquer ? lignes
        : [.. lignes.DistinctBy(e => (e.Ligne.ReferenceImprimee, e.Ligne.Article, e.Ligne.Indice, e.Ligne.Produit, e.Ligne.DateLivraison,
            e.Ligne.Designation, e.Ligne.Commande, e.Ligne.Poste, e.Ligne.Quantite, e.Ligne.QuantiteRepondue, e.Ligne.DateRepondue,
            e.Ligne.Prix, e.Ligne.UnitePrix, e.Ligne.Contrat, e.Ligne.Approvisionneur, e.Ligne.ObservationAppro, e.Ligne.VilleLivraison,
            e.ReferenceColorimetrie, e.StatutArticle, e.Evenement, e.RaisonSocialeLivraison))];

    // Groupes par n° produit, dans l'ordre lu (n° produit puis date de livraison), avec le total de la quantité de l'édition
    public static IReadOnlyList<GroupeEditionEdi> Grouper(TypeEditionEdi type, IReadOnlyList<LigneEditionEdi> lignes)
    {
        var groupes = new List<(int Produit, List<LigneEditionEdi> Lignes)>();
        foreach (var l in lignes)
        {
            if (groupes.Count == 0 || groupes[^1].Produit != l.Ligne.Produit) groupes.Add((l.Ligne.Produit, []));
            groupes[^1].Lignes.Add(l);
        }
        return [.. groupes.Select(g => new GroupeEditionEdi(g.Produit, g.Lignes, g.Lignes.Sum(x => Quantite(type, x.Ligne))))];
    }

    public static CriteresEditionEdi Normaliser(CriteresEditionEdi criteres)
    {
        var c = criteres.Copier();
        c.Assistante = c.Assistante.Trim().ToUpperInvariant();
        if (c.ReceptionDu is null) throw new RegleMetierException("La date de début de réception doit être renseignée.");
        if (c.ReceptionAu is null) throw new RegleMetierException("La date de fin de réception doit être renseignée.");
        if (c.ReceptionDu > c.ReceptionAu) throw new RegleMetierException("La date de début doit être inférieure ou égale à la date de fin.");
        if (c.Assistante == "") throw new RegleMetierException("Le code assistante doit être renseigné.");
        if (c.CompteClient is > 0 && c.CompteGeneral is not > 0) throw new RegleMetierException("Saisissez le compte général du client.");
        return c;
    }
}

internal sealed class EditionsEdiService(TableauBordEdiDb2 donnees, ActionsEdiDb2 actions, ISourceCommandes commandes,
    IUtilisateurCourant utilisateur) : IEditionsEdi
{
    public async Task<ResultatEditionEdi> LireAsync(CriteresEditionEdi criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = RegleEditionsEdi.Normaliser(criteres);
        if (!await actions.AssistanteExisteAsync(c.Assistante, ct)) throw new RegleMetierException("Le code assistante n'existe pas.");
        var impose = await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        var (lignes, tronque) = await donnees.EditionAsync(u.Societe, c, impose, ct);
        return new(c.Type, RegleEditionsEdi.Grouper(c.Type, RegleEditionsEdi.SansDoublons(c.Type, lignes)), tronque);
    }
}
