using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Rattachement sans Analyse (lot 6, FEN_TraitementsCdeFerme + FEN_Reponse, fiche §2.3, §2.5, §3.5) : les lignes NetPrint
// saisies hors du tableau de bord avec le n° d'appel « commande-poste » (commande ferme, ou appel créé ailleurs) sont
// rattachées à la ligne EDI (EDI105, sans ligne « à la demande ») ; la ligne passe Validée (VA, ou VM avec écart) avec la
// réponse. Aucun appel n'est créé ni modifié. Écarts avec le WinDev :
// - les liens sont réécrits ligne à ligne (un lien par ligne NetPrint : B7 corrigé ; les liens existants gardent leur ligne
//   « à la demande »), dans une transaction, sous condition du statut lu ;
// - quantité et date répondues = toutes les lignes rattachées (B6 : le WinDev ne prenait que la première date) ;
// - une ligne rattachée entre-temps à une autre ligne EDI n'est pas reprise (refus).
// Comme le WinDev (David, 26/11) : rien ne s'enregistre si la projection du stock de l'article passe sous zéro (CumulNeg).
// =====================================================================
public interface IRattachementEdi
{
    Task<PreparationRattachementEdi?> PreparerAsync(long id, CancellationToken ct = default);
    Task<ResultatRattachementEdi> EnregistrerAsync(long id, SaisieRattachementEdi saisie, CancellationToken ct = default);
}

// Ligne NetPrint proposée : déjà rattachée à cette ligne EDI, ou portant le n° d'appel sans être rattachée à une ligne EDI
// active ; CreeParEdi : appel créé par le tableau de bord (lots 2 et 3), toujours gardé (on ne le détache pas d'ici) ; Prix, Unite,
// Tnum : prix net de la ligne et TNUM de son unité ; PrixDifferent : différent du prix EDI (« Prix incorrect », lot 7)
public sealed record CandidatRattachementEdi(int Commande, string Cle, int Ligne, int LigneOrigine, string Article, string Indice,
    long Quantite, long Livree, DateOnly? Date, bool Soldee, bool Rattachee, bool CreeParEdi = false, decimal Prix = 0, string Unite = "",
    long Tnum = 0, bool PrixDifferent = false)
{
    public string Identifiant => $"{Commande}/{Cle}/{Ligne}";
    // Quantité répondue au client : la livrée pour une ligne soldée, sinon la commandée (comme l'ORDRSP)
    public long QuantiteReponse => Soldee && Livree > 0 ? Livree : Quantite;
}

// StockNegatif : la projection du stock de l'article passe sous zéro (le WinDev grisait Valider, David 26/11) : rien ne s'enregistre
public sealed record PreparationRattachementEdi(LigneEdi Ligne, string? Refus, IReadOnlyList<CandidatRattachementEdi> Candidats,
    string? StockNegatif = null);

// Mouvement prévu du stock de l'article (InitStockEcheance) : entrée (fabrication en cours, commande fournisseur) positive,
// sortie (reste à livrer d'une ligne de commande) négative ; Date null : sans date
public sealed record MouvementStockEdi(DateOnly? Date, decimal Quantite);

public sealed class SaisieRattachementEdi
{
    public List<string> Lignes { get; set; } = [];       // cochées (CandidatRattachementEdi.Identifiant)
    public List<string> Affichees { get; set; } = [];    // toutes les lignes montrées : seules celles-là peuvent être détachées
    public string Reponse { get; set; } = "";
    public bool AvecEcart { get; set; }
    public bool AFabriquer { get; set; }
}

public sealed record ResultatRattachementEdi(int Rattachees, string Statut, long Quantite, DateOnly? Date);

