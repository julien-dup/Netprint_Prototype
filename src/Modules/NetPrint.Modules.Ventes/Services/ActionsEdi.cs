using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Actions sur les lignes EDI du tableau de bord (lot 5, fiche TableauBordEDI §2.1.4, §2.9, §4) :
// - Rafraîchir (clic droit du WinDev, Rafraichir() :3289-3637) : recontrôle de la ligne (client, adresse, jours de
//   livraison, fournisseur, article, appel, doublon) et réécriture de son statut / anomalie ;
// - Transformer un ORDCHG en ORDER (OPT_Transformer :3013-3050) : type 1, en attente, avec les liens EDI105 de la dernière
//   version validée de la même commande / poste (requête cassée dans le WinDev, B2) ;
// - Supprimer (BTN_Suppression, cas SUPPR) : statut SU ; décision 10 de David : on demande d'abord s'il faut aussi supprimer
//   les appels NetPrint créés pour la ligne (moteur des appels, canal EDI) ;
// - Changer d'assistante (FEN_ChangementAssistante) : EDINIT, code contrôlé dans AI00F (ACFAB = 'O').
// =====================================================================
public interface IActionsEdi
{
    Task<ResultatActionEdi> RafraichirAsync(long id, CancellationToken ct = default);
    Task<ResultatActionEdi> TransformerAsync(long id, CancellationToken ct = default);
    // Appels NetPrint créés pour les lignes à supprimer (pour la question de la décision 10)
    Task<IReadOnlyList<AppelsLigneEdi>> AppelsAsync(IReadOnlyList<long> ids, CancellationToken ct = default);
    Task<IReadOnlyList<ResultatActionEdi>> SupprimerAsync(IReadOnlyList<long> ids, bool avecAppels, CancellationToken ct = default);
    Task<IReadOnlyList<ResultatActionEdi>> ChangerAssistanteAsync(IReadOnlyList<long> ids, string assistante, CancellationToken ct = default);
}

public sealed record ResultatActionEdi(long Id, string Commande, string Poste, bool Fait, string Message);

// Appels d'une ligne EDI : supprimables (ni soldés, ni livrés, ni en OPR) et les autres
public sealed record AppelsLigneEdi(long Id, int Supprimables, int Gardes);

// Faits relus pour Rafraîchir ; null = recherche sans résultat
public sealed record FaitsRafraichissement(
    bool? JourTravaille,                                   // D200F de la date de livraison (null : pas de calendrier)
    (int General, int Client)? Client,                     // AA0003.CPARTE = EDIDENTC
    int? Adresse,                                          // A500F.ALPARTE = EDIDENTL du client
    bool[]? JoursAutorises,                                // PRT053F lundi..samedi (adresse, sinon adresse 0) ; null : pas de règle
    bool FournisseurConnu,                                 // AA0003.CREFFO = EDIDENTF
    (string Article, string Indice, string Remplacement)? Article,   // SPF010.ARFIMP = EDRFIMP, ASTK = 'O'
    bool AppelNonRattache,                                 // NEG100.DNAPPE = n° d'appel, article, hors lignes déjà rattachées
    bool AppelExiste,                                      // NEG100.DNAPPE = n° d'appel, article (rattachées comprises)
    bool Doublon);                                         // autre ligne EDI type 1 de la même commande / poste du client

public static class RegleActionsEdi
{
    public static bool Rafraichissable(LigneEdi l) => l.Statut is "AN" or "NR" or "AT" or "NC";
    public static bool Transformable(LigneEdi l) => l.TypeMessage == "2" && l.Statut is "AT" or "AN";
    public static bool Supprimable(LigneEdi l) => l.Statut is "AN" or "AT" or "NC" or "NR";

