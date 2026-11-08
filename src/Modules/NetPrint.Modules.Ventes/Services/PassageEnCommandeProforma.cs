using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Passage en commande d'une proforma (Fen_PasserEnCommande, R13) par les services de la saisie de commande : en-tête
// (ISaisieCommandes : client, qualité, encours, enseigne, n° de dossier) puis lignes (ISaisieLignesCommande : contrôles de CTL520,
// dates, stocks), avec leurs droits DOS500C. Écarts voulus (accord de David, 08/11) :
//   - mêmes contrôles que la saisie (A9) ; société de l'utilisateur partout (le WinDev lisait les sociétés 31 et 8 en dur, A2) ;
//   - n° de dossier de la saisie de commande (A1 sans objet) ;
//   - proforma d'un prospect : client du prospect s'il est passé en client (AX00F.DCPTG / DCPTA), sinon client de destination
//     choisi par l'utilisateur (A6) ;
//   - proforma réservée (PRCDE = 'O') avant la création, rendue si elle échoue ; une ligne refusée supprime la commande commencée
//     (le WinDev marquait la proforma avant la création et ignorait les erreurs, A7).
// Lien proforma → commande : désignation « Proforma N° n » de la commande, comme le WinDev (A12 : pas de zone de lien en base).
// =====================================================================
public interface IPassageEnCommandeProforma
{
    // Client de la commande : celui de la proforma, ou le client du prospect ; null : un client de destination doit être choisi.
    // RegleMetierException si la proforma n'existe pas, n'est pas accessible ou est déjà passée en commande
    Task<PreparationCommandeProforma> PreparerAsync(int numero, CancellationToken ct = default);

    // SaisieInvalideException : contrôle de l'en-tête ou d'une ligne (Forcable : avertissements à accepter, puis recommencer)
    Task<CleCommande> PasserEnCommandeAsync(DemandeCommandeProforma demande, CancellationToken ct = default);
}

public sealed record PreparationCommandeProforma(int Numero, CleTiers Tiers, CleTiers? Client, bool GereEnseignes,
    IReadOnlyList<CodeLibelle> Enseignes, int NombreLignes);

public sealed class DemandeCommandeProforma
{
    public int Numero { get; init; }
    public int? CompteGeneral { get; set; }             // client de destination (proforma d'un prospect non passé en client)
    public int? CompteClient { get; set; }
    public string Enseigne { get; set; } = "";
    public DateOnly? DateLivraison { get; set; }
    public string Interlocuteur { get; set; } = "";     // obligatoire pour certains clients ; à défaut, celui proposé par la commande
    public string Fabricant { get; set; } = "";         // initiales AI00F ; à défaut, celui proposé par la commande (client ou profil)
    public int? AdresseLivraison { get; set; }          // n° A500F (ALCONS = 'O') ; vide : siège du client (R13)
    public bool ForcerQualite { get; set; }             // qualité client 1 ou 5 acceptée (F19 de DOS505)
    // Avertissements des lignes acceptés, ligne par ligne : « n° de ligne:code » (zone des erreurs levées par le passage)
    public HashSet<string> AvertissementsAcceptes { get; set; } = [];
}