public static class RegleRattachementEdi
{
    // Comme le double-clic du WinDev (commande ferme, ou appel sans Analyse) : en attente, validée ou confirmée, pas livrée ;
    // pas un message de suppression ; n° d'appel tenant dans DNAPPE (sinon des postes différents se confondraient)
    public static string? Refus(LigneEdi l) =>
        l.TypeMessage == "3" ? "message de suppression : il se traite par la réponse à l'appel."
        : l.Statut is not ("AT" or "VA" or "VM" or "CO" or "CM")
            ? $"ligne {CodesEdi.LibelleStatut(l.Statut).ToLowerInvariant()} : seules les lignes en attente, validées ou confirmées se rattachent (rafraîchissez-la d'abord)."
        : l.Livraison == LivraisonEdi.Livree ? "ligne livrée : plus rien à rattacher."
        : CodesEdi.NumeroAppelAmbigu(l.Commande, l.Poste)
            ? $"le n° d'appel « {l.Commande.Trim()}-… » dépasse les {CodesEdi.LongueurNumeroAppel} caractères du n° d'appel NetPrint : les lignes ne peuvent pas être retrouvées sans risque."
        : null;

    // Écart avec la demande (FEN_Reponse) : quantité totale ou première date différentes
    public static bool Ecart(LigneEdi l, IReadOnlyCollection<CandidatRattachementEdi> choisies) =>
        choisies.Count > 0 && (choisies.Sum(c => c.QuantiteReponse) != l.Quantite || choisies.Min(c => c.Date) != l.DateLivraison);

    // L'écart est imposé quand il existe (le WinDev passait en VM dès que FEN_Reponse le voyait) : la réponse l'explique
    public static IReadOnlyList<ErreurSaisie> Controler(LigneEdi l, IReadOnlyCollection<CandidatRattachementEdi> choisies, SaisieRattachementEdi s)
    {
        var erreurs = new List<ErreurSaisie>();
        if (choisies.Count == 0) erreurs.Add(new("lignes", "Cochez au moins une ligne NetPrint à rattacher."));
        if ((s.AvecEcart || Ecart(l, choisies)) && s.Reponse.Trim() == "")
            erreurs.Add(new("reponse", "Les lignes rattachées diffèrent de la demande (quantité ou date) : expliquez l'écart au client dans la réponse."));
        if (s.Reponse.Length > 200) erreurs.Add(new("reponse", "La réponse fait 200 caractères au plus."));
        return erreurs;
    }

    // Projection du stock (FEN_TraitementsCdeFerme :960-1003, CumulNeg) : stock des dépôts hors surplus, puis les mouvements
    // par date, les entrées avant les sorties d'un même jour, les mouvements sans date en premier ; premier mouvement qui fait
    // laisse le cumul sous zéro (null : jamais ; comme le WinDev, le stock seul n'est pas contrôlé, seulement après chaque mouvement)
    public static (DateOnly? Jour, decimal Cumul)? PremierDeficit(decimal stock, IEnumerable<MouvementStockEdi> mouvements)
    {
        var cumul = stock;
        foreach (var m in mouvements.OrderBy(m => m.Date.HasValue).ThenBy(m => m.Date).ThenBy(m => m.Quantite < 0))
        {
            cumul += m.Quantite;
            if (cumul < 0) return (m.Date, cumul);
        }
        return null;
    }

    public static string? MessageStockNegatif(LigneEdi l, (DateOnly? Jour, decimal Cumul)? deficit) =>
        deficit is not { } d ? null
        : $"Stock négatif {(d.Jour is { } j ? $"au {j:dd/MM/yyyy}" : "dès maintenant")} pour l'article {l.Article} ({d.Cumul:#,##0.###}) : stock, fabrications et "
          + "commandes fournisseurs en cours ne couvrent pas les restes à livrer. Le rattachement est bloqué tant que la situation "
          + "du stock n'est pas régularisée.";
}

