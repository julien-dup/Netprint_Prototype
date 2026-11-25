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
// =====================================================================
public interface IRattachementEdi
{
    Task<PreparationRattachementEdi?> PreparerAsync(long id, CancellationToken ct = default);
    Task<ResultatRattachementEdi> EnregistrerAsync(long id, SaisieRattachementEdi saisie, CancellationToken ct = default);
}

// Ligne NetPrint proposée : déjà rattachée à cette ligne EDI, ou portant le n° d'appel sans être rattachée nulle part
public sealed record CandidatRattachementEdi(int Commande, string Cle, int Ligne, int LigneOrigine, string Article, string Indice,
    long Quantite, long Livree, DateOnly? Date, bool Soldee, bool Rattachee)
{
    public string Identifiant => $"{Commande}/{Cle}/{Ligne}";
    // Quantité répondue au client : la livrée pour une ligne soldée, sinon la commandée (comme l'ORDRSP)
    public long QuantiteReponse => Soldee && Livree > 0 ? Livree : Quantite;
}

public sealed record PreparationRattachementEdi(LigneEdi Ligne, string? Refus, IReadOnlyList<CandidatRattachementEdi> Candidats);

public sealed class SaisieRattachementEdi
{
    public List<string> Lignes { get; set; } = [];   // CandidatRattachementEdi.Identifiant
    public string Reponse { get; set; } = "";
    public bool AvecEcart { get; set; }
    public bool AFabriquer { get; set; }
}

public sealed record ResultatRattachementEdi(int Rattachees, string Statut, long Quantite, DateOnly? Date);

public static class RegleRattachementEdi
{
    // Comme le double-clic du WinDev (commande ferme, ou appel sans Analyse) : en attente, validée ou confirmée ; pas un
    // message de suppression
    public static string? Refus(LigneEdi l) =>
        l.TypeMessage == "3" ? "message de suppression : il se traite par la réponse à l'appel."
        : l.Statut is "AT" or "VA" or "VM" or "CO" or "CM" ? null
        : $"ligne {CodesEdi.LibelleStatut(l.Statut).ToLowerInvariant()} : seules les lignes en attente, validées ou confirmées se rattachent (rafraîchissez-la d'abord).";

    // Écart avec la demande (FEN_Reponse) : quantité totale ou première date différentes
    public static bool Ecart(LigneEdi l, IReadOnlyCollection<CandidatRattachementEdi> choisies) =>
        choisies.Count > 0 && (choisies.Sum(c => c.QuantiteReponse) != l.Quantite || choisies.Min(c => c.Date) != l.DateLivraison);

    public static IReadOnlyList<ErreurSaisie> Controler(LigneEdi l, IReadOnlyCollection<CandidatRattachementEdi> choisies, SaisieRattachementEdi s)
    {
        var erreurs = new List<ErreurSaisie>();
        if (choisies.Count == 0) erreurs.Add(new("lignes", "Cochez au moins une ligne NetPrint à rattacher."));
        if (s.AvecEcart && s.Reponse.Trim() == "") erreurs.Add(new("reponse", "Une réponse avec écart doit être expliquée au client : saisissez la réponse."));
        if (s.Reponse.Length > 200) erreurs.Add(new("reponse", "La réponse fait 200 caractères au plus."));
        return erreurs;
    }
}

internal sealed class RattachementEdiService(TableauBordEdiDb2 tableau, RattachementEdiDb2 donnees, ISourceCommandes commandes,
    IUtilisateurCourant utilisateur) : IRattachementEdi
{
    public async Task<PreparationRattachementEdi?> PreparerAsync(long id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche) return null;
        var l = fiche.Ligne;
        var candidats = await donnees.CandidatsAsync(u.Societe, l, ct);
        return new(l, RegleRattachementEdi.Refus(l), candidats);
    }

    public async Task<ResultatRattachementEdi> EnregistrerAsync(long id, SaisieRattachementEdi saisie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!ConsultationCommandesService.Droits(await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct)).Modifier)
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les commandes.");
        if (await PreparerAsync(id, ct) is not { } p) throw new RegleMetierException("Ligne EDI introuvable.");
        if (p.Refus is { } refus) throw new RegleMetierException($"Rattachement impossible : {refus}");
        var choisies = p.Candidats.Where(c => saisie.Lignes.Contains(c.Identifiant)).ToList();
        if (RegleRattachementEdi.Controler(p.Ligne, choisies, saisie) is { Count: > 0 } erreurs) throw new SaisieInvalideException(erreurs);
        var quantite = choisies.Sum(c => c.QuantiteReponse);
        var date = choisies.Min(c => c.Date);
        var statut = saisie.AvecEcart ? "VM" : "VA";
        var appel = p.Ligne.EstAppel;
        if (!await donnees.EnregistrerAsync(u.Societe, p.Ligne, p.Candidats.Where(c => c.Rattachee).ToList(), choisies, statut, quantite, date,
                saisie.Reponse.Trim(), saisie.AvecEcart, appel ? saisie.AFabriquer : null, ct))
            throw new RegleMetierException("La ligne EDI a été modifiée entre-temps (autre poste) : relisez-la.");
        return new(choisies.Count, statut, quantite, date);
    }
}