internal sealed class PassageEnCommandeProformaService(
    ProformasDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur, ISaisieCommandes commandes, SaisieLignesService lignes)
    : IPassageEnCommandeProforma
{
    public async Task<PreparationCommandeProforma> PreparerAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var p = await LireAsync(u.Societe, numero, ct);
        if (p.Commandee) throw new RegleMetierException($"La proforma {numero} est déjà passée en commande.");
        var contexte = await commandes.LireContexteAsync(ct);
        return new(numero, p.Tiers, await ClientAsync(u.Societe, p.Tiers, ct), contexte.GereEnseignes, contexte.Enseignes, p.Lignes.Count);
    }

    public async Task<CleCommande> PasserEnCommandeAsync(DemandeCommandeProforma d, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (d.DateLivraison is not { } livraison) throw new RegleMetierException("Le délai de livraison est obligatoire.");
        // Proforma réservée d'abord, puis relue : une modification enregistrée entre-temps par un autre poste est prise en compte,
        // et une modification postérieure est refusée (proforma passée en commande)
        var lue = await LireAsync(u.Societe, d.Numero, ct);
        if (lue.Commandee || !await donnees.MarquerCommandeeAsync(u.Societe, d.Numero, true, ct))
            throw new RegleMetierException($"La proforma {d.Numero} est déjà passée en commande.");
        CleCommande? cle = null;
        try
        {
            cle = await CreerAsync(u, d, livraison, ct, c => cle = c);
            return cle;
        }
        catch (Exception ex)
        {
            await AnnulerAsync(u.Societe, d.Numero, cle, ex);
            throw;
        }
    }

    // Commande créée puis ses lignes ; commencee : n° de la commande dès la création de l'en-tête (pour l'annulation)
    private async Task<CleCommande> CreerAsync(UtilisateurConnecte u, DemandeCommandeProforma d, DateOnly livraison, CancellationToken ct,
        Action<CleCommande> commencee)
    {
        var p = await LireAsync(u.Societe, d.Numero, ct);
        var client = await ClientAsync(u.Societe, p.Tiers, ct);
        if (client is null)
        {
            if (d.CompteGeneral is null or 0 || d.CompteClient is null or 0) throw new RegleMetierException("Le client de la commande doit être renseigné.");
            client = CleTiers.Client(d.CompteGeneral.Value, d.CompteClient.Value);
            if (await tiers.RepresentantImposeAsync(ct) is not null && !await tiers.EstAccessibleAsync(client, ct))
                throw new RegleMetierException("Ce client ne vous est pas accessible.");
        }

        // En-tête proposé par la saisie de commande (contrôles du client), complété par la proforma
        var entete = await commandes.PreparerAsync(new DebutCommande
        {
            CompteGeneral = client.CompteGeneral, CompteClient = client.CompteClient, TypeCommande = TypesCommande.ProduitFini,
            Enseigne = d.Enseigne == "" ? null : d.Enseigne, ForcerQualite = d.ForcerQualite,
        }, ct);
        Completer(entete, p, d.Numero, livraison);
        if (d.Interlocuteur.Trim() != "") entete.Interlocuteur = d.Interlocuteur.Trim();
        if (d.Fabricant.Trim() != "") entete.Fabricant = d.Fabricant.Trim().ToUpperInvariant();

        CleCommande cle;
        try { cle = await commandes.CreerAsync(entete, ct); }
        catch (SaisieInvalideException ex)
        {
            // Zone de l'en-tête nommée dans le message (l'écran du passage en commande n'affiche pas l'en-tête)
            throw new SaisieInvalideException([.. ex.Erreurs.Select(e => e with { Message = $"Commande, {Zone(e.Zone)} : {e.Message}" })])
                { Forcable = ex.Forcable };
        }
        commencee(cle);
        for (var i = 0; i < p.Lignes.Count; i++)
        {
            var numero = i + 1;
            var acceptes = d.AvertissementsAcceptes.Where(a => a.StartsWith($"{numero}:")).Select(a => a[(a.IndexOf(':') + 1)..]).ToHashSet();
            var code = p.CodesLignes[i] != "" ? p.CodesLignes[i] : p.CodeLigneVente;
            try { await lignes.EnregistrerAsync(cle, await LigneAsync(cle, p.Lignes[i], code, livraison, d.AdresseLivraison, acceptes, ct), ct); }
            catch (SaisieInvalideException ex)
            {
                // Avertissement : zone « n° de ligne:code », pour qu'il ne soit accepté que pour cette ligne
                throw new SaisieInvalideException([.. ex.Erreurs.Select(e => new ErreurSaisie(ex.Forcable ? $"{numero}:{e.Zone}" : e.Zone,
                    $"Ligne {numero} ({p.Lignes[i].Article}) : {e.Message}"))]) { Forcable = ex.Forcable };
            }
            catch (RegleMetierException ex) { throw new RegleMetierException($"Ligne {numero} ({p.Lignes[i].Article}) : {ex.Message}"); }
        }
        return cle;
    }

    // Commande commencée supprimée (sans le droit de suppression de l'utilisateur : c'est l'annulation de sa création), proforma
    // rendue. Si la commande n'a pas pu être supprimée, la proforma reste réservée (pas de seconde commande) et l'erreur le dit.
    private async Task AnnulerAsync(int societe, int numero, CleCommande? cle, Exception origine)
    {
        if (cle is not null)
            try { await lignes.AnnulerCreationAsync(cle, CancellationToken.None); }
            catch (Exception ex)
            {
                throw new RegleMetierException($"{origine.Message}\nLa commande {cle.Libelle} a été créée sans toutes ses lignes et n'a pas pu être supprimée " +
                    $"({ex.Message}) : supprimez-la depuis la liste des commandes. La proforma {numero} reste marquée passée en commande.");
            }
        try { await donnees.MarquerCommandeeAsync(societe, numero, false, CancellationToken.None); }
        catch (Exception ex)
        {
            throw new RegleMetierException($"{origine.Message}\nLa proforma {numero} n'a pas pu être remise « non commandée » ({ex.Message}).");
        }
    }

    private static string Zone(string zone) => zone switch
    {
        nameof(EnteteSaisie.Interlocuteur) => "interlocuteur",
        nameof(EnteteSaisie.DateLivraison) => "délai de livraison",
        nameof(EnteteSaisie.ModeReglement) => "mode de règlement",
        nameof(EnteteSaisie.Echeance) or nameof(EnteteSaisie.Le) => "échéance",
        nameof(EnteteSaisie.CodeVente) => "code de vente",
        nameof(EnteteSaisie.Fabricant) => "fabricant",
        nameof(EnteteSaisie.ReferenceCommandeClient) => "référence de commande",
        nameof(EnteteSaisie.Enseigne) => "enseigne",
        _ => zone,
    };

    // Référence et date de commande du client, règlement et code de vente de la proforma. Mode, échéance et jour de règlement sont
    // repris ensemble, si l'échéance est dans la table des échéances de la commande ; sinon ceux du client sont gardés
    internal static void Completer(EnteteSaisie e, ProformasDb2.ProformaACommander p, int numero, DateOnly livraison)
    {
        e.Designation1 = $"Proforma N° {numero}";
        e.DateLivraison = livraison;
        if (p.ReferenceCommande != "") e.ReferenceCommandeClient = p.ReferenceCommande;
        if (p.DateCommande is { } dc) e.DateCommandeClient = dc;
        if (p.ModeReglement != "" && ValeursEntete.Echeances.Contains(p.DelaiReglement))
            (e.ModeReglement, e.Echeance, e.Le) = (p.ModeReglement, p.DelaiReglement, p.JourReglement);
        if (p.CodeLigneVente != "") e.CodeVente = p.CodeLigneVente;
    }

    // Ligne de commande : article de la proforma, complété par la saisie de commande, puis désignation, texte, unité et prix de la
    // proforma (prix saisi : le tarif ne le remplace pas)
    private async Task<LigneSaisie> LigneAsync(CleCommande cle, LigneSaisieProforma l, string codeVente, DateOnly livraison, int? adresse,
        HashSet<string> acceptes, CancellationToken ct)
    {
        var n = await lignes.NouvelleAsync(cle, ct);
        (n.Article, n.Indice, n.Quantite, n.Gratuite, n.DateLivraison) = (l.Article, l.Indice, l.Quantite, l.Gratuite, livraison);
        // Adresse de livraison saisie (DNLIGA, contrôlée par la saisie de commande), sinon siège du client
        if (adresse is > 0) (n.NumeroAdresse, n.AdresseSiege) = (adresse, false);
        else n.AdresseSiege = true;
        if (codeVente != "") n.CodeVente = codeVente;
        n = await lignes.CompleterAsync(cle, n, ct);
        (n.Designation, n.Unite, n.PrixBrut, n.PrixSaisi) = (l.Designation, l.Unite, l.Gratuite ? 0 : l.PrixUnitaire, true);
        if (l.Texte != "") n.Texte = l.Texte;
        n.AvertissementsAcceptes = [.. acceptes];
        return n;
    }

    private async Task<ProformasDb2.ProformaACommander> LireAsync(int societe, int numero, CancellationToken ct)
    {
        if (!await ProformasService.AccessibleAsync(donnees, tiers, societe, numero, ct) || await donnees.LireACommanderAsync(societe, numero, ct) is not { } p)
            throw new RegleMetierException($"La proforma {numero} n'existe pas ou ne vous est pas accessible.");
        if (p.Lignes.Count == 0) throw new RegleMetierException($"La proforma {numero} n'a aucune ligne.");
        return p;
    }

    // Client de la proforma ; pour un prospect, son client s'il est passé en client (une proforma qui porte les deux : le client)
    private async Task<CleTiers?> ClientAsync(int societe, CleTiers t, CancellationToken ct) =>
        t.CompteClient != 0 ? CleTiers.Client(t.CompteGeneral, t.CompteClient)
        : t.EstProspect ? await donnees.ClientDuProspectAsync(societe, t.Prospect, ct) : null;
}