internal sealed class RattachementEdiService(TableauBordEdiDb2 tableau, RattachementEdiDb2 donnees, TraitementAppelsEdiDb2 appels,
    ISourceCommandes commandes, IUtilisateurCourant utilisateur) : IRattachementEdi
{
    public async Task<PreparationRattachementEdi?> PreparerAsync(long id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche) return null;
        var l = fiche.Ligne;
        var refus = RegleRattachementEdi.Refus(l);
        if (refus is not null) return new(l, refus, []);
        // « Prix incorrect » : prix de chaque ligne comparé au prix EDI (FEN_TraitementsCdeFerme :1453)
        var tnumEdi = l.UnitePrix != "" ? await appels.TnumAsync(u.Societe, l.UnitePrix, ct) : 0;
        var candidats = await donnees.CandidatsAsync(u.Societe, l, ct);
        // Stock négatif (CumulNeg du WinDev, David 26/11 : « comme le programme WinDev »)
        string? stockNegatif = null;
        if (candidats.Count > 0 && l.Article != "")
        {
            var (depots, surplus) = await appels.DepotsAsync(u.Societe, ct);
            var (stock, mouvements) = await donnees.ProjectionStockAsync(u.Societe, l.Article, l.Indice, [.. depots.Except(surplus)], ct);
            stockNegatif = RegleRattachementEdi.MessageStockNegatif(l, RegleRattachementEdi.PremierDeficit(stock, mouvements));
        }
        return new(l, null, [.. candidats.Select(c => c with { PrixDifferent = PrixEdi.Different(l.Prix, l.UnitePrix, tnumEdi, c.Prix, c.Unite, c.Tnum) })],
            stockNegatif);
    }

    public async Task<ResultatRattachementEdi> EnregistrerAsync(long id, SaisieRattachementEdi saisie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!ConsultationCommandesService.Droits(await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct)).Modifier)
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les commandes.");
        if (await PreparerAsync(id, ct) is not { } p) throw new RegleMetierException("Ligne EDI introuvable.");
        if (p.Refus is { } refus) throw new RegleMetierException($"Rattachement impossible : {refus}");
        if (p.StockNegatif is { } negatif) throw new RegleMetierException(negatif);
        // Relecture : une ligne cochée qui n'est plus proposée (rattachée ailleurs, supprimée…) ou une ligne rattachée qui n'était
        // pas affichée (autre poste) : la saisie ne correspond plus, on fait relire
        var connues = p.Candidats.Select(c => c.Identifiant).ToHashSet();
        if (saisie.Lignes.Any(x => !connues.Contains(x)) || p.Candidats.Any(c => c.Rattachee && !saisie.Affichees.Contains(c.Identifiant)))
            throw new RegleMetierException("Les lignes au n° d'appel ont changé entre-temps (autre poste) : relisez la fiche.");
        // Les appels créés par le tableau de bord restent toujours rattachés
        var choisies = p.Candidats.Where(c => c.CreeParEdi || saisie.Lignes.Contains(c.Identifiant)).ToList();
        var erreurPrix = choisies.Any(c => c.PrixDifferent);
        var erreurs = RegleRattachementEdi.Controler(p.Ligne, choisies, saisie).ToList();
        if (PrixEdi.TropLongue(saisie.Reponse, erreurPrix) && erreurs.All(e => e.Zone != "reponse"))
            erreurs.Add(new("reponse", PrixEdi.MessageTropLongue(erreurPrix)));
        if (erreurs.Count > 0) throw new SaisieInvalideException(erreurs);
        var quantite = choisies.Sum(c => c.QuantiteReponse);
        var date = choisies.Min(c => c.Date);
        var avecEcart = saisie.AvecEcart || RegleRattachementEdi.Ecart(p.Ligne, choisies);
        var statut = avecEcart ? "VM" : "VA";
        var detachees = p.Candidats.Where(c => c.Rattachee && !c.CreeParEdi && !choisies.Contains(c)).ToList();
        if (!await donnees.EnregistrerAsync(u.Societe, p.Ligne, detachees, choisies, statut, quantite, date,
                PrixEdi.Reponse(saisie.Reponse, erreurPrix), avecEcart, p.Ligne.EstAppel ? saisie.AFabriquer : null, erreurPrix, ct))
            throw new RegleMetierException("La ligne EDI a été modifiée entre-temps (autre poste) : relisez-la.");
        return new(choisies.Count, statut, quantite, date);
    }
}