    // Statut et anomalie après Rafraîchir, dans l'ordre des contrôles du WinDev
    public static (string Statut, string Anomalie) Conclure(LigneEdi l, FaitsRafraichissement f)
    {
        var anomalies = new List<string>();
        var statut = "";
        if (f.JourTravaille == false) anomalies.Add("Jour non travaillé");
        if (f.Client is null)
        {
            anomalies.Add("Client non trouvé");
            statut = "AN";
        }
        else if (f.Adresse is null)
        {
            anomalies.Add("Erreur adresse");
            statut = "AN";
        }
        else if (f.JoursAutorises is { } jours && l.DateLivraison is { } d
                 && (d.DayOfWeek == DayOfWeek.Sunday || !jours[(int)d.DayOfWeek - 1]))
            anomalies.Add("Jour non autorisé");
        if (!f.FournisseurConnu)
        {
            anomalies.Add("Erreur ref fournisseur");
            statut = "AN";
        }
        switch (f.Article?.Remplacement)
        {
            case null:
                statut = "NR";
                break;
            case "O":
                anomalies.Add("Réf remplacée");
                break;
            case "C":
                anomalies.Add("Réf clôturée");
                statut = "AN";
                break;
            default:
                // Article actif : contrôle de l'appel (pas pour une commande ferme) et du doublon
                if (l.Contrat != "")
                {
                    if (l.TypeMessage == "2" && !f.AppelExiste)
                    {
                        anomalies.Add("Appel non trouvé");
                        statut = "AN";
                    }
                    else if (l.TypeMessage == "1" && l.Statut != "AT" && f.AppelNonRattache)
                    {
                        anomalies.Add("Ligne de commande déjà créée");
                        statut = "AN";
                    }
                }
                if (l.TypeMessage == "1" && f.Doublon)
                {
                    anomalies.Add("Ligne de commande existe déjà dans le tableau de bord.");
                    statut = "AN";
                }
                break;
        }
        if (statut == "NR" && anomalies.Count > 0) statut = "AN";
        if (statut == "") statut = "AT";
        return (statut, string.Join(", ", anomalies));
    }
}

internal sealed class ActionsEdiService(TableauBordEdiDb2 tableau, ActionsEdiDb2 donnees, TraitementAppelsEdiDb2 traitement,
    SaisieLignesService lignes, ISourceCommandes commandes, IUtilisateurCourant utilisateur) : IActionsEdi
{
    public async Task<ResultatActionEdi> RafraichirAsync(long id, CancellationToken ct = default)
    {
        var (u, impose) = await ContexteAsync(ct);
        if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche) return new(id, "", "", false, "ligne introuvable.");
        var l = fiche.Ligne;
        if (!RegleActionsEdi.Rafraichissable(l))
            return new(id, l.Commande, l.Poste, false, $"ligne {CodesEdi.LibelleStatut(l.Statut).ToLowerInvariant()} : seules les lignes en attente, en anomalie, nouvelle référence ou non couvertes se rafraîchissent.");
        var f = await donnees.FaitsAsync(u.Societe, l, ct);
        var (statut, anomalie) = RegleActionsEdi.Conclure(l, f);
        if (!await donnees.RafraichirAsync(u.Societe, l, statut, anomalie, f, ct))
            return new(id, l.Commande, l.Poste, false, "ligne modifiée entre-temps (autre poste) : relisez-la.");
        return new(id, l.Commande, l.Poste, true, $"{CodesEdi.LibelleStatut(statut)}{(anomalie == "" ? "" : $" : {anomalie}")}.");
    }

    public async Task<ResultatActionEdi> TransformerAsync(long id, CancellationToken ct = default)
    {
        var (u, impose) = await ContexteAsync(ct);
        if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche) return new(id, "", "", false, "ligne introuvable.");
        var l = fiche.Ligne;
        if (!RegleActionsEdi.Transformable(l))
            return new(id, l.Commande, l.Poste, false, "seule une modification de commande (ORDCHG) en attente ou en anomalie se transforme en nouvelle commande.");
        if (await donnees.TransformerAsync(u.Societe, l, ct) is not { } liens)
            return new(id, l.Commande, l.Poste, false, "ligne modifiée entre-temps (autre poste) : relisez-la.");
        return new(id, l.Commande, l.Poste, true, liens == 0
            ? "transformée en nouvelle commande, en attente (aucune version validée : pas d'appel repris)."
            : $"transformée en nouvelle commande, en attente ; {liens} ligne{(liens > 1 ? "s" : "")} NetPrint reprise{(liens > 1 ? "s" : "")} de la version validée.");
    }

    public async Task<IReadOnlyList<AppelsLigneEdi>> AppelsAsync(IReadOnlyList<long> ids, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var resultat = new List<AppelsLigneEdi>();
        foreach (var id in ids.Distinct())
        {
            var appels = (await traitement.LiensAsync(u.Societe, id, ct)).Where(EstAppel).ToList();
            if (appels.Count > 0) resultat.Add(new(id, appels.Count(Supprimable), appels.Count(a => !Supprimable(a))));
        }
        return resultat;
    }

    // Lien vers un appel : ligne rattachée qui a une ligne « à la demande » d'origine (un simple rattachement de commande
    // ferme n'en a pas et n'est jamais supprimé)
    private static bool EstAppel(LienEdiBrut l) => l.LigneDemande != 0;
    private static bool Supprimable(LienEdiBrut l) => !l.Soldee && l.Livree == 0 && l.Opr == 0;

    public async Task<IReadOnlyList<ResultatActionEdi>> SupprimerAsync(IReadOnlyList<long> ids, bool avecAppels, CancellationToken ct = default)
    {
        var (u, impose) = await ContexteAsync(ct);
        var resultats = new List<ResultatActionEdi>();
        foreach (var id in ids.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche)
            {
                resultats.Add(new(id, "", "", false, "ligne introuvable."));
                continue;
            }
            var l = fiche.Ligne;
            if (!RegleActionsEdi.Supprimable(l))
            {
                resultats.Add(new(id, l.Commande, l.Poste, false, $"ligne {CodesEdi.LibelleStatut(l.Statut).ToLowerInvariant()} : seules les lignes en attente, en anomalie, nouvelle référence ou non couvertes se suppriment."));
                continue;
            }
            var supprimes = 0;
            try
            {
                if (avecAppels)
                    foreach (var a in (await traitement.LiensAsync(u.Societe, id, ct)).Where(a => EstAppel(a) && Supprimable(a)))
                    {
                        var cde = new CleCommande(a.Commande, a.Cle);
                        await lignes.SupprimerAppelEdiAsync(cde, a.Ligne, traitement.Delier(u.Societe, cde), false, ct);
                        supprimes++;
                    }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                resultats.Add(new(id, l.Commande, l.Poste, false,
                    $"arrêt après {supprimes} appel{(supprimes > 1 ? "s" : "")} supprimé{(supprimes > 1 ? "s" : "")} : {(ex is RegleMetierException or SaisieInvalideException ? ex.Message : $"erreur : {ex.Message}")} La ligne EDI n'est pas supprimée."));
                continue;
            }
            var ok = await donnees.SupprimerAsync(u.Societe, id, ct);
            resultats.Add(new(id, l.Commande, l.Poste, ok, !ok ? "ligne modifiée entre-temps (autre poste) : non supprimée."
                : supprimes == 0 ? "supprimée." : $"supprimée avec {supprimes} appel{(supprimes > 1 ? "s" : "")} NetPrint."));
        }
        return resultats;
    }

    public async Task<IReadOnlyList<ResultatActionEdi>> ChangerAssistanteAsync(IReadOnlyList<long> ids, string assistante, CancellationToken ct = default)
    {
        var (u, impose) = await ContexteAsync(ct);
        var code = (assistante ?? "").Trim().ToUpperInvariant();
        if (code == "") throw new RegleMetierException("Saisissez le code de l'assistante.");
        if (!await donnees.AssistanteExisteAsync(code, ct)) throw new RegleMetierException($"Le code assistante « {code} » n'existe pas.");
        var resultats = new List<ResultatActionEdi>();
        foreach (var id in ids.Distinct())
        {
            if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche)
            {
                resultats.Add(new(id, "", "", false, "ligne introuvable."));
                continue;
            }
            await donnees.ChangerAssistanteAsync(u.Societe, id, code, ct);
            resultats.Add(new(id, fiche.Ligne.Commande, fiche.Ligne.Poste, true, $"attribuée à {code}."));
        }
        return resultats;
    }

    private async Task<(UtilisateurConnecte U, int? Impose)> ContexteAsync(CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        if (!ConsultationCommandesService.Droits(await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct)).Modifier)
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les commandes.");
        return (u, await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct));
    }
}
